//! The tools to offer: those on in the running game and in this proxy's scope, and when the client should
//! list them again.

use crate::manifest::{Manifest, Tool};
use crate::reply_budget::MAX_BRIDGE_REPLY_BYTES;
use crate::updates::{self, Catalog, Offer};
use crate::{Proxy, BYTES_PER_MIB};
use serde_json::{json, Value};
use std::collections::HashSet;

// The mod's whole tool list, far over a tool reply's ceiling.
const MAX_TOOL_LIST_BYTES: u64 = 4 * BYTES_PER_MIB;

impl Proxy {
    /// The tools that are on in `RimMCP` now, and the access version they belong to (its instance
    /// and revision). None when `RimMCP` cannot be reached or does not say. A mod with another tool
    /// list than this proxy's has its list taken over first.
    pub(super) fn fetch_access(&self) -> Option<(String, HashSet<String>)> {
        let access = self.fetch("/v1/access", MAX_BRIDGE_REPLY_BYTES)?;
        let tools = access.get("tools")?.as_array()?;
        let version = format!(
            "{}:{}",
            access
                .get("instance")
                .and_then(Value::as_str)
                .unwrap_or_default(),
            access.get("revision").and_then(Value::as_i64)?
        );
        let on: HashSet<String> = tools
            .iter()
            .filter_map(Value::as_str)
            .map(str::to_string)
            .collect();
        let fingerprint = access
            .get("fingerprint")
            .and_then(Value::as_str)
            .unwrap_or_default();
        self.follow_tool_list(fingerprint);
        self.updates.offer(self.offer(&on, fingerprint));
        Some((version, on))
    }

    /// Takes the running mod's tool list when it is not the one in use, and the built-in one again
    /// when the mod goes back to it.
    fn follow_tool_list(&self, game: &str) {
        if !self.updates.wants(&self.manifest.fingerprint, game) {
            return;
        }
        if let Some(reply) = self.fetch("/v1/tools", MAX_TOOL_LIST_BYTES) {
            self.updates.adopt(game, Manifest::from_bridge(reply));
        }
    }

    /// The tools on offer now: those that are on and in this proxy's scope.
    fn offer(&self, on: &HashSet<String>, fingerprint: &str) -> Offer {
        let adopted = self.updates.adopted();
        let (_, allowed) = self.catalog(adopted.as_deref());
        Offer {
            names: on
                .iter()
                .filter(|name| allowed.is_none_or(|allowed| allowed.contains(*name)))
                .cloned()
                .collect(),
            fingerprint: fingerprint.into(),
        }
    }

    /// The tool list in use and its scope: the running mod's when it was taken over, else this
    /// proxy's own.
    pub(super) fn catalog<'a>(
        &'a self,
        adopted: Option<&'a Catalog>,
    ) -> (&'a [Tool], Option<&'a HashSet<String>>) {
        adopted.map_or(
            (&self.manifest.tools, self.allowed_tools.as_ref()),
            |catalog| (&catalog.manifest.tools, catalog.allowed.as_ref()),
        )
    }

    /// If the game is unreachable, list the local scope and let calls report connection errors.
    pub(super) fn list_tools(&self) -> Value {
        let access = self.fetch_access();
        let adopted = self.updates.adopted();
        let (tools, allowed) = self.catalog(adopted.as_deref());
        let tools: Vec<&Tool> = updates::in_scope(tools, allowed)
            .filter(|tool| {
                access
                    .as_ref()
                    .is_none_or(|(_, on)| on.contains(&tool.name))
            })
            .collect();
        self.updates.show(Offer {
            names: tools.iter().map(|tool| tool.name.clone()).collect(),
            fingerprint: self.updates.fingerprint(&self.manifest.fingerprint),
        });
        if let Ok(mut listed) = self.listed.lock() {
            *listed = Some(access.map(|(version, _)| version));
        }
        // The client now has this list, so any later difference is news again, even a version
        // announced before (as after listing everything while RimMCP could not be reached).
        if let Ok(mut notified) = self.notified.lock() {
            *notified = None;
        }
        json!({ "tools": tools })
    }

    /// Whether to tell the client its tool list changed: only after it has listed tools, only for
    /// a version other than the one it listed at, and only once per version.
    pub(super) fn should_notify(&self, version: &str) -> bool {
        let Ok(listed) = self.listed.lock() else {
            return false;
        };
        let Some(listed) = listed.as_ref() else {
            return false;
        };
        if listed.as_deref() == Some(version) {
            return false;
        }
        let Ok(mut notified) = self.notified.lock() else {
            return false;
        };
        if notified.as_deref() == Some(version) {
            return false;
        }
        *notified = Some(version.to_string());
        true
    }
}

//! Keeps up with a mod that was updated after this proxy started: the tool list taken from the
//! running game, and what the client has not seen of it yet.

use crate::manifest::{Manifest, Tool};
use serde_json::{json, Value};
use std::collections::{BTreeSet, HashSet};
use std::sync::{Arc, Mutex, MutexGuard, PoisonError};

/// A tool list and which of its tools this proxy's scope allows.
pub struct Catalog {
    pub manifest: Manifest,
    pub allowed: Option<HashSet<String>>,
}

/// The scope settings, kept so a new tool list can be scoped the same way.
#[derive(Default)]
pub struct Scope {
    pub groups: Option<String>,
    pub names: Option<String>,
}

#[derive(Default)]
pub struct Updates {
    scope: Scope,
    state: Mutex<State>,
}

#[derive(Default)]
struct State {
    adopted: Option<Arc<Catalog>>,
    // A list this proxy could not read, so it is not fetched again.
    unreadable: Option<String>,
    offered: Option<Offer>,
    shown: Option<Offer>,
    announced: bool,
}

/// The tools on offer at one moment, by name, and the list they came from.
#[derive(Clone, Default, PartialEq, Eq)]
pub struct Offer {
    pub names: BTreeSet<String>,
    pub fingerprint: String,
}

impl Updates {
    pub fn new(scope: Scope) -> Self {
        Self {
            scope,
            state: Mutex::default(),
        }
    }

    fn state(&self) -> MutexGuard<'_, State> {
        self.state.lock().unwrap_or_else(PoisonError::into_inner)
    }

    pub fn adopted(&self) -> Option<Arc<Catalog>> {
        self.state().adopted.clone()
    }

    /// The list in use: the game's when it was taken over, else the built-in one.
    pub fn fingerprint(&self, built_in: &str) -> String {
        self.adopted().map_or_else(
            || built_in.to_string(),
            |catalog| catalog.manifest.fingerprint.clone(),
        )
    }

    /// Whether the game's list is one this proxy should fetch. Going back to the list it was built
    /// with needs no fetch.
    pub fn wants(&self, built_in: &str, game: &str) -> bool {
        let mut state = self.state();
        if game.is_empty() || built_in == game {
            state.adopted = None;
            return false;
        }
        let known = state
            .adopted
            .as_ref()
            .is_some_and(|catalog| catalog.manifest.fingerprint == game);
        !known && state.unreadable.as_deref() != Some(game)
    }

    /// Takes the game's list, scoped as this proxy was set up. When the list can't be read, or the scope
    /// names a tool or group it no longer has, the built-in list is used and this one isn't fetched again.
    pub fn adopt(&self, game: &str, manifest: Option<Manifest>) {
        let catalog = manifest.and_then(|manifest| {
            let allowed = manifest
                .allowed_tools(self.scope.groups.as_deref(), self.scope.names.as_deref())
                .ok()?;
            Some(Arc::new(Catalog { manifest, allowed }))
        });
        let mut state = self.state();
        if catalog.is_none() {
            state.unreadable = Some(game.into());
        }
        state.adopted = catalog;
    }

    pub fn offer(&self, offered: Offer) {
        let mut state = self.state();
        if state.offered.as_ref() != Some(&offered) {
            state.announced = false;
        }
        state.offered = Some(offered);
    }

    /// The client was sent this list.
    pub fn show(&self, shown: Offer) {
        self.state().shown = Some(shown);
    }

    /// What changed since the client last listed tools, and whether it is the first time this is
    /// asked about this change.
    pub fn news(&self) -> Option<(Value, bool)> {
        let mut state = self.state();
        let news = describe(state.shown.as_ref()?, state.offered.as_ref()?)?;
        let first = !state.announced;
        state.announced = true;
        Some((news, first))
    }
}

/// The difference between the list a client has and the one on offer, or None when it is current.
pub fn describe(shown: &Offer, offered: &Offer) -> Option<Value> {
    // A mod that gives no fingerprint can only be compared by name.
    let same_list = shown.fingerprint.is_empty()
        || offered.fingerprint.is_empty()
        || shown.fingerprint == offered.fingerprint;
    if same_list && shown.names == offered.names {
        return None;
    }
    let new: Vec<_> = offered.names.difference(&shown.names).collect();
    let gone: Vec<_> = shown.names.difference(&offered.names).collect();
    let mut message = String::from("The game's tools changed after this chat listed them.");
    if !new.is_empty() {
        message.push_str(" New: ");
        message.push_str(&joined(&new));
        message.push('.');
    }
    if !gone.is_empty() {
        message.push_str(" Gone: ");
        message.push_str(&joined(&gone));
        message.push('.');
    }
    if new.is_empty() && gone.is_empty() {
        message.push_str(" The names are the same, but some descriptions or parameters differ.");
    }
    message.push_str(
        " The client was told to list tools again. If yours still lacks them, start a new chat.",
    );
    Some(json!({"newTools": new, "removedTools": gone, "message": message}))
}

fn joined(names: &[&String]) -> String {
    names
        .iter()
        .map(|name| name.as_str())
        .collect::<Vec<_>>()
        .join(", ")
}

/// The tools of a catalog that are in scope and on.
pub fn in_scope<'a>(
    tools: &'a [Tool],
    allowed: Option<&'a HashSet<String>>,
) -> impl Iterator<Item = &'a Tool> {
    tools
        .iter()
        .filter(move |tool| allowed.is_none_or(|allowed| allowed.contains(&tool.name)))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn offer(names: &[&str], fingerprint: &str) -> Offer {
        Offer {
            names: names.iter().map(ToString::to_string).collect(),
            fingerprint: fingerprint.into(),
        }
    }

    #[test]
    fn l3_list_difference() {
        assert!(describe(&offer(&["a"], "x"), &offer(&["a"], "x")).is_none());
        assert!(
            describe(&offer(&["a"], "x"), &offer(&["a"], "")).is_none(),
            "a mod that gives no fingerprint is compared by name"
        );
        let news = describe(&offer(&["a", "b"], "x"), &offer(&["b", "c"], "y")).unwrap();
        assert_eq!(news["newTools"], json!(["c"]));
        assert_eq!(news["removedTools"], json!(["a"]));
        let message = news["message"].as_str().unwrap();
        assert!(
            message.contains("New: c.") && message.contains("Gone: a."),
            "{message}"
        );
        let same_names = describe(&offer(&["a"], "x"), &offer(&["a"], "y")).unwrap();
        assert!(same_names["message"]
            .as_str()
            .unwrap()
            .contains("parameters differ"));
    }

    #[test]
    fn l3_news_once() {
        let updates = Updates::default();
        assert!(updates.news().is_none(), "nothing listed yet");
        updates.show(offer(&["a"], "x"));
        updates.offer(offer(&["a"], "x"));
        assert!(updates.news().is_none());
        updates.offer(offer(&["a", "b"], "y"));
        assert!(updates.news().unwrap().1, "the first time is marked");
        updates.offer(offer(&["a", "b"], "y"));
        assert!(!updates.news().unwrap().1, "the same change is not new");
        updates.show(offer(&["a", "b"], "y"));
        assert!(updates.news().is_none(), "listing again catches up");
    }

    #[test]
    fn l3_unreadable_list() {
        let updates = Updates::default();
        assert!(updates.wants("x", "y"));
        updates.adopt("y", None);
        assert!(!updates.wants("x", "y"), "it is not fetched again");
        assert!(updates.adopted().is_none());
        assert!(updates.wants("x", "z"), "another list is worth a try");
        assert!(!updates.wants("x", "") && !updates.wants("x", "x"));
    }
}

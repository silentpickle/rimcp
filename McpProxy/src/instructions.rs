//! What a client is told at the start: the instructions for its role, and the guide it can read as a resource.

use crate::protocol::{failure, result, INVALID_PARAMS, RESOURCE_NOT_FOUND};
use crate::{param, Proxy};
use serde_json::{json, Map, Value};

const INSTRUCTIONS: &str = "RimMCP plays a running RimWorld game. Start with get_game_context: it says whether the game is at the main menu, in new-game setup, or playing, and which map is shown. Then get_colony_status lists what needs attention. Reads default to a short summary; ask for more with detail or include only when needed. Give each change a requestId, so a retry is safe. Read a reply's dialogs: a question the game asks waits for answer_dialog, or for the player. Use tell_player to tell the player what you are doing. Give advance_time a speed: without one it runs at Superfast.";
const SCOPED_INSTRUCTIONS: &str = "Use the RimMCP tools advertised for this role and stay within your assignment. Reads default to a short summary.";

// Who does what when several agents share a colony; docs/getting-started.md says the same at length.
const SHARED_WORKFLOW: &str = "One agent, main, owns the clock, dialogs, letters, saves, drafting, trades and blueprints. Others read what their question needs and change only what they were assigned.";
const ROLE_WORKFLOWS: [(&str, &str); 6] = [
    ("main", "You play. The clock, dialogs, letters, saves, drafting, trades and blueprints are yours alone. Give every advance_time a speed, at most 24 hours and a stopOn list. Send a specialist when a question would pull you away, and recheck the fact an action rests on when the answer comes back."),
    ("steward", "Your standing assignment is work priorities, schedules and bed owners: change those, with receipts, and nothing else. Change nothing while hostiles or a home fire are present. Report stalls that priorities can't fix to main, who runs the clock."),
    ("scribe", "Write from main's rows, decisions and receipts; zero live reads is normal, three at most. Keep each observation's own tick, note gaps, and never change the game."),
    ("tactician", "Plan one fight, fire, triage or assault from about six reads: firing cells tested with preview_fight and a way back, the answer to a wildfire from preview_fire, a treatment order, or a war band with its odds. Give no orders; main carries the plan out."),
    ("land-advisor", "Compare candidate sites from bounded reads and preview the better one with place_blueprint and preview: true. Return the payload with its load, map and tick; main previews again and submits."),
    ("researcher", "Answer one question from the loaded definitions, then versioned references. Give the source, its build and what stays unverified. Reads only."),
];

pub(super) const GUIDE_URI: &str = "rimcp://guide/getting-started";
const GUIDE_MIME: &str = "text/markdown";
pub(super) const GUIDE: &str = include_str!("../../docs/getting-started.md");

impl Proxy {
    pub(super) fn instructions(&self) -> String {
        let workflow = ROLE_WORKFLOWS
            .iter()
            .find(|(role, _)| Some(*role) == self.role.as_deref())
            .map_or(SHARED_WORKFLOW, |(_, workflow)| workflow);
        let base = if self.allowed_tools.is_some() {
            SCOPED_INSTRUCTIONS
        } else {
            INSTRUCTIONS
        };
        format!("{base} {workflow} Read {GUIDE_URI} for setup, role workflows, and references.")
    }
}

pub(super) fn resources_list(id: &Value) -> Value {
    result(
        id,
        json!({"resources": [{
            "uri": GUIDE_URI, "name": "getting-started", "title": "RimMCP getting started",
            "description": "Connection setup, role coordination, watcher-driven play, and references",
            "mimeType": GUIDE_MIME
        }]}),
    )
}

pub(super) fn read_resource(id: &Value, fields: &Map<String, Value>) -> Value {
    match param(fields, "uri").and_then(Value::as_str) {
        Some(GUIDE_URI) => result(
            id,
            json!({"contents": [{"uri": GUIDE_URI, "mimeType": GUIDE_MIME, "text": GUIDE}]}),
        ),
        Some(_) => failure(id, RESOURCE_NOT_FOUND, "Resource not found."),
        None => failure(id, INVALID_PARAMS, "Expected a resource URI string."),
    }
}

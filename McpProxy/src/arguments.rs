//! Refuses a call whose arguments the tool doesn't have, naming the ones it does.
//! Why: docs/DESIGN.md#arguments-a-tool-does-not-have

use serde_json::{Map, Value};

use crate::manifest::Tool;

/// Agents are told to give every change one. A tool without it is safe to repeat as it is.
const RETRY_ID: &str = "requestId";

/// Why the call can't be sent as it is: an argument nobody would read. A dropped filter would
/// answer a different question than the one asked. What the schema leaves out but the game reads,
/// such as mapId on every read, still goes through.
pub fn refusal(tool: &Tool, args: &Value) -> Option<String> {
    let known = properties(tool)?;
    let unknown: Vec<&String> = args
        .as_object()?
        .keys()
        .filter(|key| *key != RETRY_ID && !known.contains_key(*key) && !sent(tool, key))
        .collect();
    if unknown.is_empty() {
        return None;
    }
    let takes = if known.is_empty() {
        "It takes none.".to_string()
    } else {
        format!("It takes: {}.", joined(known.keys()))
    };
    Some(format!(
        "{} has no argument {}. {takes}",
        tool.name,
        joined(unknown.into_iter())
    ))
}

/// The refusal for a call without an argument its path needs.
pub fn missing(tool: &Tool, args: &Value) -> String {
    let absent: Vec<&str> = path_keys(tool)
        .filter(|key| args.get(key).is_none_or(Value::is_null))
        .collect();
    if absent.is_empty() {
        "Missing required argument.".to_string()
    } else {
        format!("Missing required argument: {}.", absent.join(", "))
    }
}

fn sent(tool: &Tool, key: &str) -> bool {
    let named = |known: &String| known == key;
    tool.query_keys.iter().any(named)
        || tool.body_keys.iter().any(named)
        || path_keys(tool).any(|known| known == key)
}

fn path_keys(tool: &Tool) -> impl Iterator<Item = &str> {
    tool.path_template
        .split('/')
        .filter_map(|part| part.strip_prefix('{')?.strip_suffix('}'))
}

fn properties(tool: &Tool) -> Option<&Map<String, Value>> {
    tool.input_schema.get("properties")?.as_object()
}

fn joined<'a>(names: impl Iterator<Item = &'a String>) -> String {
    let mut names: Vec<&str> = names.map(String::as_str).collect();
    names.sort_unstable();
    names.join(", ")
}

#[cfg(test)]
mod tests {
    use serde_json::json;

    use super::*;
    use crate::manifest::Manifest;

    fn built_in() -> Vec<Tool> {
        Manifest::load()
            .expect("the built-in list is readable")
            .tools
    }

    fn named<'a>(tools: &'a [Tool], name: &str) -> &'a Tool {
        tools
            .iter()
            .find(|tool| tool.name == name)
            .expect("the tool exists")
    }

    #[test]
    fn ag1_unknown_argument() {
        let tools = built_in();
        let tool = named(&tools, "list_buildings");
        let refused = refusal(tool, &json!({"query": "steel", "limit": 1})).expect("refused");
        assert!(refused.starts_with("list_buildings has no argument query. It takes: "));
        assert!(refused.contains("limit"));
        assert_eq!(refusal(tool, &json!({"limit": 1})), None);
        assert_eq!(refusal(tool, &Value::Null), None);
    }

    #[test]
    fn ag2_missing_named() {
        let tools = built_in();
        let tool = named(&tools, "get_pawn");
        assert_eq!(missing(tool, &json!({})), "Missing required argument: id.");
        assert_eq!(
            missing(tool, &json!({"id": "x"})),
            "Missing required argument."
        );
    }

    /// The one argument the proxy itself acts on.
    const PROXY_OWN: &str = "maxBytes";

    /// What a schema offers must reach the game, or the tool promises something it can't do.
    #[test]
    fn ag3_schema_sent() {
        let mut dropped = Vec::new();
        for tool in built_in() {
            let known = properties(&tool).cloned().unwrap_or_default();
            let lost = known
                .keys()
                .filter(|key| *key != PROXY_OWN && !sent(&tool, key));
            dropped.extend(lost.map(|key| format!("{} {key}", tool.name)));
        }
        assert!(dropped.is_empty(), "never sent: {}", dropped.join(", "));
    }

    #[test]
    fn ag4_shared_argument() {
        let tools = built_in();
        let tool = named(&tools, "list_world");
        assert_eq!(refusal(tool, &json!({"mapId": "0"})), None);
        let repeatable = named(&tools, "set_pawn_assignment");
        assert_eq!(refusal(repeatable, &json!({"requestId": "a"})), None);
    }

    /// Paging only some reads do is refused by the rest: they would answer with everything.
    #[test]
    fn ag5_unread_paging() {
        let tools = built_in();
        let zones = named(&tools, "list_zones");
        assert_eq!(refusal(zones, &json!({"limit": 1, "cursor": 1})), None);
        assert!(refusal(zones, &json!({"idsOnly": true})).is_some());
        let bill = named(&tools, "get_bill");
        assert!(refusal(bill, &json!({"limit": 1})).is_some());
        assert!(refusal(bill, &json!({"cursor": 1})).is_some());
    }
}

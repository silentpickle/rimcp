//! The way to the mod's bridge: a call's path, query and body, who is calling, and the HTTP exchange.

use crate::manifest::Tool;
use crate::reply_budget::MAX_BRIDGE_REPLY_BYTES;
use crate::{Proxy, ProxyError};
use serde_json::{Map, Value};
use std::collections::HashSet;
use std::hash::{DefaultHasher, Hash, Hasher};
use std::io::Read;
use std::time::{Duration, SystemTime};

// The access check is a quick read; a slow answer is treated as no answer.
const ACCESS_TIMEOUT: Duration = Duration::from_secs(3);
// Longest client, session or role text sent in a header.
pub(super) const MAX_HEADER_TEXT: usize = 40;
// AgentClients.Describe in RiMCP/Source/Bridge/AgentClients.cs shows this many characters.
const SESSION_ID_DIGITS: usize = 8;

/// What a tool call got back from the bridge, with whether its status was a success.
pub(super) enum BridgeReply {
    Text(bool, String),
    TooLarge(bool),
    NotText,
}

impl Proxy {
    /// A short read outside any tool call. None when `RimMCP` cannot be reached or refuses.
    pub(super) fn fetch(&self, path: &str, max_bytes: u64) -> Option<Value> {
        let mut request = ureq::http::Request::builder()
            .method("GET")
            .uri(format!("{}{path}", self.base_url.trim_end_matches('/')))
            .header("X-RimMCP-Session", self.session.as_str());
        if let Some(token) = &self.authorization {
            request = request.header("Authorization", token);
        }
        let mut response = self.access_agent.run(request.body(()).ok()?).ok()?;
        if !response.status().is_success() {
            return None;
        }
        let mut bytes = Vec::new();
        response
            .body_mut()
            .as_reader()
            .take(max_bytes)
            .read_to_end(&mut bytes)
            .ok()?;
        serde_json::from_slice(&bytes).ok()
    }

    /// The bridge request for a tool call, and its body.
    pub(super) fn build_request(
        &self,
        tool: &Tool,
        args: &Value,
        path: &str,
    ) -> (ureq::http::request::Builder, Vec<u8>) {
        let mut request = ureq::http::Request::builder()
            .method(tool.method.as_str())
            .uri(format!("{}/{}", self.base_url.trim_end_matches('/'), path));
        if !tool.body_keys.is_empty() {
            request = request.header("Content-Type", "application/json; charset=utf-8");
        }
        (self.with_caller(request), request_body(tool, args))
    }

    /// Adds the token, and who is calling, so the game's agent log can say who acted.
    fn with_caller(
        &self,
        mut request: ureq::http::request::Builder,
    ) -> ureq::http::request::Builder {
        if let Some(token) = &self.authorization {
            request = request.header("Authorization", token);
        }
        if let Some(client) = self.client.lock().ok().and_then(|client| client.clone()) {
            request = request.header("X-RimMCP-Client", client);
        }
        if let Some(role) = &self.role {
            request = request.header("X-RimMCP-Role", role.as_str());
        }
        request.header("X-RimMCP-Session", self.session.as_str())
    }

    /// Sends a tool call and reads the bridge's reply, up to the byte ceiling.
    pub(super) fn send(
        &self,
        request: ureq::http::request::Builder,
        data: Vec<u8>,
    ) -> Result<BridgeReply, ProxyError> {
        let mut response = self.agent.run(request.body(data)?)?;
        let success = response.status().is_success();
        let mut bytes = Vec::new();
        response
            .body_mut()
            .as_reader()
            .take(MAX_BRIDGE_REPLY_BYTES + 1)
            .read_to_end(&mut bytes)?;
        if bytes.len() as u64 > MAX_BRIDGE_REPLY_BYTES {
            return Ok(BridgeReply::TooLarge(success));
        }
        Ok(
            String::from_utf8(bytes).map_or(BridgeReply::NotText, |text| {
                BridgeReply::Text(success, text)
            }),
        )
    }
}

/// A tool call's JSON body from its body arguments, leaving out nulls; empty for a tool without
/// a body.
fn request_body(tool: &Tool, args: &Value) -> Vec<u8> {
    if tool.body_keys.is_empty() {
        return Vec::new();
    }
    let mut body = Map::new();
    for key in &tool.body_keys {
        if let Some(value) = args.get(key).filter(|value| !value.is_null()) {
            body.insert(key.into(), value.clone());
        }
    }
    Value::Object(body).to_string().into_bytes()
}

/// Visible ASCII only, so it is always a valid header value.
pub(super) fn header_text(text: &str) -> String {
    text.chars()
        .filter(|c| c.is_ascii_graphic() || *c == ' ')
        .take(MAX_HEADER_TEXT)
        .collect::<String>()
        .trim()
        .to_string()
}

/// A short id told apart from other helpers running at the same time.
pub(super) fn session_id(process: u32, started: SystemTime) -> String {
    let mut hasher = DefaultHasher::new();
    (process, started).hash(&mut hasher);
    let mut id = format!("{:016x}", hasher.finish());
    id.truncate(SESSION_ID_DIGITS);
    id
}

pub(super) fn access_agent() -> ureq::Agent {
    ureq::Agent::config_builder()
        .timeout_global(Some(ACCESS_TIMEOUT))
        .http_status_as_error(false)
        .build()
        .into()
}

fn escape(value: &str) -> String {
    let mut output = String::new();
    for byte in value.bytes() {
        if byte.is_ascii_alphanumeric() || b"-._~".contains(&byte) {
            output.push(byte as char);
        } else {
            const HEX: &[u8; 16] = b"0123456789ABCDEF";
            const NIBBLE_BITS: u8 = 4;
            const LOW_NIBBLE: u8 = 0x0f;
            output.push('%');
            output.push(HEX[(byte >> NIBBLE_BITS) as usize] as char);
            output.push(HEX[(byte & LOW_NIBBLE) as usize] as char);
        }
    }
    output
}

fn query_value(value: &Value) -> Result<String, &'static str> {
    match value {
        Value::String(value) => Ok(value.clone()),
        Value::Number(value) => Ok(value.to_string()),
        Value::Bool(value) => Ok(if *value { "True" } else { "False" }.into()),
        Value::Array(values) => {
            let mut items = Vec::new();
            for value in values.iter().filter(|value| !value.is_null()) {
                let text = value.as_str().ok_or("Array values must be strings.")?;
                if !text.trim().is_empty() {
                    items.push(text);
                }
            }
            Ok(items.join(","))
        }
        _ => Err("Query values must be scalar values or arrays of strings."),
    }
}

fn path_value(tool: &Tool, args: &Value, key: &str) -> Result<Option<String>, &'static str> {
    let single = args.get(key).filter(|value| !value.is_null());
    if tool.query_keys.iter().any(|key| key == "ids") {
        if let Some(ids) = args.get("ids").filter(|value| !value.is_null()) {
            if single.is_some() || !ids.as_array().is_some_and(|ids| valid_batch_ids(ids)) {
                return Err("Give a single id or an array of nonempty ids without commas.");
            }
            return Ok(Some("~batch".to_string()));
        }
    }
    Ok(match single {
        Some(Value::String(text)) if !text.trim().is_empty() => Some(text.clone()),
        Some(Value::Number(number)) => Some(number.to_string()),
        _ => None,
    })
}

fn valid_batch_ids(ids: &[Value]) -> bool {
    !ids.is_empty()
        && ids.iter().all(|id| {
            id.as_str()
                .is_some_and(|id| !id.trim().is_empty() && !id.contains(','))
        })
}

fn append_query(
    tool: &Tool,
    query: &mut Vec<String>,
    key: &str,
    value: &Value,
) -> Result<(), &'static str> {
    let schema = &tool.input_schema.get("properties").unwrap_or(&Value::Null)[key];
    if schema["type"] == "object" {
        let Some(section) = value.as_object() else {
            return Err("A selector must be an object.");
        };
        let before = query.len();
        for (field, value) in section {
            if schema["properties"].get(field).is_none() {
                return Err("Unknown field in a selector.");
            }
            append_query_value(query, &format!("{key}.{field}"), value)?;
        }
        return if query.len() == before {
            Err("Give at least one field in a selector.")
        } else {
            Ok(())
        };
    }
    append_query_value(query, key, value)
}

fn append_query_value(
    query: &mut Vec<String>,
    key: &str,
    value: &Value,
) -> Result<(), &'static str> {
    let encoded = query_value(value)?;
    if !encoded.is_empty() || matches!(key, "ids" | "fields") {
        query.push(format!("{}={}", escape(key), escape(&encoded)));
    }
    Ok(())
}

pub(super) fn build_path(tool: &Tool, args: &Value) -> Result<Option<String>, &'static str> {
    let mut segments = Vec::new();
    for segment in tool.path_template.split('/') {
        if segment.starts_with('{') && segment.ends_with('}') && segment.len() > 2 {
            let key = &segment[1..segment.len() - 1];
            let Some(value) = path_value(tool, args, key)? else {
                return Ok(None);
            };
            segments.push(escape(&value));
        } else {
            segments.push(segment.into());
        }
    }
    let mut path = segments.join("/").trim_start_matches('/').to_string();
    let mut query = Vec::new();
    let mut seen = HashSet::new();
    for key in &tool.query_keys {
        if !seen.insert(key.to_lowercase()) {
            continue;
        }
        if let Some(value) = args.get(key).filter(|value| !value.is_null()) {
            append_query(tool, &mut query, key, value)?;
        }
    }
    if !query.is_empty() {
        path.push('?');
        path.push_str(&query.join("&"));
    }
    Ok(Some(path))
}

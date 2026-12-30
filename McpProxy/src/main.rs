mod arguments;
mod bridge;
mod instructions;
mod manifest;
#[cfg(test)]
mod pins;
mod play_metrics;
mod protocol;
mod reply_budget;
mod settings;
mod stdio;
#[cfg(test)]
mod tests;
mod tool_list;
mod updates;

use bridge::{access_agent, build_path, header_text, session_id, BridgeReply};
use instructions::{read_resource, resources_list};
use manifest::{Manifest, Tool};
use protocol::{
    failure, result, tool_error, INTERNAL_ERROR, INVALID_PARAMS, INVALID_REQUEST, METHOD_NOT_FOUND,
};
use reply_budget::{MAX_BRIDGE_REPLY_BYTES, MAX_TOOL_RESULT_BYTES};
use serde_json::{json, Map, Value};
use settings::{access_poll_from_env, optional_env, role_from_env};
use std::collections::{HashMap, HashSet};
use std::env;
use std::error::Error;
use std::io;
use std::sync::{Arc, Mutex};
use std::time::{Duration, SystemTime};
use stdio::serve;
use updates::{Scope, Updates};
use ureq::http::{HeaderValue, Uri};

const BYTES_PER_MIB: u64 = 1024 * 1024;
// The bridge's default address. The port pairs with RiMCPSettings.Port in
// RiMCP/Source/Settings/RiMCPSettings.cs; change both together.
const DEFAULT_BRIDGE_URL: &str = "http://127.0.0.1:39571";
// A tool call's whole HTTP exchange, above the bridge's longest wait (advance waits up to 90 s).
const TOOL_CALL_TIMEOUT: Duration = Duration::from_secs(100);
// Newest first: a client asking for one of these gets it, any other the newest.
const PROTOCOL_VERSIONS: [&str; 4] = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

type ProxyError = Box<dyn Error>;

struct Proxy {
    manifest: Manifest,
    allowed_tools: Option<HashSet<String>>,
    role: Option<String>,
    base_url: String,
    authorization: Option<HeaderValue>,
    agent: ureq::Agent,
    // Ids of tool calls in progress, and whether the client cancelled each one.
    in_flight: Mutex<HashMap<String, bool>>,
    // A short-timeout agent for the access endpoint, so listing tools never waits long.
    access_agent: ureq::Agent,
    access_poll: Option<Duration>,
    // The access version the client last listed tools at: None before its first list, Some(None)
    // when RimMCP could not be reached then.
    #[expect(
        clippy::option_option,
        reason = "baseline: replace with an enum of never listed, unreachable and listed at a version"
    )]
    listed: Mutex<Option<Option<String>>>,
    // The access version the client was last told about, so each change is announced once.
    notified: Mutex<Option<String>>,
    // The client's name from initialize, and this helper's session id, sent with each call so
    // RimMCP's agent log can say who acted.
    client: Mutex<Option<String>>,
    session: String,
    play_metrics: Mutex<play_metrics::PlayMetrics>,
    // The running mod's tool list, when it is not the one this proxy was built with.
    updates: Updates,
}

enum Dispatch {
    Reply(Value),
    Silent,
    Call(Value, Value),
}

fn main() {
    if let Err(error) = run() {
        if error
            .downcast_ref::<io::Error>()
            .is_some_and(|error| error.kind() == io::ErrorKind::BrokenPipe)
        {
            return;
        }
        eprintln!("RimMCP proxy: {error}");
        std::process::exit(1);
    }
}

fn run() -> Result<(), ProxyError> {
    serve(Arc::new(Proxy::new()?), io::stdin().lock(), io::stdout())
}

impl Proxy {
    fn new() -> Result<Self, ProxyError> {
        let base_url = env::var("RIMCP_URL").unwrap_or_else(|_| DEFAULT_BRIDGE_URL.into());
        let uri: Uri = base_url.parse()?;
        if !matches!(uri.scheme_str(), Some("http" | "https"))
            || uri.host().is_none()
            || uri.query().is_some()
            || base_url.contains('#')
        {
            return Err(
                "RIMCP_URL must be an HTTP(S) base URL without a query or fragment.".into(),
            );
        }
        let token = env::var("RIMCP_TOKEN").unwrap_or_default();
        let authorization = if token.trim().is_empty() {
            None
        } else {
            let mut header = HeaderValue::from_str(&format!("Bearer {token}"))?;
            header.set_sensitive(true);
            Some(header)
        };
        let poll_seconds = access_poll_from_env()?;
        let manifest = Manifest::load()?;
        let groups = optional_env("RIMCP_TOOL_GROUPS")?;
        let names = optional_env("RIMCP_TOOLS")?;
        let allowed_tools = manifest.allowed_tools(groups.as_deref(), names.as_deref())?;
        let role = role_from_env()?;
        Ok(Self {
            manifest,
            allowed_tools,
            role,
            base_url,
            authorization,
            agent: ureq::Agent::config_builder()
                .timeout_global(Some(TOOL_CALL_TIMEOUT))
                .http_status_as_error(false)
                .build()
                .into(),
            in_flight: Mutex::new(HashMap::new()),
            access_agent: access_agent(),
            access_poll: (poll_seconds > 0).then(|| Duration::from_secs(poll_seconds)),
            listed: Mutex::new(None),
            notified: Mutex::new(None),
            client: Mutex::new(None),
            session: session_id(std::process::id(), SystemTime::now()),
            play_metrics: Mutex::default(),
            updates: Updates::new(Scope { groups, names }),
        })
    }

    #[cfg(test)]
    fn handle(&self, raw: &[u8]) -> Option<Value> {
        match self.dispatch(raw) {
            Dispatch::Reply(response) => Some(response),
            Dispatch::Silent => None,
            Dispatch::Call(id, params) => Some(self.call(&id, &params)),
        }
    }

    fn begin(&self, id: &Value) {
        if let Ok(mut in_flight) = self.in_flight.lock() {
            in_flight.insert(id.to_string(), false);
        }
    }

    fn cancel(&self, id: &Value) {
        if let Ok(mut in_flight) = self.in_flight.lock() {
            if let Some(cancelled) = in_flight.get_mut(&id.to_string()) {
                *cancelled = true;
            }
        }
    }

    /// Stops tracking a call the client has cancelled; returns whether it was cancelled.
    fn withdraw_if_cancelled(&self, id: &Value) -> bool {
        let Ok(mut in_flight) = self.in_flight.lock() else {
            return false;
        };
        let key = id.to_string();
        if in_flight.get(&key) == Some(&true) {
            in_flight.remove(&key);
            return true;
        }
        false
    }

    /// Ends tracking for a call and reports whether its response should be sent.
    fn finish(&self, id: &Value) -> bool {
        self.in_flight.lock().map_or(true, |mut in_flight| {
            in_flight.remove(&id.to_string()) != Some(true)
        })
    }

    fn dispatch(&self, raw: &[u8]) -> Dispatch {
        let fields = match protocol::parse(raw) {
            Ok(fields) => fields,
            Err(error) => return Dispatch::Reply(error),
        };
        let (id, method) = match validate_envelope(&fields) {
            Ok(envelope) => envelope,
            Err(error) => return Dispatch::Reply(error),
        };
        if !fields.contains_key("id") {
            self.handle_notification(&fields, method);
            return Dispatch::Silent;
        }
        self.route_request(id, method, &fields)
    }

    /// A request without an id gets no reply; only a cancellation does anything.
    fn handle_notification(&self, fields: &Map<String, Value>, method: &str) {
        if method != "notifications/cancelled" {
            return;
        }
        if let Some(request) = param(fields, "requestId") {
            self.cancel(request);
        }
    }

    fn route_request(&self, id: &Value, method: &str, fields: &Map<String, Value>) -> Dispatch {
        match method {
            "ping" => Dispatch::Reply(result(id, json!({}))),
            "initialize" => Dispatch::Reply(self.initialize(id, fields)),
            "notifications/initialized" => Dispatch::Silent,
            "resources/list" => Dispatch::Reply(resources_list(id)),
            "resources/templates/list" => {
                Dispatch::Reply(result(id, json!({"resourceTemplates": []})))
            }
            "resources/read" => Dispatch::Reply(read_resource(id, fields)),
            "tools/list" => Dispatch::Reply(result(id, self.list_tools())),
            "tools/call" => Dispatch::Call(
                id.clone(),
                fields.get("params").cloned().unwrap_or(Value::Null),
            ),
            _ if !id.is_null() => Dispatch::Reply(failure(
                id,
                METHOD_NOT_FOUND,
                &format!("Method not found: {method}"),
            )),
            _ => Dispatch::Silent,
        }
    }

    /// Keeps the client's name for the agent log and answers with the protocol version to use.
    fn initialize(&self, id: &Value, fields: &Map<String, Value>) -> Value {
        let name = param(fields, "clientInfo")
            .and_then(|info| info.get("name"))
            .and_then(Value::as_str)
            .map(header_text)
            .filter(|name| !name.is_empty());
        if let Ok(mut client) = self.client.lock() {
            *client = name;
        }
        let asked = param(fields, "protocolVersion").and_then(Value::as_str);
        result(
            id,
            json!({
                "protocolVersion": negotiate_version(asked), "capabilities": {"tools": {"listChanged": true}, "resources": {}},
                "serverInfo": {"name": "rimcp", "version": self.manifest.version},
                "instructions": self.instructions()
            }),
        )
    }

    fn call(&self, id: &Value, params: &Value) -> Value {
        let adopted = self.updates.adopted();
        let (tool, args) = match resolve_tool(self.catalog(adopted.as_deref()), id, params) {
            Ok(found) => found,
            Err(reply) => return reply,
        };
        if let Some(message) = arguments::refusal(tool, args) {
            return result(id, tool_error(&message));
        }
        let max_bytes = match reply_budget::requested(tool, args) {
            Ok(bytes) => bytes,
            Err(message) => return result(id, tool_error(&message)),
        };
        let path = match build_path(tool, args) {
            Ok(Some(path)) => path,
            Ok(None) => return result(id, tool_error(&arguments::missing(tool, args))),
            Err(error) => return failure(id, INTERNAL_ERROR, error),
        };
        let (request, data) = self.build_request(tool, args, &path);
        let received = self.send(request, data);
        let read_only = matches!(tool.method, manifest::Method::Get);
        self.reply_to_call(id, &tool.name, read_only, max_bytes, received)
    }

    /// The tools/call result for what the bridge sent back, or why nothing usable came.
    fn reply_to_call(
        &self,
        id: &Value,
        name: &str,
        read_only: bool,
        max_bytes: u64,
        received: Result<BridgeReply, ProxyError>,
    ) -> Value {
        match received {
            Ok(BridgeReply::Text(success, text)) => result(
                id,
                self.tool_reply(name, read_only, success, text, max_bytes),
            ),
            Ok(BridgeReply::NotText) => result(
                id,
                tool_error(&format!(
                    "RimMCP at {} replied with text that is not UTF-8.",
                    self.base_url
                )),
            ),
            Ok(BridgeReply::TooLarge(success)) => result(
                id,
                reply_budget::omitted(
                    read_only,
                    success,
                    MAX_BRIDGE_REPLY_BYTES,
                    "bridgeReply",
                    &Value::Null,
                ),
            ),
            Err(error) => result(
                id,
                tool_error(&format!(
                    "Unable to reach RimMCP at {}: {error}",
                    self.base_url
                )),
            ),
        }
    }
    fn tool_reply(
        &self,
        name: &str,
        read_only: bool,
        success: bool,
        mut text: String,
        max_bytes: u64,
    ) -> Value {
        let mut structured: Value = serde_json::from_str(&text).unwrap_or(Value::Null);
        let wire_bytes = text.len() as u64;
        let sample = success
            .then(|| self.record_reply(&structured, wire_bytes))
            .flatten();
        if wire_bytes > max_bytes {
            return reply_budget::omitted(read_only, success, max_bytes, "reply", &structured);
        }
        let news = self.updates.news();
        let mut annotated =
            success && play_metrics::annotate(&mut structured, name, sample, self.role.as_deref());
        if name == "get_game_context" {
            annotated |= add_news(&mut structured, news.as_ref());
        }
        if annotated {
            text = structured.to_string();
        }
        let mut content =
            vec![json!({"type": "text", "text": summarize(name, &structured, success)})];
        if let Some((news, true)) = &news {
            content.push(json!({"type": "text", "text": news["message"]}));
        }
        if !text.trim().is_empty() {
            content.push(json!({"type": "text", "text": text}));
        }
        let mut value = json!({"content": content, "isError": !success});
        if !structured.is_null() {
            value["structuredContent"] = structured;
        }
        if value.to_string().len() > MAX_TOOL_RESULT_BYTES {
            return reply_budget::omitted(
                read_only,
                success,
                MAX_TOOL_RESULT_BYTES as u64,
                "toolResult",
                &value["structuredContent"],
            );
        }
        value
    }

    fn record_reply(&self, structured: &Value, bytes: u64) -> Option<play_metrics::Sample> {
        self.play_metrics.lock().ok()?.record(structured, bytes)
    }
}

/// The id and method, once the envelope is JSON-RPC 2.0 with a usable id and a method name.
fn validate_envelope(fields: &Map<String, Value>) -> Result<(&Value, &str), Value> {
    let id = fields.get("id").unwrap_or(&Value::Null);
    if !id.is_null() && !id.is_string() && !id.is_number() {
        return Err(failure(
            &Value::Null,
            INVALID_REQUEST,
            "Request id must be a string, number, or null.",
        ));
    }
    if fields.get("jsonrpc").and_then(Value::as_str) != Some("2.0") {
        return Err(failure(
            id,
            INVALID_REQUEST,
            "Request must use JSON-RPC 2.0.",
        ));
    }
    let method = fields
        .get("method")
        .and_then(Value::as_str)
        .unwrap_or_default();
    if method.trim().is_empty() {
        return Err(failure(
            id,
            INVALID_REQUEST,
            "Method must be a non-empty string.",
        ));
    }
    Ok((id, method))
}

/// Says in the game context's build that the client's tool list is out of date.
fn add_news(structured: &mut Value, news: Option<&(Value, bool)>) -> bool {
    let build = structured
        .pointer_mut("/data/build")
        .and_then(Value::as_object_mut);
    let (Some(build), Some((news, _))) = (build, news) else {
        return false;
    };
    build.insert("toolListOutdated".into(), news.clone());
    true
}

/// The tool a call names, with its arguments, or the reply refusing it.
fn resolve_tool<'a>(
    (tools, allowed): (&'a [Tool], Option<&'a HashSet<String>>),
    id: &Value,
    params: &'a Value,
) -> Result<(&'a Tool, &'a Value), Value> {
    let name = params
        .get("name")
        .and_then(Value::as_str)
        .unwrap_or_default();
    if name.trim().is_empty() {
        return Err(failure(id, INVALID_PARAMS, "Missing tool name."));
    }
    let Some(tool) = tools.iter().find(|tool| tool.name == name) else {
        return Err(failure(
            id,
            INVALID_PARAMS,
            &format!("Unknown tool: {name}"),
        ));
    };
    if allowed.is_some_and(|allowed| !allowed.contains(&tool.name)) {
        return Err(result(
            id,
            tool_error("This tool is outside this proxy's configured scope."),
        ));
    }
    Ok((tool, params.get("arguments").unwrap_or(&Value::Null)))
}

/// One field of a request's params.
fn param<'a>(fields: &'a Map<String, Value>, key: &str) -> Option<&'a Value> {
    fields.get("params").and_then(|params| params.get(key))
}

/// The version the client asked for when this helper speaks it, else the newest.
fn negotiate_version(asked: Option<&str>) -> &'static str {
    PROTOCOL_VERSIONS
        .iter()
        .find(|version| Some(**version) == asked)
        .unwrap_or(&PROTOCOL_VERSIONS[0])
}

fn summarize(name: &str, value: &Value, success: bool) -> String {
    if !success {
        return value
            .get("error")
            .and_then(Value::as_str)
            .unwrap_or("RimMCP request failed.")
            .into();
    }
    let tick = value
        .get("tick")
        .filter(|tick| tick.is_number())
        .map(|tick| format!(" at tick {tick}"))
        .unwrap_or_default();
    if let Some(changed) = value.get("changed").and_then(Value::as_bool) {
        return format!("{name}: command completed{tick} changed={changed}.");
    }
    if !tick.is_empty() {
        let truncated = if value.get("truncated").and_then(Value::as_bool) == Some(true) {
            " truncated"
        } else {
            ""
        };
        return format!("{name}: returned structured data{tick}{truncated}.");
    }
    format!("{name}: returned structured data.")
}

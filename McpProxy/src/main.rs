mod arguments;
mod manifest;
#[cfg(test)]
mod pins;
mod play_metrics;
mod protocol;
mod reply_budget;
#[cfg(test)]
mod tests;
mod updates;

use manifest::{Manifest, Tool};
use protocol::{
    failure, result, tool_error, INTERNAL_ERROR, INVALID_PARAMS, INVALID_REQUEST, METHOD_NOT_FOUND,
    RESOURCE_NOT_FOUND,
};
use reply_budget::{MAX_BRIDGE_REPLY_BYTES, MAX_TOOL_RESULT_BYTES};
use serde_json::{json, Map, Value};
use std::collections::{HashMap, HashSet};
use std::env;
use std::error::Error;
use std::hash::{DefaultHasher, Hash, Hasher};
use std::io::{self, BufRead, Read, Write};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{mpsc, Arc, Mutex};
use std::thread;
use std::time::{Duration, SystemTime};
use updates::{Catalog, Offer, Scope, Updates};
use ureq::http::{HeaderValue, Uri};

const BYTES_PER_MIB: u64 = 1024 * 1024;
// The mod's whole tool list, far over a tool reply's ceiling.
const MAX_TOOL_LIST_BYTES: u64 = 4 * BYTES_PER_MIB;
const MAX_REQUEST_BYTES: u64 = BYTES_PER_MIB;
const WORKERS: usize = 8;
// The bridge's default address. The port pairs with RiMCPSettings.Port in
// RiMCP/Source/Settings/RiMCPSettings.cs; change both together.
const DEFAULT_BRIDGE_URL: &str = "http://127.0.0.1:39571";
// How often the access poller wakes to check whether its interval has passed.
const POLL_TICK: Duration = Duration::from_millis(100);
// A tool call's whole HTTP exchange, above the bridge's longest wait (advance waits up to 90 s).
const TOOL_CALL_TIMEOUT: Duration = Duration::from_secs(100);
// The access check is a quick read; a slow answer is treated as no answer.
const ACCESS_TIMEOUT: Duration = Duration::from_secs(3);
// Longest client, session or role text sent in a header.
const MAX_HEADER_TEXT: usize = 40;
// AgentClients.Describe in RiMCP/Source/Bridge/AgentClients.cs shows this many characters.
const SESSION_ID_DIGITS: usize = 8;
// Longest RIMCP_ROLE.
const MAX_ROLE_LENGTH: usize = 32;
// How often the proxy asks RimMCP whether the tools that are on changed, by default.
const ACCESS_POLL_SECONDS: u64 = 5;
// Newest first: a client asking for one of these gets it, any other the newest.
const PROTOCOL_VERSIONS: [&str; 4] = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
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

const GUIDE_URI: &str = "rimcp://guide/getting-started";
const GUIDE_MIME: &str = "text/markdown";
const GUIDE: &str = include_str!("../../docs/getting-started.md");

type ProxyError = Box<dyn Error>;

/// What a tool call got back from the bridge, with whether its status was a success.
enum BridgeReply {
    Text(bool, String),
    TooLarge(bool),
    NotText,
}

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

/// Reads requests in order but runs tool calls on worker threads, so a slow call does not hold up
/// pings or other calls. Responses carry their request ids and may arrive in any order.
#[expect(
    clippy::needless_pass_by_value,
    reason = "baseline: serve could borrow the proxy and hand clones to its workers"
)]
fn serve<W: Write + Send + 'static>(
    proxy: Arc<Proxy>,
    mut input: impl BufRead,
    output: W,
) -> Result<(), ProxyError> {
    let output = Arc::new(Mutex::new(io::BufWriter::new(output)));
    let (calls, queue) = mpsc::channel::<(Value, Value)>();
    let queue = Arc::new(Mutex::new(queue));
    let stopping = Arc::new(AtomicBool::new(false));
    let poller = proxy.access_poll.map(|interval| {
        let (proxy, output, stopping) = (proxy.clone(), output.clone(), stopping.clone());
        thread::spawn(move || {
            let mut waited = Duration::ZERO;
            while !stopping.load(Ordering::Relaxed) {
                thread::sleep(POLL_TICK);
                waited += POLL_TICK;
                if waited < interval {
                    continue;
                }
                waited = Duration::ZERO;
                if let Some((version, _)) = proxy.fetch_access() {
                    if proxy.should_notify(&version)
                        && write_line(
                            &output,
                            &json!({"jsonrpc": "2.0", "method": "notifications/tools/list_changed"}),
                        )
                        .is_err()
                    {
                        break;
                    }
                }
            }
        })
    });
    let workers: Vec<_> = (0..WORKERS)
        .map(|_| {
            let (proxy, output, queue) = (proxy.clone(), output.clone(), queue.clone());
            thread::spawn(move || loop {
                let next = match queue.lock() {
                    Ok(queue) => queue.recv(),
                    Err(_) => break,
                };
                let Ok((id, params)) = next else { break };
                // A call cancelled while it waited in the queue never reaches the game.
                if proxy.withdraw_if_cancelled(&id) {
                    continue;
                }
                let response = proxy.call(&id, &params);
                if proxy.finish(&id) && write_line(&output, &response).is_err() {
                    break;
                }
            })
        })
        .collect();
    let read = read_requests(&proxy, &mut input, &output, &calls);
    stopping.store(true, Ordering::Relaxed);
    read?;
    // Input closed: let calls already in progress answer before exiting.
    drop(calls);
    for worker in workers {
        let _ = worker.join();
    }
    if let Some(poller) = poller {
        let _ = poller.join();
    }
    Ok(())
}

fn read_requests<W: Write>(
    proxy: &Proxy,
    input: &mut impl BufRead,
    output: &Mutex<io::BufWriter<W>>,
    calls: &mpsc::Sender<(Value, Value)>,
) -> Result<(), ProxyError> {
    let mut line = Vec::new();
    loop {
        line.clear();
        if (&mut *input)
            .take(MAX_REQUEST_BYTES + 2)
            .read_until(b'\n', &mut line)?
            == 0
        {
            return Ok(());
        }
        let terminated = line.last() == Some(&b'\n');
        if terminated {
            line.pop();
            if line.last() == Some(&b'\r') {
                line.pop();
            }
        }
        let dispatch = if line.len() as u64 > MAX_REQUEST_BYTES {
            // Drain the rest without retaining it, then resume with the next request.
            if !terminated {
                input.skip_until(b'\n')?;
            }
            Dispatch::Reply(failure(
                &Value::Null,
                INVALID_REQUEST,
                &format!("Request exceeds {} MiB.", MAX_REQUEST_BYTES / BYTES_PER_MIB),
            ))
        } else if line.iter().all(u8::is_ascii_whitespace) {
            Dispatch::Silent
        } else {
            proxy.dispatch(&line)
        };
        match dispatch {
            Dispatch::Reply(response) => write_line(output, &response)?,
            Dispatch::Silent => {}
            Dispatch::Call(id, params) => {
                proxy.begin(&id);
                calls.send((id, params))?;
            }
        }
    }
}

fn write_line<W: Write>(output: &Mutex<io::BufWriter<W>>, value: &Value) -> io::Result<()> {
    let mut output = output
        .lock()
        .map_err(|_| io::Error::other("output lock poisoned"))?;
    writeln!(output, "{value}")?;
    output.flush()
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

    /// A short read outside any tool call. None when `RimMCP` cannot be reached or refuses.
    fn fetch(&self, path: &str, max_bytes: u64) -> Option<Value> {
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

    /// The tools that are on in `RimMCP` now, and the access version they belong to (its instance
    /// and revision). None when `RimMCP` cannot be reached or does not say. A mod with another tool
    /// list than this proxy's has its list taken over first.
    fn fetch_access(&self) -> Option<(String, HashSet<String>)> {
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
    fn catalog<'a>(
        &'a self,
        adopted: Option<&'a Catalog>,
    ) -> (&'a [Tool], Option<&'a HashSet<String>>) {
        adopted.map_or(
            (&self.manifest.tools, self.allowed_tools.as_ref()),
            |catalog| (&catalog.manifest.tools, catalog.allowed.as_ref()),
        )
    }

    /// If the game is unreachable, list the local scope and let calls report connection errors.
    fn list_tools(&self) -> Value {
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
    fn should_notify(&self, version: &str) -> bool {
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

    fn instructions(&self) -> String {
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

    /// The bridge request for a tool call, and its body.
    fn build_request(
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
    fn send(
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

fn resources_list(id: &Value) -> Value {
    result(
        id,
        json!({"resources": [{
            "uri": GUIDE_URI, "name": "getting-started", "title": "RimMCP getting started",
            "description": "Connection setup, role coordination, watcher-driven play, and references",
            "mimeType": GUIDE_MIME
        }]}),
    )
}

fn read_resource(id: &Value, fields: &Map<String, Value>) -> Value {
    match param(fields, "uri").and_then(Value::as_str) {
        Some(GUIDE_URI) => result(
            id,
            json!({"contents": [{"uri": GUIDE_URI, "mimeType": GUIDE_MIME, "text": GUIDE}]}),
        ),
        Some(_) => failure(id, RESOURCE_NOT_FOUND, "Resource not found."),
        None => failure(id, INVALID_PARAMS, "Expected a resource URI string."),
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

fn optional_env(name: &str) -> Result<Option<String>, ProxyError> {
    match env::var(name) {
        Ok(value) => Ok(Some(value)),
        Err(env::VarError::NotPresent) => Ok(None),
        Err(_) => Err(format!("{name} must be valid UTF-8.").into()),
    }
}

/// Seconds between access checks from `RIMCP_ACCESS_POLL_SECONDS` (0 turns them off), or the default.
fn access_poll_seconds(value: Option<String>) -> Result<u64, ProxyError> {
    let Some(value) = value else {
        return Ok(ACCESS_POLL_SECONDS);
    };
    value.trim().parse::<u64>().map_err(|_| {
        "RIMCP_ACCESS_POLL_SECONDS must be a whole number of seconds (0 turns access checks off)."
            .into()
    })
}

fn access_poll_from_env() -> Result<u64, ProxyError> {
    access_poll_seconds(optional_env("RIMCP_ACCESS_POLL_SECONDS")?)
}

fn role_from_env() -> Result<Option<String>, ProxyError> {
    role_from(optional_env("RIMCP_ROLE")?)
}

/// `RIMCP_ROLE`, when it is set and valid.
fn role_from(value: Option<String>) -> Result<Option<String>, ProxyError> {
    if value.as_deref().is_some_and(|role| !valid_role(role)) {
        return Err(format!(
            "RIMCP_ROLE must be 1–{MAX_ROLE_LENGTH} ASCII letters, digits, underscores, or hyphens."
        )
        .into());
    }
    Ok(value)
}

fn valid_role(role: &str) -> bool {
    !role.is_empty()
        && role.len() <= MAX_ROLE_LENGTH
        && role
            .bytes()
            .all(|byte| byte.is_ascii_alphanumeric() || b"_-".contains(&byte))
}

/// Visible ASCII only, so it is always a valid header value.
fn header_text(text: &str) -> String {
    text.chars()
        .filter(|c| c.is_ascii_graphic() || *c == ' ')
        .take(MAX_HEADER_TEXT)
        .collect::<String>()
        .trim()
        .to_string()
}

/// A short id told apart from other helpers running at the same time.
fn session_id(process: u32, started: SystemTime) -> String {
    let mut hasher = DefaultHasher::new();
    (process, started).hash(&mut hasher);
    let mut id = format!("{:016x}", hasher.finish());
    id.truncate(SESSION_ID_DIGITS);
    id
}

fn access_agent() -> ureq::Agent {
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

fn build_path(tool: &Tool, args: &Value) -> Result<Option<String>, &'static str> {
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

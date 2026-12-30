mod arguments;
mod manifest;
#[cfg(test)]
mod pins;
mod play_metrics;
mod protocol;
mod reply_budget;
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

#[cfg(test)]
#[expect(
    clippy::cast_possible_truncation,
    reason = "test sizes are small constants that fit in usize on every target"
)]
#[expect(
    clippy::format_push_string,
    reason = "baseline: the fake bridge builds its caller label with format!"
)]
mod tests {
    use super::*;

    fn disconnected_proxy() -> Proxy {
        Proxy {
            manifest: Manifest {
                version: "test".into(),
                fingerprint: String::new(),
                tools: Vec::new(),
            },
            allowed_tools: None,
            role: None,
            // An invalid URL makes accidental bridge access fail without opening a socket.
            base_url: String::new(),
            authorization: None,
            agent: ureq::Agent::config_builder().build().into(),
            in_flight: Mutex::new(HashMap::new()),
            access_agent: access_agent(),
            access_poll: None,
            listed: Mutex::new(None),
            notified: Mutex::new(None),
            client: Mutex::new(None),
            session: "test".into(),
            play_metrics: Mutex::default(),
            updates: Updates::default(),
        }
    }

    #[test]
    fn ping_preserves_request_ids_without_a_bridge() {
        let proxy = disconnected_proxy();
        for id in [
            Value::Null,
            json!("health-check"),
            json!(42),
            json!(9_007_199_254_740_993_u64),
        ] {
            let request = json!({"jsonrpc": "2.0", "id": id, "method": "ping"});
            assert_eq!(
                proxy.handle(request.to_string().as_bytes()),
                Some(json!({"jsonrpc": "2.0", "id": id, "result": {}})),
                "ping must echo request id {id} and return an empty result"
            );
        }
    }

    #[test]
    fn ping_notification_does_not_produce_a_response() {
        let proxy = disconnected_proxy();
        assert_eq!(proxy.handle(br#"{"jsonrpc":"2.0","method":"ping"}"#), None);
    }

    #[test]
    fn ping_still_validates_the_request_envelope() {
        let proxy = disconnected_proxy();
        assert_eq!(
            proxy.handle(br#"{"jsonrpc":"1.0","id":7,"method":"ping"}"#),
            Some(failure(
                &json!(7),
                INVALID_REQUEST,
                "Request must use JSON-RPC 2.0."
            ))
        );
        assert_eq!(
            proxy.handle(br#"{"jsonrpc":"2.0","id":true,"method":"ping"}"#),
            Some(failure(
                &Value::Null,
                INVALID_REQUEST,
                "Request id must be a string, number, or null."
            ))
        );
    }

    type Received = Arc<Mutex<Vec<String>>>;

    /// A newer mod's /v1/tools: one tool the test proxy has, one it lacks, and a plain route.
    const UPDATED_TOOLS: &str = r#"{"fingerprint":"new","tools":[
        {"name":"fast","group":"observe","description":"Fast.","method":"GET","pathTemplate":"/v1/fast","queryKeys":[],"bodyKeys":[],"inputSchema":{},"annotations":{},"exposeAsMcp":true},
        {"name":"fresh","group":"observe","description":"Fresh.","method":"GET","pathTemplate":"/v1/fresh","queryKeys":[],"bodyKeys":[],"inputSchema":{},"annotations":{},"exposeAsMcp":true},
        {"name":null,"group":null,"description":null,"method":"GET","pathTemplate":"/v1/tools","queryKeys":[],"bodyKeys":[],"inputSchema":{},"annotations":{},"exposeAsMcp":false}]}"#;

    /// A stand-in bridge: `/v1/slow` answers after 400 ms, everything else at once. It records
    /// each request line it receives.
    fn fake_bridge() -> (String, Received) {
        fake_bridge_with_access(Arc::new(Mutex::new(None)))
    }

    fn canned_body(request_line: &str) -> String {
        match request_line {
            line if line.contains("/v1/tools") => UPDATED_TOOLS.into(),
            line if line.contains("/v1/oversized") => oversized_bridge_body(),
            _ => r#"{"tick":1}"#.into(),
        }
    }

    /// A bridge whose /v1/access answers with the given body, or 404 when there is none.
    fn fake_bridge_with_access(access: Arc<Mutex<Option<String>>>) -> (String, Received) {
        let listener = std::net::TcpListener::bind("127.0.0.1:0").unwrap();
        let address = listener.local_addr().unwrap();
        let received = Received::default();
        let log = received.clone();
        thread::spawn(move || {
            for stream in listener.incoming().flatten() {
                let log = log.clone();
                let access = access.clone();
                thread::spawn(move || {
                    let mut reader = io::BufReader::new(stream.try_clone().unwrap());
                    let mut request_line = String::new();
                    reader.read_line(&mut request_line).unwrap();
                    // Logs each request with its declared body length and body.
                    let mut length: Option<usize> = None;
                    let mut caller = String::new();
                    let mut header = String::new();
                    while reader.read_line(&mut header).unwrap() > 2 {
                        let lower = header.to_ascii_lowercase();
                        if let Some(value) = lower.strip_prefix("content-length:") {
                            length = value.trim().parse().ok();
                        }
                        for (name, label) in [
                            ("x-rimmcp-client:", "client"),
                            ("x-rimmcp-session:", "session"),
                            ("x-rimmcp-role:", "role"),
                        ] {
                            if lower.starts_with(name) {
                                caller
                                    .push_str(&format!(" {label}={}", header[name.len()..].trim()));
                            }
                        }
                        header.clear();
                    }
                    let mut body = vec![0; length.unwrap_or(0)];
                    io::Read::read_exact(&mut reader, &mut body).unwrap();
                    log.lock().unwrap().push(format!(
                        "{} length={length:?} body={}{caller}",
                        request_line.trim(),
                        String::from_utf8_lossy(&body)
                    ));
                    if request_line.contains("/v1/slow") {
                        thread::sleep(Duration::from_millis(400));
                    }
                    let (status, body) = if request_line.contains("/v1/access") {
                        match access.lock().unwrap().clone() {
                            Some(body) => ("200 OK", body),
                            None => (
                                "404 Not Found",
                                r#"{"error":"Unknown endpoint."}"#.to_string(),
                            ),
                        }
                    } else {
                        ("200 OK", canned_body(&request_line))
                    };
                    write!(
                        &stream,
                        "HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{body}",
                        body.len()
                    )
                    .unwrap();
                });
            }
        });
        (format!("http://{address}"), received)
    }

    /// A bridge that answers every request with 200 and the given body bytes.
    fn raw_bridge(body: &'static [u8]) -> String {
        let listener = std::net::TcpListener::bind("127.0.0.1:0").unwrap();
        let address = listener.local_addr().unwrap();
        thread::spawn(move || {
            for mut stream in listener.incoming().flatten() {
                let mut reader = io::BufReader::new(stream.try_clone().unwrap());
                let mut line = String::new();
                while reader.read_line(&mut line).unwrap() > 2 {
                    line.clear();
                }
                let head = format!(
                    "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n",
                    body.len()
                );
                stream.write_all(head.as_bytes()).unwrap();
                stream.write_all(body).unwrap();
            }
        });
        format!("http://{address}")
    }

    #[test]
    fn a_reply_that_is_not_utf8_is_not_reported_as_unreachable() {
        const NOT_UTF8: &[u8] = b"{\"label\":\"\xff\"}";
        let proxy = test_proxy(raw_bridge(NOT_UTF8));
        let reply = proxy
            .handle(br#"{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"fast"}}"#)
            .unwrap();
        let text = reply["result"]["content"][0]["text"].as_str().unwrap();
        assert_eq!(reply["result"]["isError"], true);
        assert!(!text.contains("Unable to reach"), "{text}");
        assert!(text.contains("not UTF-8"), "{text}");
    }

    fn bridge_proxy() -> (Arc<Proxy>, Received) {
        let (base_url, received) = fake_bridge();
        (test_proxy(base_url), received)
    }

    #[test]
    fn role_scope_persists_offline_and_cannot_be_bypassed_by_call() {
        let access = Arc::new(Mutex::new(Some(
            r#"{"instance":"game","revision":1,"tools":["fast","cancel"]}"#.to_string(),
        )));
        let (url, received) = fake_bridge_with_access(access.clone());
        let mut proxy = test_proxy(url);
        let setup = Arc::get_mut(&mut proxy).unwrap();
        setup.allowed_tools = setup
            .manifest
            .allowed_tools(None, Some("fast, slow"))
            .unwrap();
        setup.role = Some("scribe".into());
        proxy.handle(br#"{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"clientInfo":{"name":"codex"}}}"#);

        let names = |listing: Value| {
            listing["tools"]
                .as_array()
                .unwrap()
                .iter()
                .map(|tool| tool["name"].as_str().unwrap().to_string())
                .collect::<Vec<_>>()
        };
        assert_eq!(names(proxy.list_tools()), vec!["fast"]);
        let before = received.lock().unwrap().len();
        let denied = proxy
            .handle(br#"{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"cancel"}}"#)
            .unwrap();
        assert_eq!(denied["result"]["isError"], true);
        assert_eq!(received.lock().unwrap().len(), before);

        let allowed = proxy
            .handle(br#"{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"fast"}}"#)
            .unwrap();
        assert_eq!(allowed["result"]["isError"], false);
        assert!(received
            .lock()
            .unwrap()
            .last()
            .unwrap()
            .contains("client=codex role=scribe session=test"));
        *access.lock().unwrap() = None;
        assert_eq!(names(proxy.list_tools()), vec!["slow", "fast"]);
    }

    #[test]
    fn access_poll_seconds_refuses_a_value_that_is_not_a_number() {
        const CUSTOM_SECONDS: u64 = 12;
        assert_eq!(access_poll_seconds(None).unwrap(), ACCESS_POLL_SECONDS);
        assert_eq!(
            access_poll_seconds(Some(" 12 ".into())).unwrap(),
            CUSTOM_SECONDS
        );
        assert_eq!(access_poll_seconds(Some("0".into())).unwrap(), 0);
        for typo in ["abc", "5s", "-1", ""] {
            assert!(
                access_poll_seconds(Some(typo.into())).is_err(),
                "{typo:?} was accepted"
            );
        }
    }

    #[test]
    fn scope_settings_validate_groups_and_exact_names() {
        let manifest = Manifest::load().unwrap();
        assert!(manifest.allowed_tools(None, None).unwrap().is_none());
        let allowed = manifest
            .allowed_tools(Some("observe"), Some("get_game_log"))
            .unwrap()
            .unwrap();
        assert!(allowed.contains("get_turn_digest"));
        assert!(allowed.contains("get_game_log"));
        assert!(!allowed.contains("export_reference"));
        assert!(!allowed.contains("advance_time"));
        assert!(manifest.allowed_tools(Some("typo"), None).is_err());
        assert!(manifest
            .allowed_tools(None, Some("get_game_context,"))
            .is_err());
        assert!(manifest.allowed_tools(None, Some("")).is_err());
        assert!(valid_role("land_advisor-1"));
        assert!(!valid_role("scribe\n"));
    }

    fn test_proxy(base_url: String) -> Arc<Proxy> {
        let tool = |name: &str| Tool {
            name: name.into(),
            group: "observe".into(),
            description: String::new(),
            input_schema: Map::new(),
            annotations: Map::new(),
            method: manifest::Method::Get,
            path_template: format!("/v1/{name}"),
            query_keys: Vec::new(),
            body_keys: Vec::new(),
        };
        Arc::new(Proxy {
            manifest: Manifest {
                version: "test".into(),
                fingerprint: String::new(),
                tools: vec![
                    tool("slow"),
                    tool("fast"),
                    tool("speed"),
                    Tool {
                        group: "time".into(),
                        method: manifest::Method::Post,
                        ..tool("cancel")
                    },
                ],
            },
            allowed_tools: None,
            role: None,
            base_url,
            authorization: None,
            agent: ureq::Agent::config_builder()
                .http_status_as_error(false)
                .build()
                .into(),
            in_flight: Mutex::new(HashMap::new()),
            access_agent: access_agent(),
            access_poll: None,
            listed: Mutex::new(None),
            notified: Mutex::new(None),
            client: Mutex::new(None),
            session: "test".into(),
            play_metrics: Mutex::default(),
            updates: Updates::default(),
        })
    }

    fn oversized_bridge_body() -> String {
        const EXTRA_BYTE: usize = 1;
        " ".repeat(MAX_BRIDGE_REPLY_BYTES as usize + EXTRA_BYTE)
    }

    #[test]
    fn l2_bridge_ceiling() {
        let (mut proxy, _) = bridge_proxy();
        let first = Arc::get_mut(&mut proxy)
            .unwrap()
            .manifest
            .tools
            .first_mut()
            .unwrap();
        first.path_template = "/v1/oversized".into();
        let name = first.name.clone();
        let id = json!(1);
        let reply = proxy.call(&id, &json!({"name": name}));
        assert_eq!(reply["result"]["isError"], true);
        assert_eq!(
            reply["result"]["structuredContent"]["budget"]["scope"],
            "bridgeReply"
        );
    }

    #[test]
    fn l2_command_receipt() {
        const BUDGET: u64 = 1024;
        let proxy = disconnected_proxy();
        let body = json!({"changed": true, "data": {
            "operationId": "op-1", "state": "queued", "result": "x".repeat(BUDGET as usize)
        }})
        .to_string();
        let reply = proxy.tool_reply("load_game", false, true, body.clone(), BUDGET);
        assert_eq!(reply["isError"], false);
        assert_eq!(reply["structuredContent"]["changed"], true);
        assert_eq!(reply["structuredContent"]["data"]["operationId"], "op-1");
        assert_eq!(reply["structuredContent"]["truncated"], true);
        assert!(reply["structuredContent"]["data"].get("result").is_none());

        let full = proxy.tool_reply("load_game", false, true, body.clone(), body.len() as u64);
        assert!(full["structuredContent"]["data"].get("result").is_some());
        assert!(full["structuredContent"].get("truncated").is_none());
    }

    #[test]
    fn l2_window_answer() {
        const BUDGET: u64 = 1024;
        let body = json!({"changed": true, "data": {
            "interactionId": "dialog-3", "page": 9, "answered": "Accept", "changes": "x".repeat(BUDGET as usize),
            "dialogs": [{"interactionId": "dialog-4", "page": 10, "subject": "Are you sure?", "options": [{"id": "ok"}]}]
        }})
        .to_string();
        let reply = disconnected_proxy().tool_reply("answer_dialog", false, true, body, BUDGET);
        let data = &reply["structuredContent"]["data"];
        assert_eq!(data["page"], 9);
        assert_eq!(data["dialogs"][0]["interactionId"], "dialog-4");
        assert!(data["dialogs"][0].get("options").is_none());
        assert!(data.get("changes").is_none());
    }

    #[test]
    fn l2_result_ceiling() {
        const JSON_ESCAPE_BYTES: usize = 2;
        const ENVELOPE_RESERVE: usize = 128;
        let escaped_chars = MAX_BRIDGE_REPLY_BYTES as usize / JSON_ESCAPE_BYTES - ENVELOPE_RESERVE;
        let body = json!({"data": "\\".repeat(escaped_chars)}).to_string();
        let proxy = disconnected_proxy();
        let reply = proxy.tool_reply("legacy_read", true, true, body, MAX_BRIDGE_REPLY_BYTES);
        assert_eq!(reply["structuredContent"]["budget"]["scope"], "toolResult");
        assert!(reply.to_string().len() <= MAX_TOOL_RESULT_BYTES);
    }

    #[test]
    fn l2_manifest_budget() {
        let manifest = Manifest::load().unwrap();
        let args = json!({"maxBytes": 2048});
        for tool in &manifest.tools {
            let schema = &tool.input_schema["properties"]["maxBytes"];
            assert_eq!(
                reply_budget::requested(tool, &Value::Null),
                Ok(schema["default"].as_u64().unwrap())
            );
            assert_eq!(
                reply_budget::requested(tool, &args),
                Ok(args["maxBytes"].as_u64().unwrap())
            );
            assert!(reply_budget::requested(tool, &json!({"maxBytes": 0})).is_err());
            assert_eq!(
                tool.query_keys.iter().any(|key| key == "maxBytes"),
                matches!(tool.method, manifest::Method::Get)
            );
            assert!(!tool.body_keys.iter().any(|key| key == "maxBytes"));
        }
    }

    fn listed_names(proxy: &Proxy) -> Vec<String> {
        let response = proxy
            .handle(br#"{"jsonrpc":"2.0","id":1,"method":"tools/list"}"#)
            .unwrap();
        response["result"]["tools"]
            .as_array()
            .unwrap()
            .iter()
            .map(|tool| tool["name"].as_str().unwrap().to_string())
            .collect()
    }

    #[test]
    fn agents_see_only_the_tools_that_are_on() {
        let access = Arc::new(Mutex::new(Some(
            r#"{"instance":"a","revision":3,"enabled":true,"tools":["fast","cancel"]}"#.to_string(),
        )));
        let (base_url, _) = fake_bridge_with_access(access.clone());
        let proxy = test_proxy(base_url);
        assert_eq!(listed_names(&proxy), ["fast", "cancel"]);
        *access.lock().unwrap() =
            Some(r#"{"instance":"a","revision":4,"enabled":true,"tools":["slow"]}"#.to_string());
        assert_eq!(listed_names(&proxy), ["slow"]);
    }

    #[test]
    fn l3_updated_mod() {
        let access = Arc::new(Mutex::new(Some(
            r#"{"instance":"a","revision":1,"fingerprint":"old","tools":["fast"]}"#.to_string(),
        )));
        let (base_url, received) = fake_bridge_with_access(access.clone());
        let mut proxy = test_proxy(base_url);
        Arc::get_mut(&mut proxy).unwrap().manifest.fingerprint = "old".into();
        assert_eq!(listed_names(&proxy), ["fast"]);
        let call = |name: &str| {
            let request = json!({"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": name}});
            proxy.handle(request.to_string().as_bytes()).unwrap()
        };
        assert!(call("fresh")["error"].is_object(), "not known yet");

        // The game restarts with a newer mod; the poller asks for access.
        *access.lock().unwrap() = Some(
            r#"{"instance":"b","revision":1,"fingerprint":"new","tools":["fast","fresh"]}"#.into(),
        );
        let (version, _) = proxy.fetch_access().unwrap();
        assert!(proxy.should_notify(&version));
        let first = call("fast");
        assert!(
            first.to_string().contains("New: fresh."),
            "the first reply names the new tool: {first}"
        );
        assert!(
            !call("fast").to_string().contains("New: fresh."),
            "it is said once"
        );
        assert_eq!(call("fresh")["result"]["isError"], false);
        assert_eq!(listed_names(&proxy), ["fast", "fresh"]);

        proxy.fetch_access();
        let fetched = received
            .lock()
            .unwrap()
            .iter()
            .filter(|line| line.contains("/v1/tools"))
            .count();
        assert_eq!(fetched, 1, "the list is fetched once");
    }

    #[test]
    fn l3_context_note() {
        let news = (json!({"newTools": ["fresh"]}), false);
        let mut reply = json!({"data": {"build": {}}});
        assert!(add_news(&mut reply, Some(&news)));
        assert_eq!(
            reply["data"]["build"]["toolListOutdated"]["newTools"],
            json!(["fresh"])
        );
        assert!(!add_news(&mut reply, None));
        assert!(!add_news(&mut json!({"data": {}}), Some(&news)));
    }

    #[test]
    fn every_tool_is_listed_when_rimmcp_cannot_say() {
        let (base_url, _) = fake_bridge_with_access(Arc::new(Mutex::new(None)));
        assert_eq!(listed_names(&test_proxy(base_url)).len(), 4);
        let closed = std::net::TcpListener::bind("127.0.0.1:0").unwrap();
        let address = closed.local_addr().unwrap();
        drop(closed);
        assert_eq!(
            listed_names(&test_proxy(format!("http://{address}"))).len(),
            4
        );
    }

    #[test]
    fn a_change_is_announced_once_and_only_after_the_client_listed() {
        let access = Arc::new(Mutex::new(Some(
            r#"{"instance":"a","revision":1,"tools":["fast"]}"#.to_string(),
        )));
        let (base_url, _) = fake_bridge_with_access(access);
        let proxy = test_proxy(base_url);
        assert!(
            !proxy.should_notify("a:2"),
            "nothing is announced before the first list"
        );
        listed_names(&proxy);
        assert!(
            !proxy.should_notify("a:1"),
            "the version the client listed at is current"
        );
        assert!(proxy.should_notify("a:2"));
        assert!(!proxy.should_notify("a:2"), "a change is announced once");
        assert!(
            proxy.should_notify("b:1"),
            "a restarted RimWorld is a change"
        );
    }

    #[test]
    fn a_fallback_list_is_corrected_even_at_an_announced_version() {
        let access = Arc::new(Mutex::new(Some(
            r#"{"instance":"a","revision":1,"tools":["fast"]}"#.to_string(),
        )));
        let (base_url, _) = fake_bridge_with_access(access.clone());
        let proxy = test_proxy(base_url);
        listed_names(&proxy);
        assert!(proxy.should_notify("a:2"));
        // The client lists again while RimMCP cannot say, so it gets every tool.
        *access.lock().unwrap() = None;
        assert_eq!(listed_names(&proxy).len(), 4);
        assert!(
            proxy.should_notify("a:2"),
            "the fallback list must be corrected when RimMCP answers again"
        );
    }

    #[derive(Clone, Default)]
    struct Captured(Arc<Mutex<Vec<u8>>>);

    impl Write for Captured {
        fn write(&mut self, bytes: &[u8]) -> io::Result<usize> {
            self.0.lock().unwrap().extend_from_slice(bytes);
            Ok(bytes.len())
        }

        fn flush(&mut self) -> io::Result<()> {
            Ok(())
        }
    }

    /// Serves the requests and returns the ids answered, in order, and the bridge requests made.
    fn serve_requests(requests: &[Value]) -> (Vec<Value>, Vec<String>) {
        let input = requests
            .iter()
            .map(Value::to_string)
            .collect::<Vec<_>>()
            .join("\n");
        let output = Captured::default();
        let (proxy, received) = bridge_proxy();
        serve(proxy, io::Cursor::new(input), output.clone()).unwrap();
        let text = String::from_utf8(output.0.lock().unwrap().clone()).unwrap();
        let ids = text
            .lines()
            .map(|line| serde_json::from_str::<Value>(line).unwrap()["id"].clone())
            .collect();
        let received = received.lock().unwrap().clone();
        (ids, received)
    }

    fn served_ids(requests: &[Value]) -> Vec<Value> {
        serve_requests(requests).0
    }

    fn tool_call(id: u64, name: &str) -> Value {
        json!({"jsonrpc": "2.0", "id": id, "method": "tools/call", "params": {"name": name, "arguments": {}}})
    }

    #[test]
    fn calls_name_their_client_and_session() {
        let (_, received) = serve_requests(&[
            json!({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"clientInfo": {"name": "codex-mcp-client", "version": "1"}}}),
            tool_call(2, "fast"),
        ]);
        let line = received
            .iter()
            .find(|line| line.contains("/v1/fast"))
            .expect("the call reached the bridge");
        assert!(line.contains("client=codex-mcp-client"), "{line}");
        assert!(line.contains("session=test"), "{line}");
    }

    #[test]
    fn session_ids_have_eight_digits_and_differ_by_process_and_start_time() {
        const PROCESS: u32 = 4242;
        const SHOWN_BY_THE_MOD: usize = 8;
        let started = SystemTime::UNIX_EPOCH;
        let id = session_id(PROCESS, started);
        assert_eq!(id.len(), SHOWN_BY_THE_MOD);
        assert!(id.bytes().all(|byte| byte.is_ascii_hexdigit()), "{id}");
        assert_eq!(id, session_id(PROCESS, started));
        assert_ne!(id, session_id(PROCESS + 1, started));
        assert_ne!(id, session_id(PROCESS, started + Duration::from_secs(1)));
    }

    #[test]
    fn writes_without_fields_declare_a_body_length() {
        // RimWorld 1.7's HTTP stack refuses a POST or PUT without a body length (HTTP 411).
        let (_, received) = serve_requests(&[tool_call(1, "cancel")]);
        let line = received
            .iter()
            .find(|line| line.contains("/v1/cancel"))
            .expect("the call reached the bridge");
        assert!(
            line.contains("length=Some("),
            "a POST without fields must still declare its body length: {line}"
        );
    }

    #[test]
    fn slow_tool_calls_do_not_hold_up_later_requests() {
        let ids = served_ids(&[
            tool_call(1, "slow"),
            tool_call(2, "fast"),
            json!({"jsonrpc": "2.0", "id": 3, "method": "ping"}),
        ]);
        assert_eq!(ids.len(), 3);
        assert_eq!(
            ids.last(),
            Some(&json!(1)),
            "the slow call must answer last: {ids:?}"
        );
    }

    #[test]
    fn cancelled_tool_calls_get_no_response() {
        let ids = served_ids(&[
            tool_call(1, "slow"),
            json!({"jsonrpc": "2.0", "method": "notifications/cancelled", "params": {"requestId": 1}}),
            tool_call(2, "fast"),
        ]);
        assert_eq!(ids, [json!(2)]);
    }

    #[test]
    fn calls_cancelled_while_queued_never_reach_the_bridge() {
        // Occupy every worker, queue a speed change behind them, then cancel it.
        let mut requests: Vec<Value> = (1..=WORKERS as u64)
            .map(|id| tool_call(id, "slow"))
            .collect();
        requests.push(tool_call(99, "speed"));
        requests.push(json!({"jsonrpc": "2.0", "method": "notifications/cancelled", "params": {"requestId": 99}}));
        let (ids, received) = serve_requests(&requests);
        assert_eq!(ids.len(), WORKERS, "only the slow calls answer: {ids:?}");
        assert_eq!(
            received
                .iter()
                .filter(|line| line.contains("/v1/slow"))
                .count(),
            WORKERS,
            "every slow call must reach the bridge: {received:?}"
        );
        assert!(
            !received.iter().any(|line| line.contains("/v1/speed")),
            "the cancelled call reached the bridge: {received:?}"
        );
    }

    #[test]
    fn initialize_answers_the_version_asked_for_and_says_how_to_start() {
        let proxy = disconnected_proxy();
        let reply = |asked: Value| {
            let request = json!({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": asked}});
            proxy
                .handle(request.to_string().as_bytes())
                .expect("initialize replies")["result"]
                .clone()
        };
        assert_eq!(reply(json!("2025-06-18"))["protocolVersion"], "2025-06-18");
        assert_eq!(reply(json!("2024-11-05"))["protocolVersion"], "2024-11-05");
        assert_eq!(
            reply(json!("1999-01-01"))["protocolVersion"],
            PROTOCOL_VERSIONS[0]
        );
        assert_eq!(reply(Value::Null)["protocolVersion"], PROTOCOL_VERSIONS[0]);
        assert!(reply(Value::Null)["instructions"]
            .as_str()
            .is_some_and(|text| text.contains("get_game_context")));
    }

    #[test]
    fn specialist_roles_receive_their_own_workflow() {
        let mut proxy = disconnected_proxy();
        for (role, expected) in [
            ("main", "Give every advance_time a speed"),
            ("steward", "work priorities, schedules and bed owners"),
            ("tactician", "tested with preview_fight"),
            ("land-advisor", "Compare candidate sites"),
            ("researcher", "versioned references"),
            ("sentinel", "One agent, main, owns the clock"),
        ] {
            proxy.role = Some(role.into());
            assert!(proxy.instructions().contains(expected), "{role}");
        }
    }

    #[test]
    fn scoped_client_can_discover_and_read_the_guide_offline() {
        let mut proxy = disconnected_proxy();
        proxy.allowed_tools = Some(HashSet::new());
        proxy.role = Some("scribe".into());
        let request = |method, params| {
            let request = json!({"jsonrpc": "2.0", "id": 1, "method": method, "params": params});
            proxy.handle(request.to_string().as_bytes()).unwrap()
        };

        let init = request("initialize", json!({}));
        assert_eq!(init["result"]["capabilities"]["resources"], json!({}));
        let instructions = init["result"]["instructions"].as_str().unwrap();
        assert!(instructions.contains("zero live reads is normal"));
        assert!(instructions.contains(GUIDE_URI));
        assert!(!instructions.contains("Start with get_game_context"));

        let listed = request("resources/list", json!({}));
        assert_eq!(listed["result"]["resources"][0]["uri"], GUIDE_URI);
        let read = request("resources/read", json!({"uri": GUIDE_URI}));
        assert_eq!(read["result"]["contents"][0]["text"], GUIDE);
        let unknown = request("resources/read", json!({"uri": "file:///etc/passwd"}));
        assert_eq!(unknown["error"]["code"], RESOURCE_NOT_FOUND);
        let missing = request("resources/read", json!({}));
        assert_eq!(missing["error"]["code"], INVALID_PARAMS);
    }

    #[test]
    fn every_path_argument_of_its_schema_type_fills_the_path() {
        let manifest = Manifest::load().expect("the manifest loads");
        for tool in &manifest.tools {
            let mut args = serde_json::Map::new();
            for segment in tool.path_template.split('/') {
                let Some(name) = segment.strip_prefix('{').and_then(|s| s.strip_suffix('}')) else {
                    continue;
                };
                let kind = tool
                    .input_schema
                    .get("properties")
                    .and_then(|properties| properties.get(name))
                    .and_then(|property| property.get("type"))
                    .and_then(Value::as_str);
                let value = match kind {
                    Some("integer" | "number") => json!(7),
                    Some("string") => json!("id7"),
                    other => panic!("{}: path argument {name} has type {other:?}", tool.name),
                };
                args.insert(name.into(), value);
            }
            let args_count = args.len();
            let path = build_path(tool, &Value::Object(args))
                .expect("the path builds")
                .unwrap_or_else(|| panic!("{}: a path argument was taken as missing", tool.name));
            assert!(
                !path.contains('{') && (args_count == 0 || path.contains('7')),
                "{}: {path}",
                tool.name
            );
        }
    }
    #[test]
    fn e7_selector_encoding() {
        let manifest = Manifest::load().unwrap();
        let tool = manifest
            .tools
            .iter()
            .find(|tool| tool.name == "find_things")
            .unwrap();
        let args = json!({
            "area": {"x": 12, "z": 7, "radius": 0},
            "filter": {"query": "steel & slag", "def": ["Steel", "ChunkSlagSteel"], "forbidden": false},
            "fields": ["id", "def", "cell"]
        });
        let path = build_path(tool, &args).unwrap().unwrap();
        assert!(path.contains("area.radius=0&area.x=12&area.z=7"));
        assert!(path.contains("filter.def=Steel%2CChunkSlagSteel&filter.forbidden=False"));
        assert!(path.contains("filter.query=steel%20%26%20slag"));
        assert!(path.contains("fields=id%2Cdef%2Ccell"));
        assert!(build_path(tool, &json!({"area": "map"})).is_err());
        assert!(build_path(tool, &json!({"area": {"unknown": true}})).is_err());
    }

    #[test]
    fn e6_batch_routing() {
        let manifest = Manifest::load().unwrap();
        for (name, key) in [
            ("get_pawn", "id"),
            ("get_building", "id"),
            ("list_gizmos", "thingId"),
        ] {
            let tool = manifest
                .tools
                .iter()
                .find(|tool| tool.name == name)
                .unwrap();
            let batch = build_path(tool, &json!({"ids": ["first", "second", "first"]}))
                .unwrap()
                .unwrap();
            assert!(batch.contains("/~batch"));
            assert!(batch.ends_with("?ids=first%2Csecond%2Cfirst"));
            let single = build_path(tool, &json!({key: "one"})).unwrap().unwrap();
            assert!(single.contains("/one"));
            assert!(build_path(tool, &json!({key: "one", "ids": ["two"]})).is_err());
            assert!(build_path(tool, &json!({"ids": ["one,two"]})).is_err());
            assert!(build_path(tool, &json!({"ids": []})).is_err());
        }
    }
}

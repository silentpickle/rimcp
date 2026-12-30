//! The helper's behaviour as an MCP client sees it, against stand-in bridges.

#![expect(
    clippy::cast_possible_truncation,
    reason = "test sizes are small constants that fit in usize on every target"
)]
#![expect(
    clippy::format_push_string,
    reason = "baseline: the fake bridge builds its caller label with format!"
)]

use super::*;
use crate::instructions::{GUIDE, GUIDE_URI};
use crate::protocol::RESOURCE_NOT_FOUND;
use crate::settings::{access_poll_seconds, valid_role, ACCESS_POLL_SECONDS};
use crate::stdio::WORKERS;
use std::io::{BufRead, Write};
use std::thread;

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
                            caller.push_str(&format!(" {label}={}", header[name.len()..].trim()));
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
        let request =
            json!({"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": name}});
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
    requests.push(
        json!({"jsonrpc": "2.0", "method": "notifications/cancelled", "params": {"requestId": 99}}),
    );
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

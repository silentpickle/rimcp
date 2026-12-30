//! Characterization pins for `Proxy::dispatch` and `Proxy::call`: every branch's whole reply, and
//! every request the bridge received, compared with `pins_golden.json`. A refactor of either function
//! must leave this file and the golden unchanged.

use super::*;
use crate::bridge::MAX_HEADER_TEXT;
use crate::instructions::GUIDE;
use std::io::{BufRead, Write};
use std::net::TcpListener;
use std::thread;

const GOLDEN: &str = include_str!("pins_golden.json");
const BUDGET_DEFAULT: u64 = 4096;
const BUDGET_MIN: u64 = 1024;
const BUDGET_MAX: u64 = 32768;
// A read reply over the smallest budget but inside the default one.
const BUDGET_REPLY_PADDING: usize = 2000;

/// A bridge that answers by path and records each request: its line, headers (without the
/// host, whose port changes) sorted by name, and body.
fn recording_bridge() -> (String, Arc<Mutex<Vec<String>>>) {
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let address = listener.local_addr().unwrap();
    let received = Arc::new(Mutex::new(Vec::new()));
    let log = received.clone();
    thread::spawn(move || {
        for stream in listener.incoming().flatten() {
            let log = log.clone();
            thread::spawn(move || answer(&stream, &log));
        }
    });
    (format!("http://{address}"), received)
}

fn answer(stream: &std::net::TcpStream, log: &Mutex<Vec<String>>) {
    let mut reader = io::BufReader::new(stream.try_clone().unwrap());
    let mut line = String::new();
    reader.read_line(&mut line).unwrap();
    let mut headers = Vec::new();
    let mut length = 0;
    let mut header = String::new();
    while reader.read_line(&mut header).unwrap() > 2 {
        let lower = header.trim().to_ascii_lowercase();
        if let Some(value) = lower.strip_prefix("content-length:") {
            length = value.trim().parse().unwrap();
        }
        if !lower.starts_with("host:") {
            headers.push(lower);
        }
        header.clear();
    }
    headers.sort();
    let mut body = vec![0; length];
    io::Read::read_exact(&mut reader, &mut body).unwrap();
    log.lock().unwrap().push(format!(
        "{} | {} | {}",
        line.trim(),
        headers.join("; "),
        String::from_utf8_lossy(&body)
    ));
    let (status, reply) = reply_for(&line);
    let mut stream = stream;
    write!(
        stream,
        "HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n",
        reply.len()
    )
    .unwrap();
    stream.write_all(&reply).unwrap();
}

fn reply_for(line: &str) -> (&'static str, Vec<u8>) {
    let limit = usize::try_from(MAX_BRIDGE_REPLY_BYTES).unwrap();
    if line.contains("/v1/refused") {
        return ("409 Conflict", br#"{"error":"The game refused."}"#.to_vec());
    }
    if line.contains("/v1/oversized") {
        return ("200 OK", vec![b' '; limit + 1]);
    }
    if line.contains("/v1/exact") {
        return ("200 OK", vec![b' '; limit]);
    }
    if line.contains("/v1/notutf8") {
        return ("200 OK", b"{\"label\":\"\xff\"}".to_vec());
    }
    if line.contains("/v1/budget") {
        let padding = "x".repeat(BUDGET_REPLY_PADDING);
        return (
            "200 OK",
            format!(r#"{{"tick":9,"pad":"{padding}"}}"#).into_bytes(),
        );
    }
    (
        "200 OK",
        br#"{"tick":7,"loadId":"load-1","data":{"x":1}}"#.to_vec(),
    )
}

fn tool(name: &str, method: manifest::Method, path: &str) -> Tool {
    Tool {
        name: name.into(),
        group: "observe".into(),
        description: format!("The {name} tool."),
        input_schema: Map::new(),
        annotations: Map::new(),
        method,
        path_template: path.into(),
        query_keys: Vec::new(),
        body_keys: Vec::new(),
    }
}

fn pin_tools() -> Vec<Tool> {
    let get = |name: &str| tool(name, manifest::Method::Get, &format!("/v1/{name}"));
    let mut budget = get("budget");
    budget.input_schema = json!({"type": "object", "properties": {"maxBytes": {
        "type": "integer", "default": BUDGET_DEFAULT, "minimum": BUDGET_MIN, "maximum": BUDGET_MAX
    }}})
    .as_object()
    .unwrap()
    .clone();
    let mut read = get("read");
    read.query_keys = vec!["q".into(), "Q".into()];
    let mut thing = tool("thing", manifest::Method::Get, "/v1/thing/{id}");
    thing.query_keys = vec!["ids".into()];
    let mut order = tool("order", manifest::Method::Post, "/v1/order");
    order.group = "time".into();
    order.body_keys = vec!["a".into(), "b".into(), "c".into()];
    vec![
        read,
        budget,
        thing,
        order,
        get("refused"),
        get("oversized"),
        get("exact"),
        get("notutf8"),
        get("hidden"),
    ]
}

fn pin_proxy(base_url: String) -> Proxy {
    Proxy {
        manifest: Manifest {
            version: "pin".into(),
            fingerprint: String::new(),
            tools: pin_tools(),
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
        session: "pin-session".into(),
        play_metrics: Mutex::default(),
        updates: Updates::default(),
    }
}

/// A base URL nothing listens on: the port was free a moment ago.
fn closed_url() -> String {
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let address = listener.local_addr().unwrap();
    drop(listener);
    format!("http://{address}")
}

fn dispatched(proxy: &Proxy, raw: &str) -> Value {
    match proxy.dispatch(raw.as_bytes()) {
        Dispatch::Reply(reply) => json!({"reply": reply}),
        Dispatch::Silent => json!("silent"),
        Dispatch::Call(id, params) => json!({"call": {"id": id, "params": params}}),
    }
}

/// Replaces what changes from run to run: the bridge address, the OS's wording of a refused
/// connection, and the guide's text (pinned by equality instead).
fn normalized(value: &Value, base_url: &str) -> Value {
    let text = value.to_string().replace(base_url, "BASE");
    let mut value: Value = serde_json::from_str(&text).unwrap();
    normalize_strings(&mut value);
    value
}

fn normalize_strings(value: &mut Value) {
    match value {
        Value::String(text) if text == GUIDE => *text = "<guide>".into(),
        Value::String(text) if text.starts_with("Unable to reach RimMCP at BASE: ") => {
            *text = "Unable to reach RimMCP at BASE: <transport error>".into();
        }
        Value::Array(items) => items.iter_mut().for_each(normalize_strings),
        Value::Object(fields) => fields.values_mut().for_each(normalize_strings),
        _ => {}
    }
}

const DISPATCH_CASES: [(&str, &str); 30] = [
    ("invalid json", "{"),
    ("not an object", "[1]"),
    (
        "duplicate keys",
        r#"{"jsonrpc":"2.0","id":1,"id":2,"method":"ping"}"#,
    ),
    (
        "id of the wrong type",
        r#"{"jsonrpc":"2.0","id":true,"method":"ping"}"#,
    ),
    ("old jsonrpc", r#"{"jsonrpc":"1.0","id":1,"method":"ping"}"#),
    ("no jsonrpc", r#"{"id":1,"method":"ping"}"#),
    ("no method", r#"{"jsonrpc":"2.0","id":1}"#),
    ("blank method", r#"{"jsonrpc":"2.0","id":1,"method":"  "}"#),
    (
        "method not a string",
        r#"{"jsonrpc":"2.0","id":1,"method":3}"#,
    ),
    ("ping notification", r#"{"jsonrpc":"2.0","method":"ping"}"#),
    (
        "cancel without params",
        r#"{"jsonrpc":"2.0","method":"notifications/cancelled"}"#,
    ),
    ("ping", r#"{"jsonrpc":"2.0","id":1,"method":"ping"}"#),
    (
        "ping with a null id",
        r#"{"jsonrpc":"2.0","id":null,"method":"ping"}"#,
    ),
    (
        "ping with a string id",
        r#"{"jsonrpc":"2.0","id":"a","method":"ping"}"#,
    ),
    (
        "initialize at an older version",
        r#"{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","clientInfo":{"name":"codex"}}}"#,
    ),
    (
        "initialize at an unknown version",
        r#"{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"1999-01-01"}}"#,
    ),
    (
        "initialize without params",
        r#"{"jsonrpc":"2.0","id":1,"method":"initialize"}"#,
    ),
    (
        "initialized with an id",
        r#"{"jsonrpc":"2.0","id":1,"method":"notifications/initialized"}"#,
    ),
    (
        "initialized notification",
        r#"{"jsonrpc":"2.0","method":"notifications/initialized"}"#,
    ),
    (
        "resources list",
        r#"{"jsonrpc":"2.0","id":1,"method":"resources/list"}"#,
    ),
    (
        "resource templates",
        r#"{"jsonrpc":"2.0","id":1,"method":"resources/templates/list"}"#,
    ),
    (
        "read the guide",
        r#"{"jsonrpc":"2.0","id":1,"method":"resources/read","params":{"uri":"rimcp://guide/getting-started"}}"#,
    ),
    (
        "read another resource",
        r#"{"jsonrpc":"2.0","id":1,"method":"resources/read","params":{"uri":"rimcp://other"}}"#,
    ),
    (
        "read without a uri",
        r#"{"jsonrpc":"2.0","id":1,"method":"resources/read","params":{"uri":5}}"#,
    ),
    (
        "tools list while unreachable",
        r#"{"jsonrpc":"2.0","id":1,"method":"tools/list"}"#,
    ),
    (
        "tools call",
        r#"{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"read","arguments":{"q":"x"}}}"#,
    ),
    (
        "tools call without params",
        r#"{"jsonrpc":"2.0","id":"c","method":"tools/call"}"#,
    ),
    (
        "unknown method",
        r#"{"jsonrpc":"2.0","id":5,"method":"tools/nope"}"#,
    ),
    (
        "unknown method with a null id",
        r#"{"jsonrpc":"2.0","id":null,"method":"tools/nope"}"#,
    ),
    (
        "unknown notification",
        r#"{"jsonrpc":"2.0","method":"tools/nope"}"#,
    ),
];

fn dispatch_pins() -> Value {
    let base_url = closed_url();
    let mut pins = Map::new();
    for (name, raw) in DISPATCH_CASES {
        let proxy = pin_proxy(base_url.clone());
        let reply = dispatched(&proxy, raw);
        let client = proxy.client.lock().unwrap().clone();
        pins.insert(
            name.into(),
            normalized(&json!({"dispatch": reply, "client": client}), &base_url),
        );
    }
    Value::Object(pins)
}

/// The client name initialize keeps: cleaned to header text, or none when nothing is left.
fn client_name_pins() -> Value {
    let names = ["  co\u{7}dex\t  ", "   ", &"n".repeat(MAX_HEADER_TEXT + 1)];
    let proxy = pin_proxy(closed_url());
    let kept: Vec<Value> = names
        .iter()
        .map(|name| {
            let request = json!({"jsonrpc": "2.0", "id": 1, "method": "initialize",
                "params": {"clientInfo": {"name": name}}});
            proxy.dispatch(request.to_string().as_bytes());
            json!(proxy.client.lock().unwrap().clone())
        })
        .collect();
    Value::Array(kept)
}

/// A cancel notification marks a call in progress as cancelled, and ignores one that is not.
fn cancel_pins() -> Value {
    let proxy = pin_proxy(closed_url());
    let cancel = |id: &str| {
        let request = json!({"jsonrpc": "2.0", "method": "notifications/cancelled",
            "params": {"requestId": id}});
        dispatched(&proxy, &request.to_string())
    };
    proxy.begin(&json!("running"));
    let reply = cancel("running");
    let other = cancel("unknown");
    json!({
        "reply": reply,
        "unknownReply": other,
        "runningCancelled": proxy.withdraw_if_cancelled(&json!("running")),
        "unknownCancelled": proxy.withdraw_if_cancelled(&json!("unknown")),
    })
}

const CALL_CASES: [(&str, &str); 18] = [
    ("no name", r"{}"),
    ("blank name", r#"{"name":"  "}"#),
    ("unknown tool", r#"{"name":"nope"}"#),
    ("outside the scope", r#"{"name":"hidden"}"#),
    (
        "budget below its minimum",
        r#"{"name":"budget","arguments":{"maxBytes":10}}"#,
    ),
    (
        "budget at its minimum, reply over it",
        r#"{"name":"budget","arguments":{"maxBytes":1024}}"#,
    ),
    ("budget by default", r#"{"name":"budget"}"#),
    (
        "missing path argument",
        r#"{"name":"thing","arguments":{}}"#,
    ),
    (
        "id and ids together",
        r#"{"name":"thing","arguments":{"id":"a","ids":["b"]}}"#,
    ),
    (
        "batch ids",
        r#"{"name":"thing","arguments":{"ids":["a b","c"]}}"#,
    ),
    ("path id", r#"{"name":"thing","arguments":{"id":"a/b"}}"#),
    (
        "read with a query",
        r#"{"name":"read","arguments":{"q":"x y","Q":"dup"}}"#,
    ),
    (
        "order with a body",
        r#"{"name":"order","arguments":{"a":1,"b":null,"c":"z","d":2}}"#,
    ),
    ("order without arguments", r#"{"name":"order"}"#),
    ("bridge refusal", r#"{"name":"refused"}"#),
    ("bridge reply over the ceiling", r#"{"name":"oversized"}"#),
    ("bridge reply at the ceiling", r#"{"name":"exact"}"#),
    ("bridge reply not UTF-8", r#"{"name":"notutf8"}"#),
];

fn call_pins() -> Value {
    let (base_url, received) = recording_bridge();
    let mut pins = Map::new();
    for (name, params) in CALL_CASES {
        let mut proxy = pin_proxy(base_url.clone());
        proxy.allowed_tools = Some(
            pin_tools()
                .iter()
                .map(|tool| tool.name.clone())
                .filter(|name| name != "hidden")
                .collect(),
        );
        received.lock().unwrap().clear();
        let reply = proxy.call(&json!(1), &serde_json::from_str(params).unwrap());
        let requests = received.lock().unwrap().clone();
        pins.insert(
            name.into(),
            normalized(&json!({"reply": reply, "requests": requests}), &base_url),
        );
    }
    Value::Object(pins)
}

/// A call names its client, role and session, and sends the token, as headers.
fn caller_pins() -> Value {
    let (base_url, received) = recording_bridge();
    let mut proxy = pin_proxy(base_url.clone());
    proxy.role = Some("scribe".into());
    proxy.authorization = Some(HeaderValue::from_static("Bearer pin-token"));
    proxy.dispatch(br#"{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"clientInfo":{"name":"codex"}}}"#);
    let reply = proxy.call(
        &json!("x"),
        &json!({"name": "order", "arguments": {"a": true}}),
    );
    let requests = received.lock().unwrap().clone();
    normalized(&json!({"reply": reply, "requests": requests}), &base_url)
}

fn transport_pins() -> Value {
    let base_url = closed_url();
    let proxy = pin_proxy(base_url.clone());
    normalized(&proxy.call(&json!(2), &json!({"name": "read"})), &base_url)
}

fn all_pins() -> Value {
    json!({
        "dispatch": dispatch_pins(),
        "clientNames": client_name_pins(),
        "cancel": cancel_pins(),
        "call": call_pins(),
        "caller": caller_pins(),
        "transport": transport_pins(),
    })
}

#[test]
fn dispatch_and_call_replies_match_the_golden() {
    let golden: Value = serde_json::from_str(GOLDEN).unwrap();
    let actual = all_pins();
    for section in [
        "dispatch",
        "clientNames",
        "cancel",
        "call",
        "caller",
        "transport",
    ] {
        assert_eq!(
            actual[section], golden[section],
            "pinned section {section} changed"
        );
    }
    assert_eq!(actual, golden);
}

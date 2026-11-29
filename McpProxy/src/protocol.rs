use serde::de::{IgnoredAny, MapAccess, Visitor};
use serde::{Deserialize, Deserializer};
use serde_json::{json, Map, Value};
use std::fmt;

// JSON-RPC 2.0 error codes, plus MCP's code for an unknown resource.
pub const PARSE_ERROR: i32 = -32700;
pub const INVALID_REQUEST: i32 = -32600;
pub const METHOD_NOT_FOUND: i32 = -32601;
pub const INVALID_PARAMS: i32 = -32602;
pub const INTERNAL_ERROR: i32 = -32603;
pub const RESOURCE_NOT_FOUND: i32 = -32002;

struct Envelope {
    fields: Map<String, Value>,
    duplicate: bool,
}

impl<'de> Deserialize<'de> for Envelope {
    fn deserialize<D: Deserializer<'de>>(deserializer: D) -> Result<Self, D::Error> {
        struct EnvelopeVisitor;
        impl<'de> Visitor<'de> for EnvelopeVisitor {
            type Value = Envelope;
            fn expecting(&self, formatter: &mut fmt::Formatter) -> fmt::Result {
                formatter.write_str("a JSON-RPC object")
            }
            fn visit_map<A: MapAccess<'de>>(self, mut map: A) -> Result<Envelope, A::Error> {
                let mut fields = Map::new();
                let mut duplicate = false;
                while let Some((key, value)) = map.next_entry::<String, Value>()? {
                    duplicate |= fields.insert(key, value).is_some();
                }
                Ok(Envelope { fields, duplicate })
            }
        }
        deserializer.deserialize_map(EnvelopeVisitor)
    }
}

pub fn parse(raw: &[u8]) -> Result<Map<String, Value>, Value> {
    let parse_error = || failure(&Value::Null, PARSE_ERROR, "Parse error: invalid JSON.");
    if raw.iter().find(|byte| !byte.is_ascii_whitespace()) != Some(&b'{') {
        // Consume non-object values too, so malformed JSON still gets a parse error.
        serde_json::from_slice::<IgnoredAny>(raw).map_err(|_| parse_error())?;
        return Err(failure(
            &Value::Null,
            INVALID_REQUEST,
            "Request must be an object.",
        ));
    }
    let envelope: Envelope = serde_json::from_slice(raw).map_err(|_| parse_error())?;
    if envelope.duplicate {
        return Err(failure(
            &Value::Null,
            INVALID_REQUEST,
            "Request contains duplicate property names.",
        ));
    }
    Ok(envelope.fields)
}

pub fn failure(id: &Value, code: i32, message: &str) -> Value {
    json!({"jsonrpc": "2.0", "id": id, "error": {"code": code, "message": message}})
}

#[expect(
    clippy::needless_pass_by_value,
    reason = "baseline: every caller builds the value for this reply and gives it up here"
)]
pub fn result(id: &Value, value: Value) -> Value {
    json!({"jsonrpc": "2.0", "id": id, "result": value})
}

pub fn tool_error(message: &str) -> Value {
    json!({"content": [{"type": "text", "text": message}], "isError": true})
}

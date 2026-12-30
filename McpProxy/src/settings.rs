//! The settings a client passes in the environment, checked.

use crate::ProxyError;
use std::env;

// Longest RIMCP_ROLE.
const MAX_ROLE_LENGTH: usize = 32;
// How often the proxy asks RimMCP whether the tools that are on changed, by default.
pub(super) const ACCESS_POLL_SECONDS: u64 = 5;

pub(super) fn optional_env(name: &str) -> Result<Option<String>, ProxyError> {
    match env::var(name) {
        Ok(value) => Ok(Some(value)),
        Err(env::VarError::NotPresent) => Ok(None),
        Err(_) => Err(format!("{name} must be valid UTF-8.").into()),
    }
}

/// Seconds between access checks from `RIMCP_ACCESS_POLL_SECONDS` (0 turns them off), or the default.
pub(super) fn access_poll_seconds(value: Option<String>) -> Result<u64, ProxyError> {
    let Some(value) = value else {
        return Ok(ACCESS_POLL_SECONDS);
    };
    value.trim().parse::<u64>().map_err(|_| {
        "RIMCP_ACCESS_POLL_SECONDS must be a whole number of seconds (0 turns access checks off)."
            .into()
    })
}

pub(super) fn access_poll_from_env() -> Result<u64, ProxyError> {
    access_poll_seconds(optional_env("RIMCP_ACCESS_POLL_SECONDS")?)
}

pub(super) fn role_from_env() -> Result<Option<String>, ProxyError> {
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

pub(super) fn valid_role(role: &str) -> bool {
    !role.is_empty()
        && role.len() <= MAX_ROLE_LENGTH
        && role
            .bytes()
            .all(|byte| byte.is_ascii_alphanumeric() || b"_-".contains(&byte))
}

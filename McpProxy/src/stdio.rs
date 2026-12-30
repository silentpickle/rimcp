//! The stdio side: reads one request a line in order, runs tool calls on worker threads, and tells the
//! client when the tools that are on change.

use crate::protocol::{failure, INVALID_REQUEST};
use crate::{Dispatch, Proxy, ProxyError, BYTES_PER_MIB};
use serde_json::{json, Value};
use std::io::{self, BufRead, Read, Write};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{mpsc, Arc, Mutex};
use std::thread;
use std::time::Duration;

const MAX_REQUEST_BYTES: u64 = BYTES_PER_MIB;
pub(super) const WORKERS: usize = 8;
// How often the access poller wakes to check whether its interval has passed.
const POLL_TICK: Duration = Duration::from_millis(100);

/// Reads requests in order but runs tool calls on worker threads, so a slow call does not hold up
/// pings or other calls. Responses carry their request ids and may arrive in any order.
#[expect(
    clippy::needless_pass_by_value,
    reason = "baseline: serve could borrow the proxy and hand clones to its workers"
)]
pub(super) fn serve<W: Write + Send + 'static>(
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

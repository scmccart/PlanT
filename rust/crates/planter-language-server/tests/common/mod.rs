//! A scripted LSP client that drives the server's protocol loop over an in-memory connection.

#![allow(dead_code)] // Each test binary uses part of this helper.

use std::collections::VecDeque;
use std::path::{Path, PathBuf};
use std::thread::JoinHandle;
use std::time::Duration;

use lsp_server::{Connection, Message, Notification, Request, RequestId, Response};
use planter_language::Position;
use planter_language_server::server::{self, Exit, ServerError};
use serde_json::{Value, json};

const TIMEOUT: Duration = Duration::from_secs(20);

/// The directory holding this crate's fixtures.
pub fn fixtures() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("tests/fixtures")
}

/// A fixture's text, byte-exact.
pub fn fixture(name: &str) -> String {
    let path = fixtures().join(name);
    std::fs::read_to_string(&path).unwrap_or_else(|error| panic!("{}: {error}", path.display()))
}

/// `object` with `key` set to `value`.
pub fn with(mut object: Value, key: &str, value: Value) -> Value {
    object[key] = value;
    object
}

/// Client capabilities offering UTF-32 positions.
pub fn utf32_capabilities() -> Value {
    json!({ "general": { "positionEncodings": ["utf-32", "utf-16"] } })
}

/// Client capabilities offering only the default UTF-16.
pub fn utf16_capabilities() -> Value {
    json!({ "general": { "positionEncodings": ["utf-16"] } })
}

pub struct Client {
    connection: Connection,
    server: Option<JoinHandle<Result<Exit, ServerError>>>,
    next_id: i32,
    /// The server's `initialize` result.
    pub initialize_result: Value,
    /// Notifications received but not yet taken.
    pub notifications: VecDeque<Notification>,
    /// Requests the server sent to the client (already answered with `null`, or with an
    /// error when `reject_server_requests` is set).
    pub server_requests: Vec<Request>,
    /// Answer the server's requests with an error instead of `null`.
    pub reject_server_requests: bool,
}

impl Client {
    /// Starts a server on its own thread and completes the handshake with `capabilities`.
    pub fn start(capabilities: Value) -> Self {
        let (client, server) = Connection::memory();
        let handle = std::thread::spawn(move || server::run(&server));
        let mut this = Self {
            connection: client,
            server: Some(handle),
            next_id: 0,
            initialize_result: Value::Null,
            notifications: VecDeque::new(),
            server_requests: Vec::new(),
            reject_server_requests: false,
        };
        this.initialize_result = this.request(
            "initialize",
            with(
                json!({ "processId": null, "rootUri": null }),
                "capabilities",
                capabilities,
            ),
        );
        this.notify("initialized", json!({}));
        this
    }

    /// A client offering UTF-32.
    pub fn utf32() -> Self {
        Self::start(utf32_capabilities())
    }

    fn receive(&mut self) -> Message {
        self.connection
            .receiver
            .recv_timeout(TIMEOUT)
            .expect("the server answers in time")
    }

    /// Sends a request and returns its result, buffering everything else that arrives first.
    pub fn request(&mut self, method: &str, params: Value) -> Value {
        match self.request_result(method, params) {
            Ok(value) => value,
            Err(error) => panic!("{method} failed: {error}"),
        }
    }

    /// Sends a request and returns its result or its error's message.
    pub fn request_result(&mut self, method: &str, params: Value) -> Result<Value, String> {
        self.next_id += 1;
        let id = RequestId::from(self.next_id);
        self.connection
            .sender
            .send(Request::new(id.clone(), method.to_owned(), params).into())
            .unwrap();
        loop {
            match self.receive() {
                Message::Response(Response {
                    id: got,
                    response_result,
                }) if got == id => {
                    return response_result.map_err(|error| error.message);
                }
                message => self.buffer(message),
            }
        }
    }

    fn buffer(&mut self, message: Message) {
        match message {
            Message::Notification(notification) => self.notifications.push_back(notification),
            Message::Request(request) => {
                let response = if self.reject_server_requests {
                    Response::new_err(request.id.clone(), -32601, "not supported".to_owned())
                } else {
                    Response::new_ok(request.id.clone(), Value::Null)
                };
                self.connection.sender.send(response.into()).unwrap();
                self.server_requests.push(request);
            }
            Message::Response(response) => panic!("unexpected response {response:?}"),
        }
    }

    pub fn notify(&self, method: &str, params: Value) {
        self.connection
            .sender
            .send(Notification::new(method.to_owned(), params).into())
            .unwrap();
    }

    /// Waits for the next notification with `method` (taking buffered ones first) and returns
    /// its params.
    pub fn wait_for(&mut self, method: &str, matches: impl Fn(&Value) -> bool) -> Value {
        if let Some(index) = self
            .notifications
            .iter()
            .position(|n| n.method == method && matches(&n.params))
        {
            return self.notifications.remove(index).unwrap().params;
        }
        loop {
            match self.receive() {
                Message::Notification(n) if n.method == method && matches(&n.params) => {
                    return n.params;
                }
                message => self.buffer(message),
            }
        }
    }

    /// Waits for the next diagnostics published for `uri`.
    pub fn diagnostics(&mut self, uri: &str) -> Vec<Value> {
        let params = self.wait_for("textDocument/publishDiagnostics", |params| {
            params["uri"] == uri
        });
        params["diagnostics"].as_array().unwrap().clone()
    }

    /// Opens a document and returns the diagnostics published for it.
    pub fn open(&mut self, uri: &str, text: &str) -> Vec<Value> {
        self.notify(
            "textDocument/didOpen",
            json!({ "textDocument": {
                "uri": uri, "languageId": "plant", "version": 1, "text": text
            } }),
        );
        self.diagnostics(uri)
    }

    /// Sends `shutdown` then `exit` and returns how the server's loop ended.
    pub fn shutdown(mut self) -> Exit {
        assert_eq!(self.request("shutdown", Value::Null), Value::Null);
        self.exit()
    }

    /// Sends `exit` (with or without an earlier `shutdown`) and returns how the loop ended.
    pub fn exit(mut self) -> Exit {
        self.notify("exit", Value::Null);
        self.server
            .take()
            .unwrap()
            .join()
            .expect("the server thread does not panic")
            .expect("the session ends without a protocol error")
    }
}

/// The protocol position (UTF-32) of the start of the `nth` (0-based) occurrence of `needle`,
/// plus `offset` code points.
pub fn find(text: &str, needle: &str, nth: usize, offset: usize) -> Value {
    let position = find_position(text, needle, nth, offset);
    json!({ "line": position.line() - 1, "character": position.column() - 1 })
}

/// The language position of the start of the `nth` occurrence of `needle`, plus `offset` code
/// points. The text must hold no byte order mark.
pub fn find_position(text: &str, needle: &str, nth: usize, offset: usize) -> Position {
    let byte = text
        .match_indices(needle)
        .nth(nth)
        .unwrap_or_else(|| panic!("`{needle}` occurs {} times", nth + 1))
        .0;
    let before = &text[..byte];
    let line = before.matches('\n').count() + 1;
    let line_start = before.rfind('\n').map_or(0, |i| i + 1);
    let column = text[line_start..byte].chars().count() + 1 + offset;
    Position::new(line, column)
}

/// A protocol range (UTF-32) from `start`, `length` code points long, on one line.
pub fn range_of(text: &str, needle: &str, nth: usize, length: usize) -> Value {
    let start = find_position(text, needle, nth, 0);
    json!({
        "start": { "line": start.line() - 1, "character": start.column() - 1 },
        "end": { "line": start.line() - 1, "character": start.column() - 1 + length },
    })
}

/// The `code` of each diagnostic.
pub fn codes(diagnostics: &[Value]) -> Vec<String> {
    diagnostics
        .iter()
        .map(|d| d["code"].as_str().unwrap().to_owned())
        .collect()
}

/// A fresh, empty directory removed on drop.
pub struct TempDir(PathBuf);

impl TempDir {
    pub fn new(name: &str) -> Self {
        let nanos = std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .unwrap()
            .as_nanos();
        let path = std::env::temp_dir().join(format!(
            "planter-language-server-{name}-{}-{nanos}",
            std::process::id()
        ));
        std::fs::create_dir_all(&path).unwrap();
        Self(path)
    }

    pub fn path(&self) -> &Path {
        &self.0
    }

    /// Writes `text` to `relative`, creating its folders.
    pub fn write(&self, relative: &str, text: &str) -> PathBuf {
        let path = self.0.join(relative);
        std::fs::create_dir_all(path.parent().unwrap()).unwrap();
        std::fs::write(&path, text).unwrap();
        path
    }
}

impl Drop for TempDir {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}

/// The `file:` URI of an absolute path.
pub fn file_uri(path: &Path) -> String {
    let text = path.to_string_lossy().replace('\\', "/");
    let encoded = text.replace('%', "%25").replace(' ', "%20");
    if encoded.starts_with('/') {
        format!("file://{encoded}")
    } else {
        format!("file:///{encoded}")
    }
}

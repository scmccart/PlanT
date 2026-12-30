//! The protocol handshake, shutdown, and the `--version` flag.

mod common;

use std::io::{Read, Write};
use std::process::{Command, Stdio};

use common::{Client, utf16_capabilities, utf32_capabilities};
use planter_language_server::server::Exit;
use serde_json::{Value, json};

#[test]
fn initialize_reports_server_info_and_utf32_when_offered() {
    let client = Client::start(utf32_capabilities());
    let result = &client.initialize_result;
    assert_eq!(result["serverInfo"]["name"], "planter-language-server");
    assert_eq!(result["serverInfo"]["version"], env!("CARGO_PKG_VERSION"));
    assert_eq!(result["capabilities"]["positionEncoding"], "utf-32");
    // Full-document sync.
    assert_eq!(result["capabilities"]["textDocumentSync"]["change"], 1);
    for feature in [
        "documentSymbolProvider",
        "definitionProvider",
        "referencesProvider",
        "hoverProvider",
        "documentFormattingProvider",
    ] {
        assert_eq!(result["capabilities"][feature], true, "{feature}");
    }
    assert_eq!(
        result["capabilities"]["completionProvider"]["triggerCharacters"],
        json!(["?"])
    );
    assert_eq!(client.shutdown(), Exit::Clean);
}

#[test]
fn falls_back_to_utf16() {
    for capabilities in [utf16_capabilities(), json!({})] {
        let client = Client::start(capabilities);
        assert_eq!(
            client.initialize_result["capabilities"]["positionEncoding"],
            "utf-16"
        );
        assert_eq!(client.shutdown(), Exit::Clean);
    }
}

#[test]
fn shutdown_then_exit_exits_zero() {
    // The protocol loop on an in-memory connection.
    let client = Client::utf32();
    let exit = client.shutdown();
    assert_eq!(exit, Exit::Clean);
    assert_eq!(exit.code(), 0);

    // The executable over standard input and output.
    let initialize = json!({
        "jsonrpc": "2.0", "id": 1, "method": "initialize",
        "params": { "processId": null, "rootUri": null, "capabilities": {} }
    });
    let initialized = json!({ "jsonrpc": "2.0", "method": "initialized", "params": {} });
    let shutdown = json!({ "jsonrpc": "2.0", "id": 2, "method": "shutdown" });
    let exit = json!({ "jsonrpc": "2.0", "method": "exit" });
    let mut input = Vec::new();
    for message in [initialize, initialized, shutdown, exit] {
        let body = message.to_string();
        write!(input, "Content-Length: {}\r\n\r\n{body}", body.len()).unwrap();
    }
    let mut child = Command::new(env!("CARGO_BIN_EXE_planter-language-server"))
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .spawn()
        .unwrap();
    child.stdin.take().unwrap().write_all(&input).unwrap();
    let mut output = String::new();
    child
        .stdout
        .take()
        .unwrap()
        .read_to_string(&mut output)
        .unwrap();
    let status = child.wait().unwrap();
    assert_eq!(status.code(), Some(0), "output: {output}");
    assert!(output.contains("\"serverInfo\""), "output: {output}");
}

#[test]
fn exit_without_shutdown_exits_one() {
    let exit = Client::utf32().exit();
    assert_eq!(exit, Exit::WithoutShutdown);
    assert_eq!(exit.code(), 1);
}

#[test]
fn requests_after_shutdown_are_refused() {
    let mut client = Client::utf32();
    assert_eq!(client.request("shutdown", Value::Null), Value::Null);
    let refused = client.request_result(
        "textDocument/hover",
        json!({ "textDocument": { "uri": "untitled:a" }, "position": { "line": 0, "character": 0 } }),
    );
    assert!(refused.is_err());
    assert_eq!(client.exit(), Exit::Clean);
}

#[test]
fn version_flag_prints_workspace_version() {
    let output = Command::new(env!("CARGO_BIN_EXE_planter-language-server"))
        .arg("--version")
        .output()
        .unwrap();
    assert!(output.status.success());
    let workspace_manifest =
        std::fs::read_to_string(concat!(env!("CARGO_MANIFEST_DIR"), "/../../Cargo.toml")).unwrap();
    let version = workspace_manifest
        .lines()
        .skip_while(|line| line.trim() != "[workspace.package]")
        .find_map(|line| line.strip_prefix("version = "))
        .map(|value| value.trim_matches('"').to_owned())
        .expect("the workspace declares a version");
    assert_eq!(
        String::from_utf8(output.stdout).unwrap(),
        format!("planter-language-server {version}\n")
    );
}

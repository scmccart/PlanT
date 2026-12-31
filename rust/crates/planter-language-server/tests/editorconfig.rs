//! Lint configuration from `.editorconfig`, resolved per document path by the shell.

mod common;

use common::{Client, TempDir, codes, file_uri, fixture, utf32_capabilities};
use serde_json::{Value, json};

fn severities(diagnostics: &[Value], code: &str) -> Vec<u64> {
    diagnostics
        .iter()
        .filter(|d| d["code"] == code)
        .map(|d| d["severity"].as_u64().unwrap())
        .collect()
}

#[test]
fn folder_section_disables_plant005() {
    let root = TempDir::new("folder");
    root.write(
        ".editorconfig",
        "root = true\n\n[host/*.plant]\nplant_diagnostic.PLANT005.severity = none\n",
    );
    let text = fixture("lints/plant005-stray-fact.plant");
    let world = root.write("host/world.plant", &text);
    let other = root.write("other.plant", &text);

    let mut client = Client::utf32();
    assert_eq!(
        codes(&client.open(&file_uri(&world), &text)),
        Vec::<String>::new()
    );
    assert_eq!(codes(&client.open(&file_uri(&other), &text)), ["PLANT005"]);
    // An untitled buffer has no path: the defaults.
    assert_eq!(codes(&client.open("untitled:x.plant", &text)), ["PLANT005"]);
    client.shutdown();
}

#[test]
fn raising_plant001_to_error() {
    let root = TempDir::new("raise");
    // Keys are case-insensitive; the nearest file wins and `root = true` stops the search.
    root.write(
        ".editorconfig",
        "root = true\n[*.plant]\nplant_diagnostic.plant001.severity = warning\n",
    );
    root.write(
        "domain/.editorconfig",
        "[*.plant]\nPLANT_DIAGNOSTIC.PLANT001.SEVERITY = error\n",
    );
    let text = fixture("lints/plant001-misspelled-precondition.plant");
    let path = root.write("domain/woodcutter.plant", &text);

    let mut client = Client::utf32();
    let diagnostics = client.open(&file_uri(&path), &text);
    assert_eq!(severities(&diagnostics, "PLANT001"), [1]);
    assert_eq!(severities(&diagnostics, "PLANT002"), [2]);
    client.shutdown();
}

#[test]
fn root_stops_the_search() {
    let root = TempDir::new("root");
    root.write(
        ".editorconfig",
        "root = true\n[*.plant]\nplant_diagnostic.PLANT005.severity = none\n",
    );
    root.write(
        "inner/.editorconfig",
        "root = true\n[*.plant]\nindent_style = space\n",
    );
    let text = fixture("lints/plant005-stray-fact.plant");
    let path = root.write("inner/world.plant", &text);
    let mut client = Client::utf32();
    assert_eq!(codes(&client.open(&file_uri(&path), &text)), ["PLANT005"]);
    client.shutdown();
}

#[test]
fn excluded_predicate_skips_plant002() {
    let root = TempDir::new("exclude");
    root.write(
        ".editorconfig",
        "root = true\n[*.plant]\nplant_diagnostic.PLANT002.excluded_predicates = felled/1, not an entry\n",
    );
    let text = fixture("lints/plant002-unread-effect.plant")
        .replace("felled(?tree)\n", "felled(?tree), sawdust\n");
    let path = root.write("woodcutter.plant", &text);

    let mut client = Client::utf32();
    let diagnostics = client.open(&file_uri(&path), &text);
    let unread: Vec<_> = diagnostics
        .iter()
        .filter(|d| d["code"] == "PLANT002")
        .map(|d| d["message"].as_str().unwrap().to_owned())
        .collect();
    assert_eq!(unread.len(), 1, "{unread:?}");
    assert!(unread[0].contains("sawdust/0"), "{unread:?}");
    // The malformed entry is logged.
    let logged = client.wait_for("window/logMessage", |params| {
        params["message"]
            .as_str()
            .is_some_and(|m| m.contains("not an entry"))
    });
    assert_eq!(logged["type"], 2);
    client.shutdown();
}

fn change_republishes(watcher: bool) {
    let root = TempDir::new(if watcher { "watcher" } else { "no-watcher" });
    let config = root.write(".editorconfig", "root = true\n");
    let text = fixture("lints/plant005-stray-fact.plant");
    let path = root.write("world.plant", &text);
    let uri = file_uri(&path);

    let mut capabilities = utf32_capabilities();
    if watcher {
        capabilities["workspace"] =
            json!({ "didChangeWatchedFiles": { "dynamicRegistration": true } });
    }
    let mut client = Client::start(capabilities);
    assert_eq!(codes(&client.open(&uri, &text)), ["PLANT005"]);

    std::fs::write(
        &config,
        "root = true\n[*.plant]\nplant_diagnostic.PLANT005.severity = none\n",
    )
    .unwrap();
    if watcher {
        client.notify(
            "workspace/didChangeWatchedFiles",
            json!({ "changes": [ { "uri": file_uri(&config), "type": 2 } ] }),
        );
    } else {
        // Without a watcher, saving a Planter document re-resolves every open one. Clients
        // send `didSave` only for the server's own documents, so the save is the `.plant` one.
        client.notify(
            "textDocument/didSave",
            json!({ "textDocument": { "uri": uri } }),
        );
    }
    assert_eq!(codes(&client.diagnostics(&uri)), Vec::<String>::new());

    let registrations: Vec<_> = client
        .server_requests
        .iter()
        .filter(|request| request.method == "client/registerCapability")
        .collect();
    if watcher {
        assert_eq!(registrations.len(), 1);
        let registration = &registrations[0].params["registrations"][0];
        assert_eq!(registration["method"], "workspace/didChangeWatchedFiles");
        assert_eq!(
            registration["registerOptions"]["watchers"][0]["globPattern"],
            "**/.editorconfig"
        );
    } else {
        assert!(registrations.is_empty());
    }
    client.shutdown();
}

#[test]
fn editorconfig_change_republishes() {
    change_republishes(true);
    change_republishes(false);
}

#[test]
fn rejected_watcher_falls_back_to_saves() {
    let root = TempDir::new("rejected-watcher");
    let config = root.write(".editorconfig", "root = true\n");
    let text = fixture("lints/plant005-stray-fact.plant");
    let uri = file_uri(&root.write("world.plant", &text));

    let mut capabilities = utf32_capabilities();
    capabilities["workspace"] = json!({ "didChangeWatchedFiles": { "dynamicRegistration": true } });
    let mut client = Client::start(capabilities);
    client.reject_server_requests = true;
    assert_eq!(codes(&client.open(&uri, &text)), ["PLANT005"]);
    assert_eq!(
        client.server_requests.len(),
        1,
        "the registration was sent and rejected"
    );

    std::fs::write(
        &config,
        "root = true\n[*.plant]\nplant_diagnostic.PLANT005.severity = none\n",
    )
    .unwrap();
    client.notify(
        "textDocument/didSave",
        json!({ "textDocument": { "uri": uri } }),
    );
    assert_eq!(codes(&client.diagnostics(&uri)), Vec::<String>::new());
    client.shutdown();
}

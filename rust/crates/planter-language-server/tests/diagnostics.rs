//! Load errors as diagnostics: agreement with the loader, recovery, and position encodings.

mod common;

use std::path::Path;

use common::{Client, codes, fixture, utf16_capabilities};
use serde_json::Value;

fn is_error(diagnostic: &Value) -> bool {
    diagnostic["severity"] == 1
}

/// (kind, 0-based line, 0-based UTF-32 column) of a diagnostic's start.
fn start(diagnostic: &Value) -> (String, u64, u64) {
    (
        diagnostic["code"].as_str().unwrap().to_owned(),
        diagnostic["range"]["start"]["line"].as_u64().unwrap(),
        diagnostic["range"]["start"]["character"].as_u64().unwrap(),
    )
}

#[test]
fn first_error_matches_loader_on_every_fixture() {
    let folder = Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../fixtures/language/load");
    let mut cases: Vec<_> = std::fs::read_dir(&folder)
        .unwrap()
        .map(|entry| entry.unwrap().path())
        .filter(|path| path.extension().is_some_and(|e| e == "json"))
        .collect();
    cases.sort();
    assert!(cases.len() > 50, "found {} cases", cases.len());

    let mut client = Client::utf32();
    let mut compared = [0_usize; 3]; // valid, syntax, semantic
    for case in &cases {
        let name = case.file_stem().unwrap().to_string_lossy().into_owned();
        let expectation: Value =
            serde_json::from_str(&std::fs::read_to_string(case).unwrap()).unwrap();
        let bytes = std::fs::read(case.with_extension("plant")).unwrap();
        let text = String::from_utf8(bytes).unwrap();
        let uri = format!("untitled:{name}.plant");
        let errors: Vec<_> = client
            .open(&uri, &text)
            .into_iter()
            .filter(is_error)
            .collect();
        let expect = &expectation["expect"];
        if expect["kind"] == "document" {
            assert_eq!(errors, Vec::<Value>::new(), "{name}: a valid case");
            compared[0] += 1;
            continue;
        }
        // The client holds the byte order mark the loader skips: it is one unit of line 1.
        let bom = u64::from(text.starts_with('\u{FEFF}'));
        let expected: Vec<_> = expect["errors"]
            .as_array()
            .unwrap()
            .iter()
            .map(|error| {
                let line = error["line"].as_u64().unwrap() - 1;
                let column = error["column"].as_u64().unwrap() - 1;
                (
                    error["kind"].as_str().unwrap().to_owned(),
                    line,
                    column + if line == 0 { bom } else { 0 },
                )
            })
            .collect();
        let actual: Vec<_> = errors.iter().map(start).collect();
        if expect["phase"] == "syntax" {
            assert_eq!(expected.len(), 1, "{name}: a syntax case lists one error");
            assert_eq!(actual.first(), expected.first(), "{name}: the first error");
            compared[1] += 1;
        } else {
            assert_eq!(actual, expected, "{name}: the semantic errors");
            compared[2] += 1;
        }
        client.notify(
            "textDocument/didClose",
            serde_json::json!({ "textDocument": { "uri": uri } }),
        );
        client.diagnostics(&uri);
    }
    assert!(compared.iter().all(|&count| count > 0), "{compared:?}");
    assert_eq!(compared.iter().sum::<usize>(), cases.len());
    client.shutdown();
}

#[test]
fn semantic_errors_reported_together() {
    let text = fixture("diagnostics/unnamed-goal-and-unused-parameter.plant");
    let loader = planter_language::load(&text).unwrap_err();
    assert_eq!(loader.phase(), planter_language::LoadPhase::Semantic);
    let expected: Vec<_> = loader
        .errors()
        .iter()
        .map(|error| {
            (
                error.kind().name().to_owned(),
                error.line() as u64 - 1,
                error.column() as u64 - 1,
            )
        })
        .collect();
    let kinds: Vec<_> = expected.iter().map(|(kind, ..)| kind.as_str()).collect();
    assert!(kinds.contains(&"unnamedGoal"), "{kinds:?}");
    assert!(kinds.contains(&"unusedParameter"), "{kinds:?}");

    let mut client = Client::utf32();
    let diagnostics = client.open("untitled:semantic.plant", &text);
    let actual: Vec<_> = diagnostics
        .iter()
        .filter(|d| is_error(d))
        .map(start)
        .collect();
    assert_eq!(actual, expected);
    // The unnamed goal's `?-` (line 7) and the operator's name (line 3).
    assert!(actual.contains(&("unnamedGoal".to_owned(), 6, 0)));
    assert!(actual.contains(&("unusedParameter".to_owned(), 2, 9)));
    client.shutdown();
}

#[test]
fn utf16_columns_for_astral_text() {
    let text = fixture("diagnostics/astral-before-error.plant");
    // `x` is code-point column 10: `tree("🌲" x).`
    let loader = planter_language::load(&text).unwrap_err();
    assert_eq!(
        (loader.errors()[0].line(), loader.errors()[0].column()),
        (1, 10)
    );

    let mut utf16 = Client::start(utf16_capabilities());
    let diagnostics = utf16.open("untitled:astral.plant", &text);
    assert_eq!(
        start(&diagnostics[0]),
        ("unexpectedToken".to_owned(), 0, 10)
    );
    assert_eq!(diagnostics[0]["range"]["end"]["character"], 11);
    utf16.shutdown();

    let mut utf32 = Client::utf32();
    let diagnostics = utf32.open("untitled:astral.plant", &text);
    assert_eq!(start(&diagnostics[0]), ("unexpectedToken".to_owned(), 0, 9));
    utf32.shutdown();
}

#[test]
fn later_syntax_errors_are_reported_after_recovery() {
    let text = "mature(?x).\ntree(oak).\noperator 3.\n";
    let mut client = Client::utf32();
    let diagnostics = client.open("untitled:broken.plant", text);
    let actual: Vec<_> = diagnostics.iter().map(start).collect();
    assert_eq!(
        actual,
        [
            ("nonGroundFact".to_owned(), 0, 7),
            ("unexpectedToken".to_owned(), 2, 9)
        ]
    );
    assert_eq!(
        codes(&diagnostics),
        ["nonGroundFact", "unexpectedToken"],
        "no lint on a broken document"
    );
    client.shutdown();
}

#[test]
fn a_change_republishes() {
    let mut client = Client::utf32();
    let uri = "untitled:change.plant";
    assert_eq!(
        client.open(uri, "tree(oak).\n?- tree(oak).\n"),
        Vec::<Value>::new()
    );
    client.notify(
        "textDocument/didChange",
        serde_json::json!({
            "textDocument": { "uri": uri, "version": 2 },
            "contentChanges": [ { "text": "tree(?x).\n" } ]
        }),
    );
    let diagnostics = client.diagnostics(uri);
    assert_eq!(codes(&diagnostics), ["nonGroundFact"]);
    client.shutdown();
}

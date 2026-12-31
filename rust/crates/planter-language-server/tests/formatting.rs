//! Formatting: the fixture pairs, and `textDocument/formatting` through the protocol.

mod common;

use common::{Client, fixture, fixtures};
use planter_language_server::format::format_text;
use serde_json::{Value, json};

const URI: &str = "untitled:formatting.plant";

const PAIRS: &[&str] = &[
    "leading-comment",
    "comment-between-sections",
    "trailing-comment-after-fact",
    "trailing-comment-in-list",
    "sections-out-of-order",
    "quoted-identifier-unquoted",
    "blank-line-runs",
];

#[test]
fn every_fixture_pair_formats_to_its_expected_text() {
    for name in PAIRS {
        let source = fixture(&format!("formatting/{name}.plant"));
        let expected = fixture(&format!("formatting/{name}.formatted.plant"));
        assert_ne!(source, expected, "{name}: the pair must differ");
        assert_eq!(
            format_text(&source).as_deref(),
            Some(expected.as_str()),
            "{name}"
        );
        assert_eq!(
            format_text(&expected).as_deref(),
            Some(expected.as_str()),
            "{name}: the expected text is not stable"
        );
        assert_eq!(
            planter_language::load(&source),
            planter_language::load(&expected),
            "{name}: the meaning changed"
        );
    }
}

#[test]
fn every_fixture_is_listed() {
    let mut found: Vec<String> = std::fs::read_dir(fixtures().join("formatting"))
        .unwrap()
        .map(|entry| entry.unwrap().file_name().into_string().unwrap())
        .filter_map(|name| name.strip_suffix(".formatted.plant").map(str::to_owned))
        .collect();
    found.sort();
    let mut listed: Vec<&str> = PAIRS.to_vec();
    listed.sort_unstable();
    assert_eq!(found, listed);
}

#[test]
fn the_syntax_error_fixture_is_not_formatted() {
    assert_eq!(format_text(&fixture("formatting/syntax-error.plant")), None);
}

#[test]
fn the_spec_comment_scenario_keeps_all_three_comments_in_order() {
    let text = "// leading\nmature(oak).   // after a fact\noperator Chop(?t)\n  needs mature(?t)\n// between sections\n  adds log(?t).\n";
    let formatted = format_text(text).unwrap();
    assert_eq!(
        formatted,
        "// leading\nmature(oak). // after a fact\noperator Chop(?t)\n    needs mature(?t)\n    // between sections\n    adds log(?t).\n"
    );
}

fn format_request(client: &mut Client) -> Value {
    client.request(
        "textDocument/formatting",
        json!({
            "textDocument": { "uri": URI },
            "options": { "tabSize": 4, "insertSpaces": true }
        }),
    )
}

#[test]
fn formatting_returns_single_full_edit() {
    let mut client = Client::utf32();
    assert_eq!(
        client.initialize_result["capabilities"]["documentFormattingProvider"],
        true
    );
    // CRLF line endings, a non-BMP character and a text without a final line feed: the edit's
    // range must cover all of it.
    let text = "// 🌲 woodcutter\r\nmature( \"oak\" ).\r\n?- mature(oak).";
    client.open(URI, text);
    let edits = format_request(&mut client);
    let edits = edits.as_array().expect("an array of edits");
    assert_eq!(edits.len(), 1, "{edits:?}");
    assert_eq!(
        edits[0]["range"],
        json!({ "start": { "line": 0, "character": 0 }, "end": { "line": 2, "character": 15 } })
    );
    assert_eq!(
        edits[0]["newText"],
        "// 🌲 woodcutter\nmature(oak).\n?- mature(oak).\n"
    );
    client.shutdown();
}

#[test]
fn formatting_edit_range_counts_utf16_units_and_a_byte_order_mark() {
    let mut client = Client::start(common::utf16_capabilities());
    let text = "\u{FEFF}at( \"🌲\").";
    client.open(URI, text);
    let edits = format_request(&mut client);
    // The mark is one UTF-16 unit, the tree two, and the edit starts before the mark.
    assert_eq!(
        edits[0]["range"],
        json!({ "start": { "line": 0, "character": 0 }, "end": { "line": 0, "character": 11 } })
    );
    assert_eq!(edits[0]["newText"], "\u{FEFF}at(\"🌲\").\n");
    client.shutdown();
}

#[test]
fn formatting_an_already_formatted_document_returns_no_edits() {
    let mut client = Client::utf32();
    client.open(URI, &fixture("formatting/blank-line-runs.formatted.plant"));
    assert_eq!(format_request(&mut client), json!([]));
    client.shutdown();
}

#[test]
fn formatting_a_document_with_only_semantic_errors_is_served() {
    let mut client = Client::utf32();
    client.open(URI, "warm ?- a.\nwarm ?-  b.\n");
    let edits = format_request(&mut client);
    assert_eq!(edits[0]["newText"], "warm ?- a.\nwarm ?- b.\n");
    client.shutdown();
}

#[test]
fn formatting_refused_on_syntax_error() {
    let mut client = Client::utf32();
    client.open(URI, &fixture("formatting/syntax-error.plant"));
    assert_eq!(format_request(&mut client), Value::Null);
    client.shutdown();
}

#[test]
fn formatting_an_unknown_document_returns_null() {
    let mut client = Client::utf32();
    assert_eq!(format_request(&mut client), Value::Null);
    client.shutdown();
}

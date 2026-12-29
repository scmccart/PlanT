//! The outline, go-to-definition, and find-references, through the protocol.

mod common;

use common::{Client, find, fixture, range_of, with};
use serde_json::{Value, json};

const URI: &str = "untitled:woodcutter.plant";

fn names(symbols: &Value) -> Vec<String> {
    symbols
        .as_array()
        .unwrap()
        .iter()
        .map(|symbol| symbol["name"].as_str().unwrap().to_owned())
        .collect()
}

fn position_params(position: Value) -> Value {
    with(
        json!({ "textDocument": { "uri": URI } }),
        "position",
        position,
    )
}

fn ranges(locations: &Value) -> Vec<Value> {
    locations
        .as_array()
        .unwrap()
        .iter()
        .map(|location| {
            assert_eq!(location["uri"], URI);
            location["range"].clone()
        })
        .collect()
}

#[test]
fn outline_of_a_small_domain() {
    let text = fixture("symbols/small-domain.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    let symbols = client.request(
        "textDocument/documentSymbol",
        json!({ "textDocument": { "uri": URI } }),
    );
    assert_eq!(
        names(&symbols),
        ["axeAvailable", "mature(oak)", "GetAxe", "ChopLog", "warm"]
    );
    let kinds: Vec<_> = symbols
        .as_array()
        .unwrap()
        .iter()
        .map(|s| s["kind"].as_u64().unwrap())
        .collect();
    // Constant, Constant, Function, Function, Event.
    assert_eq!(kinds, [14, 14, 12, 12, 24]);
    assert_eq!(names(&symbols[2]["children"]), ["needs", "adds", "drops"]);
    assert_eq!(names(&symbols[3]["children"]), ["cost", "needs", "adds"]);
    assert_eq!(symbols[3]["detail"], "ChopLog(?tree)");
    assert_eq!(symbols[3]["children"][1]["detail"], "mature(?tree), hasAxe");
    // Each symbol spans its clause and selects its name.
    assert_eq!(
        symbols[3]["selectionRange"],
        range_of(&text, "ChopLog", 0, 7)
    );
    assert_eq!(
        symbols[3]["range"]["start"],
        find(&text, "operator ChopLog", 0, 0)
    );
    assert_eq!(
        symbols[3]["range"]["end"],
        find(&text, "(?tree).\n\nwarm", 0, 8)
    );
    assert!(symbols[0].get("children").is_none());
    client.shutdown();
}

#[test]
fn the_outline_lists_a_limit_between_the_facts_and_the_operators() {
    let text = "tree(oak).\nlimit 1 at(?place).\nlimit 02\n per ?a in(?a,\n ?b), held(?a).\n\
                operator Go\n adds at(here).\n";
    let mut client = Client::utf32();
    client.open(URI, text);
    let symbols = client.request(
        "textDocument/documentSymbol",
        json!({ "textDocument": { "uri": URI } }),
    );
    assert_eq!(
        names(&symbols)[..2],
        ["tree(oak)", "limit 1 at(?place)"],
        "{symbols}"
    );
    assert!(names(&symbols)[2].starts_with("limit 02 per ?a in("));
    assert_eq!(names(&symbols)[3], "Go");
    // Number.
    assert_eq!(symbols[1]["kind"], 16);
    assert_eq!(symbols[1]["selectionRange"], range_of(text, "limit", 0, 5));
    assert_eq!(
        symbols[1]["range"],
        range_of(text, "limit 1 at(?place).", 0, 19)
    );
    client.shutdown();
}

#[test]
fn a_limits_variables_and_predicates_navigate() {
    let text = "in(cup, hall).\nlimit 1 per ?item in(?item, ?room), held(?item).\n\
                operator Take(?item) needs in(?item, hall) adds held(?item).\n";
    let mut client = Client::utf32();
    client.open(URI, text);
    // `?item` in the limit's last pattern: the limit's three, and none of the operator's.
    let at = find(text, "held(?item)", 0, 6);
    let references = client.request(
        "textDocument/references",
        json!({
            "textDocument": { "uri": URI },
            "position": at,
            "context": { "includeDeclaration": true }
        }),
    );
    let expected: Vec<_> = (0..3).map(|nth| range_of(text, "?item", nth, 5)).collect();
    assert_eq!(ranges(&references), expected);
    // Its definition is in the key.
    let definition = client.request("textDocument/definition", position_params(at));
    assert_eq!(ranges(&definition), [range_of(text, "?item", 0, 5)]);
    // A limit's pattern leads to what supplies the predicate.
    let definition = client.request(
        "textDocument/definition",
        position_params(find(text, "held(?item)", 0, 1)),
    );
    assert_eq!(ranges(&definition), [range_of(text, "held", 1, 4)]);
    // The word `limit` leads nowhere.
    let definition = client.request(
        "textDocument/definition",
        position_params(find(text, "limit", 0, 1)),
    );
    assert_eq!(ranges(&definition), Vec::<Value>::new());
    client.shutdown();
}

#[test]
fn variables_in_comparisons_and_sums_navigate() {
    let text = "operator Shoot needs ammo(?a), ?a >= 1 adds ammo(?a - 1).\n\
                low ?- ?a < 2, ammo(?a).\n";
    let mut client = Client::utf32();
    client.open(URI, text);
    for needle in ["?a >= 1", "?a - 1"] {
        let at = find(text, needle, 0, 0);
        let definition = client.request("textDocument/definition", position_params(at.clone()));
        assert_eq!(ranges(&definition), [range_of(text, "?a", 0, 2)]);
        let references = client.request(
            "textDocument/references",
            json!({
                "textDocument": { "uri": URI },
                "position": at,
                "context": { "includeDeclaration": true }
            }),
        );
        let expected: Vec<_> = (0..3).map(|nth| range_of(text, "?a", nth, 2)).collect();
        assert_eq!(ranges(&references), expected);
    }
    // In the goal the comparison comes first.
    let definition = client.request(
        "textDocument/definition",
        position_params(find(text, "ammo(?a).", 0, 6)),
    );
    assert_eq!(ranges(&definition), [range_of(text, "?a", 3, 2)]);

    // The outline shows them where they are written.
    let symbols = client.request(
        "textDocument/documentSymbol",
        json!({ "textDocument": { "uri": URI } }),
    );
    assert_eq!(symbols[0]["children"][0]["detail"], "ammo(?a), ?a >= 1");
    assert_eq!(symbols[1]["detail"], "?a < 2, ammo(?a)");
    client.shutdown();
}

#[test]
fn an_anonymous_goal_is_shown_as_anonymous() {
    let text = fixture("symbols/anonymous-goal.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    let symbols = client.request(
        "textDocument/documentSymbol",
        json!({ "textDocument": { "uri": URI } }),
    );
    assert_eq!(names(&symbols), ["hasAxe", "(anonymous goal)"]);
    assert_eq!(symbols[1]["selectionRange"], range_of(&text, "?-", 0, 2));
    client.shutdown();
}

#[test]
fn definition_from_a_precondition_lands_on_its_supplier() {
    let text = fixture("navigation/woodcutter.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    // `hasAxe` in ChopLog's `needs`, the second `hasAxe` in the text.
    let definition = client.request(
        "textDocument/definition",
        position_params(find(&text, "hasAxe", 1, 2)),
    );
    assert_eq!(ranges(&definition), [range_of(&text, "hasAxe", 0, 6)]);
    assert_eq!(
        find(&text, "adds hasAxe", 0, 5),
        range_of(&text, "hasAxe", 0, 6)["start"],
        "the supplier is GetAxe's `adds hasAxe`"
    );
    client.shutdown();
}

#[test]
fn references_separate_predicates_by_arity() {
    let text = fixture("navigation/woodcutter.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    let references = client.request(
        "textDocument/references",
        json!({
            "textDocument": { "uri": URI },
            "position": find(&text, "mature(oak)", 0, 0),
            "context": { "includeDeclaration": true }
        }),
    );
    let found = ranges(&references);
    // Both facts, ChopLog's `needs` and `drops`, and Plant's `adds mature(?tree)`.
    let expected: Vec<_> = (0..5)
        .map(|nth| range_of(&text, "mature(", nth, 6))
        .collect();
    assert_eq!(found, expected);
    // Never the bare `mature` (mature/0) in Plant's `adds`.
    assert!(!found.contains(&range_of(&text, "mature\n", 0, 6)));

    let bare = client.request(
        "textDocument/references",
        json!({
            "textDocument": { "uri": URI },
            "position": find(&text, "mature\n", 0, 1),
            "context": { "includeDeclaration": true }
        }),
    );
    assert_eq!(ranges(&bare), [range_of(&text, "mature\n", 0, 6)]);
    client.shutdown();
}

#[test]
fn variable_references_stay_inside_their_clause() {
    let text = fixture("navigation/woodcutter.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    // `?tree` in ChopLog's `adds log(?tree)`.
    let at = find(&text, "log(?tree)", 0, 5);
    let references = client.request(
        "textDocument/references",
        json!({
            "textDocument": { "uri": URI },
            "position": at,
            "context": { "includeDeclaration": true }
        }),
    );
    // ChopLog's four: the parameter, `needs`, `adds`, and `drops`. Plant's `?tree` is not one.
    let expected: Vec<_> = (0..4).map(|nth| range_of(&text, "?tree", nth, 5)).collect();
    assert_eq!(ranges(&references), expected);
    let lines: Vec<_> = expected
        .iter()
        .map(|r| r["start"]["line"].as_u64().unwrap())
        .collect();
    assert_eq!(lines, [9, 10, 11, 12], "all in ChopLog");

    // Its definition is the parameter.
    let definition = client.request("textDocument/definition", position_params(at));
    assert_eq!(ranges(&definition), [range_of(&text, "?tree", 0, 5)]);
    client.shutdown();
}

#[test]
fn nothing_under_the_cursor_has_no_locations() {
    let text = fixture("navigation/woodcutter.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    // The `operator` keyword.
    let definition = client.request(
        "textDocument/definition",
        position_params(find(&text, "operator", 0, 2)),
    );
    assert_eq!(definition, json!([]));
    client.shutdown();
}

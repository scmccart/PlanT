//! Hover and completion, through the protocol.

mod common;

use common::{Client, codes, find, fixture, range_of, with};
use serde_json::{Value, json};

const URI: &str = "untitled:woodcutter.plant";

fn hover(client: &mut Client, position: Value) -> Value {
    client.request(
        "textDocument/hover",
        with(
            json!({ "textDocument": { "uri": URI } }),
            "position",
            position,
        ),
    )
}

fn markdown(hover: &Value) -> String {
    assert_eq!(hover["contents"]["kind"], "markdown");
    hover["contents"]["value"].as_str().unwrap().to_owned()
}

fn labels(client: &mut Client, position: Value) -> Vec<String> {
    let items = client.request(
        "textDocument/completion",
        with(
            json!({ "textDocument": { "uri": URI } }),
            "position",
            position,
        ),
    );
    items
        .as_array()
        .unwrap()
        .iter()
        .map(|item| item["label"].as_str().unwrap().to_owned())
        .collect()
}

#[test]
fn hover_on_an_operator_shows_signature_cost_and_sections() {
    let text = fixture("hover/woodcutter.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    let result = hover(&mut client, find(&text, "ChopLog", 0, 3));
    let content = markdown(&result);
    assert!(content.contains("`ChopLog(?tree)`"), "{content}");
    assert!(content.contains("cost 4"), "{content}");
    assert!(
        content.contains("needs `mature(?tree)`, `hasAxe`"),
        "{content}"
    );
    assert!(content.contains("adds `log(?tree)`"), "{content}");
    assert!(content.contains("drops `mature(?tree)`"), "{content}");
    assert_eq!(result["range"], range_of(&text, "ChopLog", 0, 7));

    // An operator without a cost section costs the default.
    let content = markdown(&hover(&mut client, find(&text, "GetAxe", 0, 0)));
    assert!(content.contains("cost 1"), "{content}");
    client.shutdown();
}

#[test]
fn hover_on_a_predicate_counts_suppliers_readers_and_droppers() {
    let text = fixture("hover/woodcutter.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    let content = markdown(&hover(&mut client, find(&text, "mature(oak)", 0, 1)));
    assert!(content.contains("`mature/1`"), "{content}");
    // Two facts and Plant's `adds`; ChopLog's `needs`; ChopLog's `drops`.
    assert!(content.contains("suppliers: 3"), "{content}");
    assert!(content.contains("readers: 1"), "{content}");
    assert!(content.contains("droppers: 1"), "{content}");

    let content = markdown(&hover(&mut client, find(&text, "log(oak)", 0, 0)));
    assert!(content.contains("`log/1`"), "{content}");
    assert!(content.contains("suppliers: 1"), "{content}");
    assert!(content.contains("readers: 2"), "{content}");
    assert!(content.contains("droppers: 0"), "{content}");
    client.shutdown();
}

#[test]
fn hover_on_a_variable_names_its_clause_and_first_occurrence() {
    let text = fixture("hover/woodcutter.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    let content = markdown(&hover(&mut client, find(&text, "log(?tree)", 0, 6)));
    assert!(content.contains("`?tree`"), "{content}");
    assert!(content.contains("operator `ChopLog`"), "{content}");
    assert!(content.contains("line 10, column 18"), "{content}");
    // Nothing to explain on a keyword.
    assert_eq!(
        hover(&mut client, find(&text, "operator", 0, 1)),
        Value::Null
    );
    client.shutdown();
}

#[test]
fn hover_works_in_a_document_with_a_semantic_error() {
    let text = fixture("hover/semantic-error.plant");
    let mut client = Client::utf32();
    let diagnostics = client.open(URI, &text);
    assert!(codes(&diagnostics).contains(&"unusedParameter".to_owned()));
    let content = markdown(&hover(&mut client, find(&text, "ChopLog", 0, 0)));
    assert!(content.contains("`ChopLog(?tree)`"), "{content}");
    assert!(content.contains("cost 4"), "{content}");
    let content = markdown(&hover(&mut client, find(&text, "Rest", 0, 0)));
    assert!(content.contains("`Rest(?x)`"), "{content}");
    client.shutdown();
}

const SHOOT: &str = "operator Shoot(?e) needs ?a>=1, hp(?e, ?h), ammo(?a), ?h > ?a \
                     adds hp(?e, ?h - 3), ammo(?a -1).\n?- ammo(?a), ?a < 2.\n";

#[test]
fn hover_shows_comparisons_and_sums_as_they_are_written() {
    let mut client = Client::utf32();
    client.open(URI, SHOOT);
    let content = markdown(&hover(&mut client, find(SHOOT, "Shoot", 0, 0)));
    assert!(
        content.contains("needs `?a>=1`, `hp(?e, ?h)`, `ammo(?a)`, `?h > ?a`"),
        "{content}"
    );
    assert!(
        content.contains("adds `hp(?e, ?h - 3)`, `ammo(?a -1)`"),
        "{content}"
    );
    // A variable in a comparison and in a sum; the comparison comes first in the clause.
    for needle in ["?a>=1", "?a -1"] {
        let content = markdown(&hover(&mut client, find(SHOOT, needle, 0, 1)));
        assert!(content.contains("operator `Shoot`"), "{content}");
        assert!(content.contains("line 1, column 26"), "{content}");
    }
    client.shutdown();
}

#[test]
fn completion_around_comparisons_and_sums() {
    let mut client = Client::utf32();
    client.open(URI, SHOOT);
    let mut after = |needle: &str| labels(&mut client, find(SHOOT, needle, 0, needle.len()));
    // After a `?` in a comparison and in a sum: the clause's variables.
    assert_eq!(after("ammo(?a), ?"), ["e", "a", "h"]);
    assert_eq!(after("adds hp(?e, ?"), ["e", "a", "h"]);
    // After a whole comparison: the sections that are left. After its sign, only an operand.
    assert_eq!(after("?h > ?a "), ["cost", "drops"]);
    assert_eq!(after("?h > "), Vec::<String>::new());
    assert_eq!(after("?h "), Vec::<String>::new());
    // After its comma: the predicates.
    assert_eq!(after("?a>=1, "), ["hp", "ammo"]);
    client.shutdown();
}

#[test]
fn hover_on_a_limit_says_what_it_means() {
    let text = "limit 1 per ?item in(?item, ?room), holding(?item).\n\
                limit 2 holding(?item).\n\
                limit 1 per ?a, ?b x(?a, ?b), y(?a, ?b), z(?a, ?b).\n\
                limit 0 a.\n";
    let mut client = Client::utf32();
    client.open(URI, text);
    let result = hover(&mut client, find(text, "limit", 0, 2));
    assert_eq!(
        markdown(&result),
        "**limit**: for each `?item` at most 1 fact matches `in(?item, ?room)` or `holding(?item)`\n"
    );
    assert_eq!(result["range"], range_of(text, "limit", 0, 5));
    assert_eq!(
        markdown(&hover(&mut client, find(text, "limit", 1, 0))),
        "**limit**: at most 2 facts match `holding(?item)`\n"
    );
    assert_eq!(
        markdown(&hover(&mut client, find(text, "limit", 2, 0))),
        "**limit**: for each combination of `?a` and `?b` at most 1 fact matches \
         `x(?a, ?b)`, `y(?a, ?b)` or `z(?a, ?b)`\n"
    );
    // A limit with a syntax error is not explained.
    assert_eq!(hover(&mut client, find(text, "limit", 3, 0)), Value::Null);
    // A variable belongs to its limit.
    let content = markdown(&hover(&mut client, find(text, "?room", 0, 1)));
    assert!(
        content.contains("a variable of the limit on line 1, first at"),
        "{content}"
    );
    client.shutdown();
}

#[test]
fn completion_in_a_limit_offers_per_and_predicates() {
    let text = "hasAxe.\nlimit 1 per ?a, ?b mature(?a, ?b), log(?a, ?b).\n";
    let mut client = Client::utf32();
    client.open(URI, text);
    let mut after = |needle: &str| labels(&mut client, find(text, needle, 0, needle.len()));
    // After the count.
    assert_eq!(after("limit 1 "), ["per", "hasAxe", "mature", "log"]);
    // After `limit`, a number follows; after `per` and its comma, a variable.
    assert_eq!(after("limit "), Vec::<String>::new());
    assert_eq!(after("per "), Vec::<String>::new());
    assert_eq!(after("per ?a, "), Vec::<String>::new());
    // After the key, and after a comma between patterns.
    assert_eq!(after("per ?a, ?b "), ["hasAxe", "mature", "log"]);
    assert_eq!(after("mature(?a, ?b), "), ["hasAxe", "mature", "log"]);
    // After a `?` in the key and in a pattern.
    assert_eq!(after("mature(?"), ["a", "b"]);
    client.shutdown();
}

#[test]
fn completion_in_an_unfinished_limit_offers_per_and_predicates() {
    let text = "hasAxe.\nmature(oak).\nlimit 1 ";
    let mut client = Client::utf32();
    client.open(URI, text);
    let items = labels(&mut client, find(text, "limit 1 ", 0, 8));
    assert_eq!(items, ["per", "hasAxe", "mature"]);
    client.shutdown();
}

#[test]
fn completion_after_needs_offers_predicates() {
    let text = fixture("completion/woodcutter.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    // After `needs ` in ChopLog.
    let items = labels(&mut client, find(&text, "needs mature", 0, 6));
    assert!(items.contains(&"hasAxe".to_owned()), "{items:?}");
    assert!(items.contains(&"mature".to_owned()), "{items:?}");
    assert!(!items.contains(&"operator".to_owned()), "{items:?}");

    // Predicates carry their arity.
    let all = client.request(
        "textDocument/completion",
        json!({ "textDocument": { "uri": URI }, "position": find(&text, "needs mature", 0, 6) }),
    );
    let mature = all
        .as_array()
        .unwrap()
        .iter()
        .find(|item| item["label"] == "mature")
        .unwrap();
    assert_eq!(mature["detail"], "mature/1");
    assert_eq!(mature["labelDetails"]["detail"], "/1");
    client.shutdown();
}

#[test]
fn completion_after_a_question_mark_offers_the_clause_variables() {
    let text = fixture("completion/woodcutter.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    // Just after the `?` of `mature(?tree)` in ChopLog.
    let items = labels(&mut client, find(&text, "mature(?tree)", 0, 8));
    assert_eq!(items, ["tree", "axe"]);
    client.shutdown();
}

#[test]
fn completion_after_an_operator_head_offers_the_unwritten_sections() {
    let text = fixture("completion/woodcutter.plant");
    let mut client = Client::utf32();
    client.open(URI, &text);
    // After ChopLog's parameter list: it has `cost`, `needs`, and `adds`.
    let items = labels(&mut client, find(&text, "(?tree, ?axe)", 0, 13));
    assert_eq!(items, ["drops"]);
    // At the start of the line after `operator Rest`: it has only `adds`.
    let items = labels(&mut client, find(&text, "    adds rested", 0, 0));
    assert_eq!(items, ["cost", "needs", "drops"]);
    // At a clause start: `operator`, `?-`, `limit`, and the predicates.
    let items = labels(&mut client, find(&text, "axeAvailable.", 0, 0));
    assert_eq!(items[..3], ["operator", "?-", "limit"]);
    assert!(items.contains(&"hasAxe".to_owned()), "{items:?}");
    client.shutdown();
}

#[test]
fn completion_works_after_a_syntax_error() {
    let text = fixture("completion/after-syntax-error.plant");
    let mut client = Client::utf32();
    let diagnostics = client.open(URI, &text);
    assert!(codes(&diagnostics).contains(&"unexpectedToken".to_owned()));
    // After `needs ` in the unfinished operator at the end.
    let items = labels(&mut client, find(&text, "needs ", 0, 6));
    assert!(items.contains(&"hasAxe".to_owned()), "{items:?}");
    assert!(items.contains(&"mature".to_owned()), "{items:?}");
    assert!(!items.contains(&"operator".to_owned()), "{items:?}");
    // After the lone `?` that ends the text.
    let items = labels(&mut client, find(&text, "(?", 1, 2));
    assert_eq!(items, ["tree"]);
    client.shutdown();
}

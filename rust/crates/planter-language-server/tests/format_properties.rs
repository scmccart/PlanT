//! The formatter's guarantees (`docs/designs/language-server.md`, "Formatting", "Guarantees"),
//! over the shared conformance cases and over generated texts:
//!
//! - **Meaning is preserved.** The formatted text loads to the same document (with the same static
//!   costs), or fails with the same semantic error kinds, as the original.
//! - **Formatting is idempotent.** Formatting the formatted text changes nothing.
//! - **Writer output is a fixed point.** A text the canonical writer produced comes back
//!   unchanged.
//! - Every comment survives (a property the design states for comments, checked here as a
//!   multiset, since a moved section takes its comments with it).

use std::path::{Path, PathBuf};

use planter_language::syntax::{Token, TriviaKind, parse};
use planter_language::{Document, LoadErrors, LoadPhase, load, write};
use planter_language_server::format::format_text;
use planter_planner::ActionCost;
use proptest::prelude::*;
use serde_json::Value;

fn language_fixtures() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../fixtures/language")
}

fn read(path: &Path) -> String {
    std::fs::read_to_string(path).unwrap_or_else(|error| panic!("{}: {error}", path.display()))
}

fn json(path: &Path) -> Value {
    serde_json::from_str(&read(path)).unwrap_or_else(|error| panic!("{}: {error}", path.display()))
}

/// Every file in `fixtures/language/<folder>` with the extension `extension`, sorted.
fn files(folder: &str, suffix: &str) -> Vec<PathBuf> {
    let mut paths: Vec<PathBuf> = std::fs::read_dir(language_fixtures().join(folder))
        .unwrap()
        .map(|entry| entry.unwrap().path())
        .filter(|path| {
            path.file_name()
                .and_then(|name| name.to_str())
                .is_some_and(|name| name.ends_with(suffix))
        })
        .collect();
    paths.sort();
    assert!(!paths.is_empty(), "no {suffix} files in {folder}");
    paths
}

/// What loading a text means: its document and static costs, or its error phase and kinds.
/// Positions are left out, because formatting moves text.
#[derive(Debug, PartialEq)]
enum Meaning {
    Document(Document, Vec<Option<u64>>),
    Errors(LoadPhase, Vec<&'static str>),
}

fn meaning(text: &str) -> Meaning {
    match load(text) {
        Ok(document) => {
            let costs = costs(&document);
            Meaning::Document(document, costs)
        }
        Err(errors) => errors_meaning(&errors),
    }
}

fn errors_meaning(errors: &LoadErrors) -> Meaning {
    Meaning::Errors(
        errors.phase(),
        errors.iter().map(|error| error.kind().name()).collect(),
    )
}

fn costs(document: &Document) -> Vec<Option<u64>> {
    document
        .schemas()
        .schemas()
        .iter()
        .map(|schema| match schema.cost() {
            ActionCost::Static(cost) => Some(cost.value().to_bits()),
            ActionCost::Computed(_) => None,
        })
        .collect()
}

fn comments(text: &str) -> Vec<String> {
    let tree = parse(text);
    let mut comments: Vec<String> = tree
        .tokens()
        .iter()
        .flat_map(Token::leading_trivia)
        .filter(|trivia| trivia.kind() == TriviaKind::Comment)
        .map(|trivia| trivia.text().trim_end().to_owned())
        .collect();
    comments.sort();
    comments
}

/// Checks every guarantee on a text without a syntax error; returns the failure, if any.
fn check(text: &str) -> Result<(), String> {
    let Some(formatted) = format_text(text) else {
        return Err("a text without a syntax error was refused".to_owned());
    };
    let (before, after) = (meaning(text), meaning(&formatted));
    if before != after {
        return Err(format!(
            "the meaning changed:\n{formatted}\nbefore: {before:?}\nafter: {after:?}"
        ));
    }
    let again = format_text(&formatted);
    if again.as_deref() != Some(formatted.as_str()) {
        return Err(format!("not idempotent:\n{formatted:?}\nthen\n{again:?}"));
    }
    if comments(text) != comments(&formatted) {
        return Err(format!("a comment was lost or changed:\n{formatted}"));
    }
    if let Ok(document) = load(text) {
        let written = write(&document).map_err(|error| error.to_string())?;
        check_fixed_point(&written)?;
    }
    Ok(())
}

fn check_fixed_point(text: &str) -> Result<(), String> {
    let formatted = format_text(text);
    if formatted.as_deref() == Some(text) {
        Ok(())
    } else {
        Err(format!(
            "writer output is not a fixed point:\n{text:?}\nbecame\n{formatted:?}"
        ))
    }
}

/// Task 7.3: every load case without a syntax error keeps its meaning and is stable.
#[test]
fn conformance_load_cases_keep_their_meaning_and_are_stable() {
    let mut checked = 0;
    let mut failures = Vec::new();
    for source in files("load", ".plant") {
        let name = source.file_name().unwrap().to_str().unwrap();
        if name.ends_with(".canonical.plant") {
            continue;
        }
        let case = json(&source.with_extension("json"));
        let expect = &case["expect"];
        let syntax_error = expect["kind"] == "errors" && expect["phase"] == "syntax";
        let text = read(&source);
        if syntax_error {
            assert_eq!(
                format_text(&text),
                None,
                "{name}: a syntax error was formatted"
            );
            continue;
        }
        checked += 1;
        if let Err(failure) = check(&text) {
            failures.push(format!("{name}: {failure}"));
        }
    }
    assert!(failures.is_empty(), "{}", failures.join("\n\n"));
    assert!(checked > 20, "only {checked} cases checked");
}

/// Task 7.4: the expected text of every write case, and every load case's canonical text,
/// formats to itself.
#[test]
fn writer_output_in_the_conformance_cases_is_a_fixed_point() {
    let mut checked = 0;
    let mut failures = Vec::new();
    for path in files("write", ".json") {
        let case = json(&path);
        if case["expect"]["kind"] != "text" {
            continue;
        }
        checked += 1;
        let text = case["expect"]["text"].as_str().unwrap();
        if let Err(failure) = check_fixed_point(text) {
            failures.push(format!("{}: {failure}", path.display()));
        }
    }
    for path in files("load", ".canonical.plant") {
        checked += 1;
        if let Err(failure) = check_fixed_point(&read(&path)) {
            failures.push(format!("{}: {failure}", path.display()));
        }
    }
    assert!(failures.is_empty(), "{}", failures.join("\n\n"));
    assert!(checked > 5, "only {checked} cases checked");
}

// --- Generated texts --------------------------------------------------------------------------

/// Trivia between two tokens: never empty, so no two tokens run together, and covering the
/// comment and blank-line rules, including CRLF line endings.
const TRIVIA: &[&str] = &[
    " ",
    " ",
    " ",
    "  ",
    "\t",
    "\n",
    "\n",
    "\r\n",
    "\n    ",
    "\n\n",
    "\n\n\n",
    " // trailing\n",
    " // crlf\r\n",
    "\n// own line\n",
    "\n        // indented\n  ",
    "\n\n// after a gap\n\n",
    "//tight\n",
];

const CONSTANTS: &[&str] = &[
    "oak",
    "\"oak\"",
    "\"Old Tom\"",
    "\"a\\\"b\"",
    "\"line\\nfeed\"",
    "\"true\"",
    "\"007\"",
    "7",
    "007",
    "-3",
    "4.50",
    "1e3",
    "-0.0",
    "2.5E-3",
    "true",
    "false",
];

const FUNCTORS: &[&str] = &["at", "mature", "log", "hasAxe"];
const COSTS: &[&str] = &["0", "1", "1.0", "4.50", "2", "1E2"];

fn argument(variables: Vec<&'static str>) -> BoxedStrategy<&'static str> {
    if variables.is_empty() {
        prop::sample::select(CONSTANTS).boxed()
    } else {
        prop_oneof![
            prop::sample::select(CONSTANTS),
            prop::sample::select(variables)
        ]
        .boxed()
    }
}

type Tokens = Vec<&'static str>;

/// Some of `item`, with a comma between every two.
fn separated(
    item: impl Strategy<Value = Tokens>,
    count: std::ops::Range<usize>,
) -> impl Strategy<Value = Tokens> {
    prop::collection::vec(item, count).prop_map(|items| items.join(&","))
}

/// A term's tokens: a functor and, sometimes, a parenthesized list of `argument`s.
fn term_of(argument: impl Strategy<Value = Tokens>) -> impl Strategy<Value = Tokens> {
    (prop::sample::select(FUNCTORS), separated(argument, 0..3)).prop_map(|(functor, arguments)| {
        let mut tokens = vec![functor];
        if !arguments.is_empty() {
            tokens.push("(");
            tokens.extend(arguments);
            tokens.push(")");
        }
        tokens
    })
}

fn term(variables: Vec<&'static str>) -> impl Strategy<Value = Tokens> {
    term_of(argument(variables).prop_map(|argument| vec![argument]))
}

/// One operand, or several with a sign between every two.
fn expression(variables: &[&'static str]) -> impl Strategy<Value = Tokens> + use<> {
    let mut operands = vec!["7", "007", "-3", "4.50", "1e3", "-0.0"];
    // Twice, so that variables are as common as numbers.
    operands.extend(variables.iter().chain(variables));
    let operand = prop::sample::select(operands);
    let rest = (prop::sample::select(&["+", "-"][..]), operand.clone());
    (operand, prop::collection::vec(rest, 0..3)).prop_map(|(first, rest)| {
        let mut tokens = vec![first];
        tokens.extend(rest.into_iter().flat_map(|(sign, operand)| [sign, operand]));
        tokens
    })
}

fn comparison(variables: &[&'static str]) -> impl Strategy<Value = Tokens> + use<> {
    (
        expression(variables),
        prop::sample::select(&["<", "<=", ">", ">="][..]),
        expression(variables),
    )
        .prop_map(|(left, relation, right)| [left, vec![relation], right].concat())
}

fn terms(variables: Vec<&'static str>) -> impl Strategy<Value = Tokens> {
    separated(term(variables), 1..3)
}

/// The items of `needs` or of a goal.
fn conditions(variables: Vec<&'static str>) -> impl Strategy<Value = Tokens> {
    let comparison = comparison(&variables);
    separated(prop_oneof![2 => term(variables), 1 => comparison], 1..4)
}

/// The items of `adds`.
fn effects(variables: Vec<&'static str>) -> impl Strategy<Value = Tokens> {
    let sum = expression(&variables);
    let plain = argument(variables).prop_map(|argument| vec![argument]);
    separated(term_of(prop_oneof![plain, sum]), 1..3)
}

fn fact() -> impl Strategy<Value = Vec<&'static str>> {
    term(Vec::new())
}

fn operator() -> impl Strategy<Value = Vec<&'static str>> {
    (
        prop::sample::select(&["Chop", "Wait", "GetAxe"][..]),
        prop::sample::subsequence(&["?a", "?b"][..], 0..=2),
    )
        .prop_flat_map(|(name, parameters)| {
            let sections = (
                prop::sample::select(COSTS),
                conditions(parameters.clone()),
                effects(parameters.clone()),
                terms(parameters.clone()),
            )
                .prop_map(|(cost, needs, adds, drops)| {
                    [
                        ("cost", vec![cost]),
                        ("needs", needs),
                        ("adds", adds),
                        ("drops", drops),
                    ]
                    .map(|(word, items)| [vec![word], items].concat())
                });
            (
                Just(name),
                Just(parameters.clone()),
                prop::sample::subsequence(vec![0_usize, 1, 2, 3], 0..=4).prop_shuffle(),
                sections,
            )
        })
        .prop_map(|(name, parameters, chosen, sections)| {
            let mut tokens = vec!["operator", name];
            if !parameters.is_empty() {
                tokens.push("(");
                for (index, parameter) in parameters.into_iter().enumerate() {
                    if index > 0 {
                        tokens.push(",");
                    }
                    tokens.push(parameter);
                }
                tokens.push(")");
            }
            for index in chosen {
                tokens.extend(&sections[index]);
            }
            tokens
        })
}

fn goal() -> impl Strategy<Value = Vec<&'static str>> {
    (
        prop::option::of(prop::sample::select(&["warm", "fed"][..])),
        prop::option::of(conditions(vec!["?a", "?b"])),
    )
        .prop_map(|(name, conditions)| {
            let mut tokens: Vec<&'static str> = name.into_iter().collect();
            tokens.push("?-");
            tokens.extend(conditions.unwrap_or_default());
            tokens
        })
}

/// A limit. A key variable missing from a pattern, or a variable shared by two patterns, is a
/// semantic error, which formatting keeps.
fn limit() -> impl Strategy<Value = Vec<&'static str>> {
    (
        prop::sample::select(&["1", "2", "007"][..]),
        prop::sample::subsequence(&["?a", "?b"][..], 0..=2),
        terms(vec!["?a", "?b"]),
    )
        .prop_map(|(count, key, patterns)| {
            let mut tokens = vec!["limit", count];
            for (index, variable) in key.into_iter().enumerate() {
                tokens.push(if index == 0 { "per" } else { "," });
                tokens.push(variable);
            }
            tokens.extend(patterns);
            tokens
        })
}

fn clause() -> impl Strategy<Value = Vec<&'static str>> {
    prop_oneof![fact(), limit(), operator(), goal()].prop_map(|mut tokens| {
        tokens.push(".");
        tokens
    })
}

/// A syntactically valid text (semantic errors, such as a repeated goal name, can happen), with
/// generated trivia between every two tokens and at both ends.
fn generated_text() -> impl Strategy<Value = String> {
    prop::collection::vec(clause(), 0..6)
        .prop_flat_map(|clauses| {
            let tokens: Vec<&'static str> = clauses.into_iter().flatten().collect();
            let gaps = tokens.len() + 1;
            (
                Just(tokens),
                prop::collection::vec(prop::sample::select(TRIVIA), gaps),
                any::<bool>(),
            )
        })
        .prop_map(|(tokens, trivia, bom)| {
            let mut text = String::new();
            if bom {
                text.push('\u{FEFF}');
            }
            for (gap, token) in trivia.iter().zip(&tokens) {
                text.push_str(gap);
                text.push_str(token);
            }
            text.push_str(trivia.last().unwrap_or(&""));
            text
        })
}

/// Fragments strung together at random: mostly broken text, which must be refused, sometimes a
/// valid one.
const FRAGMENTS: &[&str] = &[
    "operator", "cost", "needs", "adds", "drops", "true", "false", "?-", "?x", "(", ")", ",", ".",
    "a", "B_1", "\"a b\"", "4.5", "-3", " ", "\n", "\r\n", "// c\n", "\t", "limit", "per", "1",
    "+", "-", "<", ">=", "?- ?x<1",
];

proptest! {
    #[test]
    fn generated_texts_keep_their_meaning_and_are_stable(text in generated_text()) {
        prop_assume!(parse(&text).first_error().is_none());
        if let Err(failure) = check(&text) {
            return Err(TestCaseError::fail(format!("{text:?}\n{failure}")));
        }
    }

    #[test]
    fn written_generated_documents_are_fixed_points(text in generated_text()) {
        if let Ok(document) = load(&text) {
            let written = write(&document).map_err(|error| TestCaseError::fail(error.to_string()))?;
            if let Err(failure) = check_fixed_point(&written) {
                return Err(TestCaseError::fail(failure));
            }
        }
    }

    #[test]
    fn arbitrary_texts_are_refused_or_keep_their_meaning(
        parts in prop::collection::vec(prop::sample::select(FRAGMENTS), 0..32)
    ) {
        let text = parts.concat();
        let syntax_error = parse(&text).first_error().is_some();
        if syntax_error {
            prop_assert_eq!(format_text(&text), None);
        } else if let Err(failure) = check(&text) {
            return Err(TestCaseError::fail(format!("{text:?}\n{failure}")));
        }
    }
}

/// The generator mostly produces texts without a syntax error, or the first property would
/// check little.
#[test]
fn the_generator_mostly_produces_valid_syntax() {
    use proptest::strategy::ValueTree;
    use proptest::test_runner::TestRunner;
    let mut runner = TestRunner::deterministic();
    let strategy = generated_text();
    let valid = (0..200)
        .filter(|_| {
            let text = strategy.new_tree(&mut runner).unwrap().current();
            parse(&text).first_error().is_none()
        })
        .count();
    assert!(valid > 100, "only {valid} of 200 generated texts parse");
}

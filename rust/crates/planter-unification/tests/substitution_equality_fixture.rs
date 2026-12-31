//! The shared substitution-equality fixture (`fixtures/unification/substitution-equality.json`),
//! run through the crate's public API. The fixture pins ADR-0006's contract — substitution
//! equality is walked resolution — as language-neutral data that every port's unit tests
//! consume, mirroring how the scenario corpus is shared (`fixtures/README.md` is the format
//! contract).
//!
//! Each case's two sides are built by folding `unify_terms` over the listed entries in order,
//! starting from `Substitution::EMPTY`; a `bind` is `pub(crate)`, so a `tests/` target can only
//! reach the shape through unification order — which is exactly the divergence the fixture is
//! about. Any unification failure while building a side fails the case by name and never yields a
//! verdict. Rust asserts `==` only: `Substitution` has no `Hash`, so the hash-agreement assertion
//! is .NET-only.

use std::collections::BTreeSet;
use std::path::{Path, PathBuf};

use planter_unification::{Constant, Substitution, Term, Variable, unify_terms};
use serde::Deserialize;

/// The case names `fixtures/README.md` requires every implementation's fixture test to find —
/// mirrors the corpus runner's `REQUIRED_AREAS` meta-check, so a port cannot silently skip the
/// headline case.
const REQUIRED_CASES: &[&str] = &[
    "different-shape-same-resolution",
    "same-bindings-different-order",
    "different-variable-sets",
    "unbound-terminals-differ",
    "bound-versus-empty",
    "long-chain-different-shapes",
    "different-constants",
];

/// The top-level fixture shape (`fixtures/README.md`, "Fixture shape").
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct Fixture {
    cases: Vec<Case>,
}

/// One case: a name, two binding sequences, and the expected `==` verdict.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct Case {
    name: String,
    left: Vec<Entry>,
    right: Vec<Entry>,
    equal: bool,
}

/// One `{variable, term}` binding entry; `variable` is a bare name without the `?` sigil.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct Entry {
    variable: String,
    term: TermDto,
}

/// An explicitly typed term (`fixtures/README.md`, "Term shape"): exactly one of the five keys.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields, rename_all = "lowercase")]
enum TermDto {
    Variable(String),
    String(String),
    Long(i64),
    Double(f64),
    Bool(bool),
}

/// Resolves the fixture the same way the corpus runner resolves `corpus/`:
/// `{CARGO_MANIFEST_DIR}/../../../fixtures`.
fn fixture_path() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../../fixtures/unification/substitution-equality.json")
}

fn load_fixture() -> Fixture {
    let path = fixture_path();
    let text = std::fs::read_to_string(&path)
        .unwrap_or_else(|err| panic!("failed to read fixture '{}': {err}", path.display()));
    serde_json::from_str(&text)
        .unwrap_or_else(|err| panic!("failed to parse fixture '{}': {err}", path.display()))
}

fn term_from(case: &str, side: &str, index: usize, dto: &TermDto) -> Term {
    let constant = match dto {
        TermDto::Variable(name) => {
            return Term::Variable(variable_from(case, side, index, name));
        }
        TermDto::String(value) => Constant::str(value),
        TermDto::Long(value) => Ok(Constant::from(*value)),
        TermDto::Double(value) => Constant::double(*value),
        TermDto::Bool(value) => Ok(Constant::from(*value)),
    };
    Term::Constant(constant.unwrap_or_else(|err| {
        panic!("case '{case}', {side}[{index}]: invalid constant term {dto:?}: {err}")
    }))
}

fn variable_from(case: &str, side: &str, index: usize, name: &str) -> Variable {
    Variable::new(name).unwrap_or_else(|err| {
        panic!("case '{case}', {side}[{index}]: invalid variable name '{name}': {err}")
    })
}

/// Builds one side by unifying its entries in order from the empty substitution. A unification
/// failure is a fixture error naming the case, side, and entry — never a verdict.
fn build_side(case: &str, side: &str, entries: &[Entry]) -> Substitution {
    entries
        .iter()
        .enumerate()
        .fold(Substitution::EMPTY, |theta, (index, entry)| {
            let variable = Term::Variable(variable_from(case, side, index, &entry.variable));
            let term = term_from(case, side, index, &entry.term);
            unify_terms(&variable, &term, &theta).unwrap_or_else(|| {
                panic!(
                    "case '{case}', {side}[{index}]: unifying {variable} with {term} under {theta} failed; \
                     the fixture is malformed"
                )
            })
        })
}

#[test]
fn every_case_matches_its_verdict() {
    let fixture = load_fixture();
    assert!(!fixture.cases.is_empty(), "the fixture has no cases");

    for case in &fixture.cases {
        let left = build_side(&case.name, "left", &case.left);
        let right = build_side(&case.name, "right", &case.right);
        assert_eq!(
            left == right,
            case.equal,
            "case '{}': expected left {} right, but left = {left} and right = {right}",
            case.name,
            if case.equal { "==" } else { "!=" },
        );
    }
}

#[test]
fn every_required_case_is_present() {
    let fixture = load_fixture();
    let names: BTreeSet<&str> = fixture
        .cases
        .iter()
        .map(|case| case.name.as_str())
        .collect();
    let missing: Vec<&str> = REQUIRED_CASES
        .iter()
        .copied()
        .filter(|name| !names.contains(name))
        .collect();
    assert!(
        missing.is_empty(),
        "fixture '{}' is missing required cases {missing:?} (see fixtures/README.md)",
        fixture_path().display()
    );
}

#[test]
fn case_names_are_unique() {
    let fixture = load_fixture();
    let mut seen = BTreeSet::new();
    for case in &fixture.cases {
        assert!(
            seen.insert(case.name.as_str()),
            "duplicate case name '{}'",
            case.name
        );
    }
}

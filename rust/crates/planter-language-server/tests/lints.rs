//! `PLANT001` to `PLANT006` over the pure analysis, one fixture per lint.

mod common;

use common::{find_position, fixture};
use planter_language::Position;
use planter_language_server::analysis::{Analysis, DiagnosticCode, TextRange};
use planter_language_server::config::{LintConfig, Severity};

/// Every lint finding under the default configuration: (ID, start, end).
fn lints(text: &str) -> Vec<(&'static str, Position, Position)> {
    Analysis::new(text)
        .diagnostics(&LintConfig::default())
        .into_iter()
        .filter_map(|diagnostic| match diagnostic.code {
            DiagnosticCode::Lint(lint) => {
                assert_eq!(diagnostic.severity, Severity::Warning);
                Some((lint.id(), diagnostic.range.start, diagnostic.range.end))
            }
            DiagnosticCode::Load(_) => None,
        })
        .collect()
}

/// The finding `id` over the `nth` occurrence of `term` in `text`.
fn at(text: &str, id: &'static str, term: &str, nth: usize) -> (&'static str, Position, Position) {
    let TextRange { start, end } = range(text, term, nth);
    (id, start, end)
}

fn range(text: &str, term: &str, nth: usize) -> TextRange {
    let start = find_position(text, term, nth, 0);
    TextRange {
        start,
        end: Position::new(start.line(), start.column() + term.chars().count()),
    }
}

#[test]
fn clean_woodcutter_has_no_lints() {
    let text = fixture("lints/clean-woodcutter.plant");
    assert!(planter_language::load(&text).is_ok());
    assert_eq!(lints(&text), []);
}

#[test]
fn plant001_misspelled_precondition() {
    let text = fixture("lints/plant001-misspelled-precondition.plant");
    assert_eq!(
        lints(&text),
        [
            // `hasAx` is also an effect nothing reads.
            at(&text, "PLANT002", "hasAx\n", 0).with_length(5),
            at(&text, "PLANT001", "hasAxe\n", 0).with_length(6),
        ]
    );
}

#[test]
fn plant001_on_a_goal_condition() {
    let text = "?- hasFirewood.\n";
    assert_eq!(lints(text), [at(text, "PLANT001", "hasFirewood", 0)]);
}

#[test]
fn plant002_unread_effect() {
    let text = fixture("lints/plant002-unread-effect.plant");
    assert_eq!(lints(&text), [at(&text, "PLANT002", "felled(?tree)", 1)]);
}

#[test]
fn plant003_pointless_drop() {
    let text = fixture("lints/plant003-pointless-drop.plant");
    assert_eq!(
        lints(&text),
        [at(&text, "PLANT003", "wet.", 0).with_length(3)]
    );
}

#[test]
fn plant004_missing_argument() {
    let text = fixture("lints/plant004-missing-argument.plant");
    let found = lints(&text);
    let mismatches: Vec<_> = found.iter().filter(|(id, ..)| *id == "PLANT004").collect();
    // The bare `mature` in ChopLog's `needs`, and not the facts.
    assert_eq!(
        mismatches,
        [&at(&text, "PLANT004", "mature,", 0).with_length(6)]
    );
    // The bare `mature` is also unsupplied, and `mature/1` is never read.
    assert_eq!(
        found,
        [
            at(&text, "PLANT005", "mature(oak)", 0),
            at(&text, "PLANT005", "mature(elm)", 0),
            at(&text, "PLANT001", "mature,", 0).with_length(6),
            at(&text, "PLANT004", "mature,", 0).with_length(6),
        ]
    );
}

#[test]
fn plant004_tie_goes_to_the_first_arity() {
    let text = "p(a).\np.\n?- p(a), p.\n";
    let mismatches: Vec<_> = lints(text)
        .into_iter()
        .filter(|(id, ..)| *id == "PLANT004")
        .collect();
    // Two of each arity: `p/1` is seen first, so each bare `p` is the mismatch.
    assert_eq!(
        mismatches,
        [
            at(text, "PLANT004", "p.", 0).with_length(1),
            at(text, "PLANT004", "p.", 1).with_length(1),
        ]
    );
}

#[test]
fn plant005_stray_fact() {
    let text = fixture("lints/plant005-stray-fact.plant");
    assert_eq!(
        lints(&text),
        [at(&text, "PLANT005", "raining.", 0).with_length(7)]
    );
}

#[test]
fn plant006_misspelled_limit() {
    let text = fixture("lints/plant006-misspelled-limit.plant");
    assert_eq!(lints(&text), [at(&text, "PLANT006", "hoding(?item)", 0)]);
    let fixed = text.replace("hoding", "holding");
    assert!(planter_language::load(&fixed).is_ok());
    assert_eq!(lints(&fixed), []);
}

#[test]
fn plant006_reports_each_unsupplied_pattern() {
    let text = "a(x).\nlimit 1 a(?p), b(?q), c.\n?- a(x).\n";
    assert_eq!(
        lints(text),
        [
            at(text, "PLANT006", "b(?q)", 0),
            at(text, "PLANT006", "c.", 0).with_length(1),
        ]
    );
}

#[test]
fn a_limit_neither_reads_nor_supplies() {
    // The effect and the fact are still unread, and the need is still unsupplied.
    let text =
        "wet.\nlimit 1 felled(?t), wet, dry.\noperator Chop(?t) needs dry adds felled(?t).\n";
    assert_eq!(
        lints(text),
        [
            at(text, "PLANT005", "wet", 0),
            at(text, "PLANT006", "dry", 0),
            at(text, "PLANT001", "dry", 1),
            at(text, "PLANT002", "felled(?t)", 1),
        ]
    );
}

#[test]
fn a_comparison_is_no_predicate() {
    // The term beside the comparison is the only reader of `ammo`.
    let text = "ammo(3).\noperator Shoot needs ammo(?a), ?a >= 1 adds shot.\n?- shot, 1 < 2.\n";
    assert!(planter_language::load(text).is_ok());
    assert_eq!(lints(text), []);
    let text = "ammo(3).\nshot.\n?- shot, 1 < 2.\n";
    assert_eq!(lints(text), [at(text, "PLANT005", "ammo(3)", 0)]);
}

#[test]
fn a_sum_counts_as_one_argument() {
    let text = "ammo(3).\noperator Shoot needs ammo(?a) adds ammo(?a - 1) drops ammo(?a).\n";
    assert_eq!(lints(text), []);
}

#[test]
fn syntax_error_silences_lints() {
    let text = fixture("lints/syntax-error-silences-lints.plant");
    let diagnostics = Analysis::new(&text).diagnostics(&LintConfig::default());
    let codes: Vec<_> = diagnostics.iter().map(|d| d.code.as_str()).collect();
    assert_eq!(codes, ["unexpectedToken"]);
    assert!(diagnostics.iter().all(|d| d.severity == Severity::Error));
    // Without the broken clause, the same text has its lints: `mature(oak)` and `raining` are
    // unread, and `wet` is never supplied.
    let fixed = text.replace("operator 3.\n", "");
    let ids: Vec<_> = lints(&fixed).into_iter().map(|(id, ..)| id).collect();
    assert_eq!(ids, ["PLANT005", "PLANT005", "PLANT003"]);
}

#[test]
fn lints_run_beside_semantic_errors() {
    // An unused parameter is a semantic error; the structure is sound, so lints still run.
    let text = "raining.\noperator Rest(?x)\n    adds rested.\n?- rested.\n";
    let diagnostics = Analysis::new(text).diagnostics(&LintConfig::default());
    let codes: Vec<_> = diagnostics.iter().map(|d| d.code.as_str()).collect();
    assert!(codes.contains(&"unusedParameter"), "{codes:?}");
    assert!(codes.contains(&"PLANT005"), "{codes:?}");
}

trait WithLength {
    fn with_length(self, length: usize) -> Self;
}

impl WithLength for (&'static str, Position, Position) {
    fn with_length(self, length: usize) -> Self {
        let (id, start, _) = self;
        (
            id,
            start,
            Position::new(start.line(), start.column() + length),
        )
    }
}

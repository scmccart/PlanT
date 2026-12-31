//! The Rust-only syntax tree (`planter_language::syntax`, ADR-0012): spans, per-clause recovery,
//! partial clauses, `load` agreeing with the tree's first error, and the lossless and total
//! properties of `parse`.
//!
//! The syntax API is Rust-only tooling, outside the shared language contract, so these cases and
//! the fixtures under `tests/syntax/` live in the Rust folder. The shared `fixtures/language/`
//! sources are read here too, unchanged, for the lossless round trip and for `load`'s agreement.

use std::ops::Range;
use std::path::{Path, PathBuf};

use planter_language::syntax::{
    ArgumentList, Clause, FactClause, GoalClause, LimitClause, Name, OperatorClause, ParameterList,
    SectionBody, Span, SyntaxTree, Token, TokenKind, TriviaKind, UnparsedClause, parse,
};
use planter_language::{LoadError, LoadErrorKind, LoadPhase, load};
use planter_planner::EffectArgument;
use planter_unification::Term as Value;
use proptest::prelude::*;

// --- Helpers --------------------------------------------------------------------------------------

fn crate_path(relative: &str) -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join(relative)
}

/// A Rust-only fixture under `tests/syntax/`, as exact text.
fn fixture(name: &str) -> String {
    let path = crate_path("tests/syntax").join(name);
    std::fs::read_to_string(&path).unwrap_or_else(|err| panic!("{}: {err}", path.display()))
}

/// `(start line, start column, end line, end column, byte range)`.
fn at(span: Span) -> (usize, usize, usize, usize, Range<usize>) {
    (
        span.start().line(),
        span.start().column(),
        span.end().line(),
        span.end().column(),
        span.bytes(),
    )
}

fn located(error: &LoadError) -> (LoadErrorKind, usize, usize) {
    (error.kind(), error.line(), error.column())
}

/// The position of byte offset `byte` in `text`, computed independently of the lexer: columns
/// count code points, only a line feed breaks a line, and the single leading U+FEFF occupies no
/// column.
fn position_at(text: &str, byte: usize) -> (usize, usize) {
    let (mut line, mut column) = (1, 1);
    for (offset, c) in text.char_indices() {
        if offset >= byte {
            break;
        }
        if offset == 0 && c == '\u{FEFF}' {
            continue;
        }
        if c == '\n' {
            line += 1;
            column = 1;
        } else {
            column += 1;
        }
    }
    (line, column)
}

/// The structural invariants every tree holds, whatever the text.
fn check_tree(text: &str, tree: &SyntaxTree) -> Result<(), TestCaseError> {
    prop_assert_eq!(tree.text(), text);

    let tokens = tree.tokens();
    prop_assert!(
        matches!(tokens.last().map(Token::kind), Some(TokenKind::End)),
        "the last token is not End"
    );
    prop_assert_eq!(
        tokens
            .iter()
            .filter(|token| matches!(token.kind(), TokenKind::End))
            .count(),
        1
    );
    // Progress: every token but End covers at least one code point, so there are never more
    // tokens than code points plus one.
    prop_assert!(tokens.len() <= text.chars().count() + 1);

    // Trivia and tokens tile the text, each slice is its text, and each span's positions agree
    // with an independent count over the bytes before it.
    let mut byte = 0;
    let mut pieces: Vec<(&str, Span)> = Vec::new();
    for token in tokens {
        for trivia in token.leading_trivia() {
            prop_assert!(!trivia.text().is_empty());
            if trivia.kind() == TriviaKind::ByteOrderMark {
                prop_assert_eq!(trivia.span().bytes(), 0..3);
            }
            pieces.push((trivia.text(), trivia.span()));
        }
        if !matches!(token.kind(), TokenKind::End) {
            prop_assert!(!token.text().is_empty(), "an empty token: {:?}", token);
        }
        pieces.push((token.text(), token.span()));
    }
    for (piece, span) in pieces {
        prop_assert_eq!(span.bytes().start, byte, "a gap or overlap at {:?}", piece);
        prop_assert_eq!(text.get(span.bytes()), Some(piece));
        let start = (span.start().line(), span.start().column());
        let end = (span.end().line(), span.end().column());
        prop_assert_eq!(
            start,
            position_at(text, span.bytes().start),
            "start of {:?}",
            piece
        );
        prop_assert_eq!(
            end,
            position_at(text, span.bytes().end),
            "end of {:?}",
            piece
        );
        byte = span.bytes().end;
    }
    prop_assert_eq!(byte, text.len());

    // Clauses: non-empty, contiguous token ranges covering every token but End, each span running
    // from its first token through its last.
    let mut next = 0;
    for clause in tree.clauses() {
        let range = clause.tokens();
        prop_assert_eq!(range.start, next);
        prop_assert!(range.end > range.start, "an empty clause");
        let first = tokens[range.start].span();
        let last = tokens[range.end - 1].span();
        prop_assert_eq!(at(clause.span()), first.to_span(last));
        next = range.end;
    }
    prop_assert_eq!(next, tokens.len() - 1);

    // The tree's errors are one per erroring clause, in clause order.
    let errors: Vec<_> = tree.errors().collect();
    let per_clause: Vec<_> = tree.clauses().iter().filter_map(Clause::error).collect();
    prop_assert_eq!(&errors, &per_clause);
    prop_assert_eq!(tree.first_error(), errors.first().copied());
    Ok(())
}

/// `Span::to` is crate-private, so the tests join two spans by hand.
trait JoinSpan {
    fn to_span(self, last: Span) -> (usize, usize, usize, usize, Range<usize>);
}

impl JoinSpan for Span {
    fn to_span(self, last: Span) -> (usize, usize, usize, usize, Range<usize>) {
        (
            self.start().line(),
            self.start().column(),
            last.end().line(),
            last.end().column(),
            self.bytes().start..last.bytes().end,
        )
    }
}

trait AsTuple {
    fn to_tuple(self) -> (usize, usize, usize, usize, Range<usize>);
}

impl AsTuple for Span {
    fn to_tuple(self) -> (usize, usize, usize, usize, Range<usize>) {
        at(self)
    }
}

/// `check_tree` outside a proptest.
fn checked(text: &str) -> SyntaxTree {
    let tree = parse(text);
    if let Err(failure) = check_tree(text, &tree) {
        panic!("{text:?}: {failure}");
    }
    tree
}

/// `load`'s result agrees with the tree: a syntax failure holds exactly one error, equal to the
/// tree's first; otherwise the tree has no error.
fn check_load_agrees(text: &str, tree: &SyntaxTree) -> Result<(), TestCaseError> {
    match load(text) {
        Err(errors) if errors.phase() == LoadPhase::Syntax => {
            prop_assert_eq!(errors.errors().len(), 1);
            let first = tree.first_error();
            prop_assert!(
                first.is_some(),
                "load failed with {:?}, the tree has no error",
                errors
            );
            if let Some(first) = first {
                prop_assert_eq!(located(&errors.errors()[0]), located(first));
                prop_assert_eq!(&errors.errors()[0], first);
            }
        }
        Err(errors) => {
            prop_assert_eq!(errors.phase(), LoadPhase::Semantic);
            prop_assert_eq!(tree.first_error(), None);
        }
        Ok(_) => prop_assert_eq!(tree.first_error(), None),
    }
    Ok(())
}

fn fact(clause: &Clause) -> &FactClause {
    match clause {
        Clause::Fact(fact) => fact,
        other => panic!("not a fact: {other:?}"),
    }
}

fn operator(clause: &Clause) -> &OperatorClause {
    match clause {
        Clause::Operator(operator) => operator,
        other => panic!("not an operator: {other:?}"),
    }
}

fn limit(clause: &Clause) -> &LimitClause {
    match clause {
        Clause::Limit(limit) => limit,
        other => panic!("not a limit: {other:?}"),
    }
}

fn goal(clause: &Clause) -> &GoalClause {
    match clause {
        Clause::Goal(goal) => goal,
        other => panic!("not a goal: {other:?}"),
    }
}

fn unparsed(clause: &Clause) -> &UnparsedClause {
    match clause {
        Clause::Unparsed(unparsed) => unparsed,
        other => panic!("not unparsed: {other:?}"),
    }
}

fn kind_name(clause: &Clause) -> &'static str {
    match clause {
        Clause::Fact(_) => "fact",
        Clause::Limit(_) => "limit",
        Clause::Operator(_) => "operator",
        Clause::Goal(_) => "goal",
        Clause::Unparsed(_) => "unparsed",
    }
}

fn clause_errors(tree: &SyntaxTree) -> Vec<Option<(LoadErrorKind, usize, usize)>> {
    tree.clauses()
        .iter()
        .map(|clause| clause.error().map(located))
        .collect()
}

/// An argument as text: `?name` for a variable, the display of a constant or a sum otherwise.
fn argument_text(value: &EffectArgument) -> String {
    match value {
        EffectArgument::Term(Value::Variable(variable)) => variable.to_string(),
        EffectArgument::Term(Value::Constant(constant)) => constant.to_string(),
        EffectArgument::Sum(sum) => sum.to_string(),
    }
}

fn arguments_text(arguments: &[planter_language::syntax::Argument]) -> Vec<String> {
    arguments
        .iter()
        .map(|argument| argument_text(argument.value()))
        .collect()
}

fn section_kinds(clause: &OperatorClause) -> Vec<&'static str> {
    clause
        .sections()
        .iter()
        .map(|section| match section.body() {
            SectionBody::Cost(_) => "cost",
            SectionBody::Needs(_) => "needs",
            SectionBody::Adds(_) => "adds",
            SectionBody::Drops(_) => "drops",
        })
        .collect()
}

use LoadErrorKind as K;

// --- Fixtures: two broken clauses, and spans --------------------------------------------------

#[test]
fn two_broken_clauses_yield_three_clauses_with_errors_on_the_first_and_third() {
    let text = fixture("two-broken-clauses.plant");
    let tree = checked(&text);
    assert_eq!(
        tree.clauses().iter().map(kind_name).collect::<Vec<_>>(),
        ["fact", "fact", "operator"]
    );
    assert_eq!(
        clause_errors(&tree),
        [
            Some((K::NonGroundFact, 1, 8)),
            None,
            Some((K::UnexpectedToken, 3, 10)),
        ]
    );
    // The first keeps its functor and its variable argument; the second holds its fact.
    let first = fact(&tree.clauses()[0]);
    assert_eq!(first.functor().text(), "mature");
    assert_eq!(arguments_text(first.arguments()), ["?x"]);
    assert_eq!(first.arguments()[0].span().to_tuple(), (1, 8, 1, 10, 7..9));
    let second = fact(&tree.clauses()[1]);
    assert!(second.fact().is_some());
    assert_eq!(&text[second.span().bytes()], "tree(oak).");
    // The third is an operator whose name was never read; the error is at the `3`.
    let third = operator(&tree.clauses()[2]);
    assert!(third.name().is_none());
    assert_eq!(&text[third.span().bytes()], "operator 3.");
}

#[test]
fn spans_locate_the_name_parameter_section_term_and_variable() {
    let text = fixture("spans.plant");
    assert_eq!(text, "operator ChopLog(?tree) needs mature(?tree).\n");
    let tree = checked(&text);
    assert_eq!(tree.first_error(), None);
    let [clause] = tree.clauses() else {
        panic!("expected one clause: {:?}", tree.clauses());
    };
    let op = operator(clause);
    let slice = |span: Span| &text[span.bytes()];

    assert_eq!(op.keyword().to_tuple(), (1, 1, 1, 9, 0..8));
    let name = op.name().expect("the operator's name");
    assert_eq!(name.text(), "ChopLog");
    assert_eq!(name.span().to_tuple(), (1, 10, 1, 17, 9..16));

    let parameters = op.parameter_list().expect("a parameter list");
    assert_eq!(parameters.span().to_tuple(), (1, 17, 1, 24, 16..23));
    let [parameter] = op.parameters() else {
        panic!("expected one parameter");
    };
    assert_eq!(parameter.variable().to_string(), "?tree");
    assert_eq!(parameter.span().to_tuple(), (1, 18, 1, 23, 17..22));
    assert_eq!(slice(parameter.span()), "?tree");

    let [section] = op.sections() else {
        panic!("expected one section");
    };
    assert!(matches!(section.body(), SectionBody::Needs(_)));
    assert_eq!(section.keyword().to_tuple(), (1, 25, 1, 30, 24..29));
    assert_eq!(section.span().to_tuple(), (1, 25, 1, 44, 24..43));
    assert_eq!(slice(section.span()), "needs mature(?tree)");

    let [term] = section.terms() else {
        panic!("expected one term");
    };
    assert_eq!(term.functor().text(), "mature");
    assert_eq!(term.functor().span().to_tuple(), (1, 31, 1, 37, 30..36));
    assert_eq!(term.span().to_tuple(), (1, 31, 1, 44, 30..43));
    assert_eq!(slice(term.span()), "mature(?tree)");

    let [argument] = term.arguments() else {
        panic!("expected one argument");
    };
    assert_eq!(
        argument.variable().map(ToString::to_string).as_deref(),
        Some("?tree")
    );
    assert_eq!(argument.span().to_tuple(), (1, 38, 1, 43, 37..42));
    assert_eq!(slice(argument.span()), "?tree");

    assert_eq!(
        op.period().map(AsTuple::to_tuple),
        Some((1, 44, 1, 45, 43..44))
    );
    assert_eq!(clause.span().to_tuple(), (1, 1, 1, 45, 0..44));
    // Parameters first, then arguments, in source order.
    let occurrences: Vec<_> = clause
        .variable_occurrences()
        .into_iter()
        .map(|(variable, span)| (variable.to_string(), span.bytes()))
        .collect();
    assert_eq!(
        occurrences,
        [("?tree".to_string(), 17..22), ("?tree".to_string(), 37..42)]
    );
    // The final line feed is trailing trivia.
    assert_eq!(tree.trailing_trivia().len(), 1);
    assert_eq!(tree.trailing_trivia()[0].text(), "\n");
}

#[test]
fn a_leading_bom_shifts_bytes_but_not_columns() {
    let text = format!("\u{FEFF}{}", fixture("spans.plant"));
    let tree = checked(&text);
    let op = operator(&tree.clauses()[0]);
    assert_eq!(
        op.name().map(|name| name.span().to_tuple()),
        Some((1, 10, 1, 17, 12..19))
    );
    assert_eq!(
        op.sections()[0].terms()[0].arguments()[0].span().to_tuple(),
        (1, 38, 1, 43, 40..45)
    );
}

// --- Partial facts --------------------------------------------------------------------------------

#[test]
fn a_broken_fact_keeps_its_functor_and_the_arguments_before_the_error() {
    let text = "at(a, ?x b).\nok.\n";
    let tree = checked(text);
    assert_eq!(
        clause_errors(&tree),
        [Some((K::UnexpectedToken, 1, 10)), None]
    );
    let broken = fact(&tree.clauses()[0]);
    assert_eq!(broken.functor().text(), "at");
    assert_eq!(arguments_text(broken.arguments()), ["a", "?x"]);
    let list = broken.argument_list().expect("the argument list");
    assert_eq!(list.open().to_tuple(), (1, 3, 1, 4, 2..3));
    assert_eq!(list.close(), None);
    assert_eq!(broken.period(), None);
    assert!(broken.fact().is_none());
    // The skipped `b ) .` belong to the broken clause.
    assert_eq!(&text[broken.span().bytes()], "at(a, ?x b).");
    assert_eq!(fact(&tree.clauses()[1]).functor().text(), "ok");
}

#[test]
fn a_fact_cut_off_by_the_end_of_the_text_keeps_its_arguments() {
    let tree = checked("f(a, ");
    assert_eq!(clause_errors(&tree), [Some((K::UnexpectedEndOfText, 1, 6))]);
    assert_eq!(arguments_text(fact(&tree.clauses()[0]).arguments()), ["a"]);
}

#[test]
fn a_nested_term_keeps_the_arguments_before_it_and_recovers_after_the_period() {
    let tree = checked("f(a(b)).\ng.");
    assert_eq!(clause_errors(&tree), [Some((K::NestedTerm, 1, 4)), None]);
    assert_eq!(arguments_text(fact(&tree.clauses()[0]).arguments()), ["a"]);
    assert_eq!(fact(&tree.clauses()[1]).functor().text(), "g");
}

#[test]
fn a_valid_fact_holds_its_value_and_every_part() {
    let text = "at(agent, 3).";
    let tree = checked(text);
    let clause = fact(&tree.clauses()[0]);
    assert!(clause.error().is_none());
    assert_eq!(
        clause.fact().map(ToString::to_string).as_deref(),
        Some("at(agent, 3)")
    );
    assert_eq!(arguments_text(clause.arguments()), ["agent", "3"]);
    assert_eq!(
        clause
            .argument_list()
            .and_then(ArgumentList::close)
            .map(AsTuple::to_tuple),
        Some((1, 12, 1, 13, 11..12))
    );
    assert_eq!(
        clause.period().map(AsTuple::to_tuple),
        Some((1, 13, 1, 14, 12..13))
    );
}

// --- Partial operators ----------------------------------------------------------------------------

#[test]
fn a_bad_parameter_keeps_the_name_and_the_parameters_before_it() {
    let tree = checked("operator Chop(?x, y) needs a.\nok.");
    assert_eq!(
        clause_errors(&tree),
        [Some((K::ParameterNotVariable, 1, 19)), None]
    );
    let op = operator(&tree.clauses()[0]);
    assert_eq!(op.name().map(Name::text), Some("Chop"));
    let parameters: Vec<_> = op
        .parameters()
        .iter()
        .map(|parameter| parameter.variable().to_string())
        .collect();
    assert_eq!(parameters, ["?x"]);
    assert_eq!(op.parameter_list().and_then(ParameterList::close), None);
    assert_eq!(op.sections(), []);
    assert!(op.schema().is_none());
    assert_eq!(fact(&tree.clauses()[1]).functor().text(), "ok");
}

#[test]
fn a_broken_section_keeps_the_sections_and_terms_read_before_the_error() {
    let text = "operator Chop(?t) cost 2 needs a(?t), b(?t adds c.\nok.";
    let tree = checked(text);
    assert_eq!(
        clause_errors(&tree),
        [Some((K::UnexpectedToken, 1, 44)), None]
    );
    let op = operator(&tree.clauses()[0]);
    assert_eq!(section_kinds(op), ["cost", "needs"]);
    let SectionBody::Cost(Some(cost)) = op.sections()[0].body() else {
        panic!("the cost section lost its value");
    };
    assert!((cost.cost().value() - 2.0).abs() < f64::EPSILON);
    assert_eq!(cost.span().to_tuple(), (1, 24, 1, 25, 23..24));
    let terms = op.sections()[1].terms();
    let functors: Vec<_> = terms.iter().map(|term| term.functor().text()).collect();
    assert_eq!(functors, ["a", "b"]);
    assert_eq!(arguments_text(terms[1].arguments()), ["?t"]);
    assert_eq!(terms[1].argument_list().and_then(ArgumentList::close), None);
    // The `adds` after the error is skipped, not a section.
    let occurrences: Vec<_> = tree.clauses()[0]
        .variable_occurrences()
        .into_iter()
        .map(|(_, span)| span.start().column())
        .collect();
    assert_eq!(occurrences, [15, 34, 41]);
}

#[test]
fn sections_are_kept_in_source_order() {
    let tree = checked("operator O drops d adds a needs n cost 1.");
    assert_eq!(tree.first_error(), None);
    let op = operator(&tree.clauses()[0]);
    assert_eq!(section_kinds(op), ["drops", "adds", "needs", "cost"]);
    assert!(op.schema().is_some());
}

#[test]
fn a_duplicated_section_is_kept_with_an_empty_body() {
    let tree = checked("operator O needs a needs b.");
    assert_eq!(clause_errors(&tree), [Some((K::DuplicateSection, 1, 20))]);
    let op = operator(&tree.clauses()[0]);
    assert_eq!(section_kinds(op), ["needs", "needs"]);
    assert_eq!(op.sections()[0].terms().len(), 1);
    assert_eq!(op.sections()[1].terms(), []);
    assert_eq!(op.sections()[1].keyword().start().column(), 20);
}

#[test]
fn an_invalid_cost_keeps_its_section_without_a_value() {
    let tree = checked("operator O cost -1.");
    assert_eq!(clause_errors(&tree), [Some((K::InvalidCost, 1, 17))]);
    let op = operator(&tree.clauses()[0]);
    assert!(matches!(op.sections()[0].body(), SectionBody::Cost(None)));
}

#[test]
fn an_operator_cut_off_by_the_end_of_the_text_keeps_its_sections() {
    let tree = checked("operator O needs a");
    assert_eq!(
        clause_errors(&tree),
        [Some((K::UnexpectedEndOfText, 1, 19))]
    );
    assert_eq!(section_kinds(operator(&tree.clauses()[0])), ["needs"]);
}

// --- Partial goals --------------------------------------------------------------------------------

#[test]
fn a_broken_named_goal_keeps_its_name_query_and_conditions() {
    let tree = checked("warm ?- hot(?x), cold(.\nok.");
    // The error is the period itself, so recovery resumes right after it.
    assert_eq!(
        clause_errors(&tree),
        [Some((K::UnexpectedToken, 1, 23)), None]
    );
    let broken = goal(&tree.clauses()[0]);
    assert_eq!(broken.name().map(Name::text), Some("warm"));
    assert_eq!(broken.query().to_tuple(), (1, 6, 1, 8, 5..7));
    let functors: Vec<_> = broken
        .conditions()
        .iter()
        .map(|term| term.functor().text())
        .collect();
    assert_eq!(functors, ["hot", "cold"]);
    assert_eq!(arguments_text(broken.conditions()[0].arguments()), ["?x"]);
    assert!(broken.goal().is_none());
    assert_eq!(broken.period(), None);
    assert_eq!(fact(&tree.clauses()[1]).functor().text(), "ok");
}

#[test]
fn a_broken_anonymous_goal_keeps_the_conditions_before_the_error() {
    let tree = checked("?- a b.");
    assert_eq!(clause_errors(&tree), [Some((K::UnexpectedToken, 1, 6))]);
    let broken = goal(&tree.clauses()[0]);
    assert!(broken.name().is_none());
    assert_eq!(broken.query().to_tuple(), (1, 1, 1, 3, 0..2));
    assert_eq!(broken.conditions().len(), 1);
    assert_eq!(broken.conditions()[0].functor().text(), "a");
}

#[test]
fn valid_goals_named_anonymous_and_empty_hold_their_values() {
    let tree = checked("w ?- a(?x), b.\n?- .\n");
    assert_eq!(tree.first_error(), None);
    let named = goal(&tree.clauses()[0]);
    assert_eq!(named.name().map(Name::text), Some("w"));
    assert_eq!(named.conditions().len(), 2);
    assert!(named.goal().is_some());
    let empty = goal(&tree.clauses()[1]);
    assert!(empty.name().is_none());
    assert_eq!(empty.conditions(), []);
    assert_eq!(empty.period().map(|span| span.start().column()), Some(4));
}

// --- Comparisons and sums -------------------------------------------------------------------------

#[test]
fn comparisons_and_sums_hold_their_values_and_every_part() {
    let text =
        "operator Hit(?e) needs ?a>=1, hp(?e, ?h), ammo(?a), ?h < 2.5+?a adds hp(?e, ?h -3).";
    let tree = checked(text);
    assert_eq!(tree.first_error(), None);
    let slice = |span: Span| &text[span.bytes()];
    let op = operator(&tree.clauses()[0]);
    let [needs, adds] = op.sections() else {
        panic!("expected two sections");
    };
    assert_eq!(needs.terms().len(), 2);
    let [first, second] = needs.comparisons() else {
        panic!("expected two comparisons");
    };
    assert_eq!(slice(first.span()), "?a>=1");
    assert_eq!(first.relation().map(slice), Some(">="));
    assert_eq!(
        first.value().map(ToString::to_string).as_deref(),
        Some("?a >= 1")
    );
    assert_eq!(slice(second.span()), "?h < 2.5+?a");
    let operands: Vec<_> = second.operands().iter().map(|o| slice(o.span())).collect();
    assert_eq!(operands, ["?h", "2.5", "?a"]);

    assert_eq!(adds.comparisons(), []);
    let [enemy, health] = adds.terms()[0].arguments() else {
        panic!("expected two arguments");
    };
    assert_eq!(enemy.operands(), []);
    assert_eq!(slice(health.span()), "?h -3");
    assert_eq!(argument_text(health.value()), "?h - 3");
    assert!(health.variable().is_none());
    let operands: Vec<_> = health.operands().iter().map(|o| slice(o.span())).collect();
    assert_eq!(operands, ["?h", "3"]);

    // In source order, although the terms and the comparisons are two lists.
    let variables: Vec<_> = tree.clauses()[0]
        .variable_occurrences()
        .into_iter()
        .map(|(_, span)| slice(span))
        .collect();
    assert_eq!(
        variables,
        ["?e", "?a", "?e", "?h", "?a", "?h", "?a", "?e", "?h"]
    );
    let schema = op.schema().expect("the schema");
    assert_eq!(schema.preconditions().len(), 2);
    assert_eq!(schema.comparisons().len(), 2);
}

#[test]
fn a_broken_comparison_or_sum_keeps_the_operands_before_the_error() {
    let text = "?- n(?x), ?x + 1 , a.\n?- ?x < .\noperator O adds n(?x - 1 + a).\nn(4 - 1).\nok.";
    let tree = checked(text);
    assert_eq!(
        clause_errors(&tree),
        [
            Some((K::UnexpectedToken, 1, 18)),
            Some((K::UnexpectedToken, 2, 9)),
            Some((K::UnexpectedToken, 3, 28)),
            Some((K::ExpressionNotAllowed, 4, 5)),
            None,
        ]
    );
    let first = &goal(&tree.clauses()[0]).comparisons()[0];
    assert_eq!(first.operands().len(), 2);
    assert_eq!(first.relation(), None);
    assert!(first.value().is_none());
    let second = &goal(&tree.clauses()[1]).comparisons()[0];
    assert_eq!(second.operands().len(), 1);
    assert_eq!(second.relation().map(|span| span.start().column()), Some(7));
    let sum = &operator(&tree.clauses()[2]).sections()[0].terms()[0].arguments()[0];
    assert_eq!(sum.operands().len(), 2);
    assert_eq!(tree.clauses()[2].variable_occurrences().len(), 1);
    assert_eq!(arguments_text(fact(&tree.clauses()[3]).arguments()), ["4"]);
}

#[test]
fn a_goal_with_an_unbound_numeric_variable_is_valid_syntax_without_a_value() {
    let tree = checked("down ?- hp(goblin, ?h), ?x <= 0.");
    assert_eq!(tree.first_error(), None);
    assert!(goal(&tree.clauses()[0]).goal().is_none());
}

// --- Limits ---------------------------------------------------------------------------------------

#[test]
fn a_valid_limit_holds_its_value_and_every_part() {
    let text = "limit 2 per ?a, ?b in(?a, ?b), held(?b, ?a).";
    let tree = checked(text);
    let clause = limit(&tree.clauses()[0]);
    let slice = |span: Span| &text[span.bytes()];
    assert!(clause.error().is_none());
    assert_eq!(clause.limit().map(planter_planner::Limit::count), Some(2));
    assert_eq!(slice(clause.keyword()), "limit");
    assert_eq!(clause.count().map(slice), Some("2"));
    assert_eq!(clause.per().map(slice), Some("per"));
    let key: Vec<_> = clause.key().iter().map(|v| slice(v.span())).collect();
    assert_eq!(key, ["?a", "?b"]);
    let patterns: Vec<_> = clause.patterns().iter().map(|t| slice(t.span())).collect();
    assert_eq!(patterns, ["in(?a, ?b)", "held(?b, ?a)"]);
    assert_eq!(clause.period().map(slice), Some("."));
    assert_eq!(slice(clause.span()), text);
    // The key first, then the patterns, in source order.
    let variables: Vec<_> = tree.clauses()[0]
        .variable_occurrences()
        .into_iter()
        .map(|(_, span)| slice(span))
        .collect();
    assert_eq!(variables, ["?a", "?b", "?a", "?b", "?b", "?a"]);
}

#[test]
fn a_broken_limit_keeps_the_parts_before_the_error() {
    let text = "limit 0 at(?x).\nlimit 1 per ?a in(?a), ; .\nlimit 1 per.\nok.\n";
    let tree = checked(text);
    assert_eq!(
        tree.clauses().iter().map(kind_name).collect::<Vec<_>>(),
        ["limit", "limit", "limit", "fact"]
    );
    assert_eq!(
        clause_errors(&tree),
        [
            Some((K::InvalidLimit, 1, 7)),
            Some((K::UnexpectedCharacter, 2, 24)),
            Some((K::UnexpectedToken, 3, 12)),
            None,
        ]
    );
    let no_count = limit(&tree.clauses()[0]);
    assert!(no_count.count().is_none());
    assert!(no_count.limit().is_none());
    let partial = limit(&tree.clauses()[1]);
    assert_eq!(partial.key().len(), 1);
    assert_eq!(partial.patterns().len(), 1);
    assert!(partial.period().is_none());
    let no_key = limit(&tree.clauses()[2]);
    assert!(no_key.count().is_some());
    assert!(no_key.per().is_some());
    assert_eq!(no_key.key(), []);
}

// --- Unparsed clauses and recovery ----------------------------------------------------------------

#[test]
fn tokens_that_begin_no_clause_become_unparsed_clauses_through_the_next_period() {
    let text = "cost 1.\n) x.\n; f(a).\nf ; g.\nh.";
    let tree = checked(text);
    assert_eq!(
        tree.clauses().iter().map(kind_name).collect::<Vec<_>>(),
        ["unparsed", "unparsed", "unparsed", "unparsed", "fact"]
    );
    assert_eq!(
        clause_errors(&tree),
        [
            Some((K::ReservedWord, 1, 1)),
            Some((K::UnexpectedToken, 2, 1)),
            Some((K::UnexpectedCharacter, 3, 1)),
            // An identifier followed by a lexical error, found while peeking for `?-`.
            Some((K::UnexpectedCharacter, 4, 3)),
            None,
        ]
    );
    let spans: Vec<_> = tree.clauses()[..4]
        .iter()
        .map(|clause| &text[unparsed(clause).span().bytes()])
        .collect();
    assert_eq!(spans, ["cost 1.", ") x.", "; f(a).", "f ; g."]);
}

#[test]
fn clause_order_across_kinds_is_source_order() {
    let tree = checked("a.\noperator O.\n?- a.\n;.\nb.\nw ?- .\noperator 1.\n");
    assert_eq!(
        tree.clauses().iter().map(kind_name).collect::<Vec<_>>(),
        [
            "fact", "operator", "goal", "unparsed", "fact", "goal", "operator"
        ]
    );
    assert_eq!(tree.errors().count(), 2);
}

#[test]
fn a_period_inside_a_quoted_string_does_not_end_recovery() {
    let tree = checked("f(a b \"x. y\"). g(c).");
    assert_eq!(
        clause_errors(&tree),
        [Some((K::UnexpectedToken, 1, 5)), None]
    );
    assert_eq!(fact(&tree.clauses()[1]).functor().text(), "g");
}

#[test]
fn an_unterminated_string_runs_to_its_line_end_and_takes_the_period_on_it() {
    // The string's extent is `"abc.`, so that period is inside it; recovery runs on through the
    // period of `g(c).`, and `h.` starts the next clause.
    let tree = checked("f(\"abc.\ng(c).\nh.");
    assert_eq!(
        clause_errors(&tree),
        [Some((K::UnterminatedString, 1, 3)), None]
    );
    assert_eq!(fact(&tree.clauses()[1]).functor().text(), "h");
}

#[test]
fn a_text_with_no_period_is_one_clause_through_the_end() {
    let text = "f(a) g(b) h";
    let tree = checked(text);
    assert_eq!(clause_errors(&tree), [Some((K::UnexpectedToken, 1, 6))]);
    assert_eq!(tree.clauses()[0].span().bytes(), 0..text.len());
}

#[test]
fn every_later_broken_clause_records_its_own_first_error() {
    let text = "a(?x).\nb(1, ).\noperator O cost x.\n?- c(.\n:- d.\ne(\"\\t\").\nok.";
    let tree = checked(text);
    assert_eq!(
        clause_errors(&tree),
        [
            Some((K::NonGroundFact, 1, 3)),
            Some((K::UnexpectedToken, 2, 6)),
            Some((K::UnexpectedToken, 3, 17)),
            Some((K::UnexpectedToken, 4, 6)),
            Some((K::RulesNotSupported, 5, 1)),
            Some((K::InvalidEscape, 6, 4)),
            None,
        ]
    );
}

#[test]
fn empty_and_trivia_only_texts_have_no_clauses() {
    for text in ["", "   ", "// c", "\u{FEFF}", "\r\n// a\r\n"] {
        let tree = checked(text);
        assert!(tree.clauses().is_empty(), "{text:?}");
        assert_eq!(tree.tokens().len(), 1);
        assert_eq!(tree.first_error(), None);
    }
}

// --- load agrees with the tree --------------------------------------------------------------------

/// Texts with several broken clauses, in several orders and kinds.
const SEVERAL_BROKEN: &[&str] = &[
    "mature(?x).\ntree(oak).\noperator 3.\n",
    "a(?x).\nb(1, ).\noperator O cost x.\n?- c(.\n:- d.\ne(\"\\t\").\nok.",
    "cost 1.\n) x.\n; f(a).\nf ; g.\nh.",
    "operator O needs a needs b.\noperator P cost -1.\n",
    "f(\"abc.\ng(c).\nh(.\n",
    "ok.\nw ?- a(?x b.\n?- .\nq(?y).\n",
    "\u{FEFF}🌲.\n\"\".\n3rd.\n",
    "operator O(?x, y) needs a(?x).\noperator O(?x) needs a(?x).\nf(?cost).\n",
    "?- a.\n?- b.\nf(a()).\ng(h(i)).\n",
];

#[test]
fn loading_several_broken_clauses_fails_with_exactly_the_trees_first_error() {
    for text in SEVERAL_BROKEN {
        let tree = checked(text);
        assert!(
            tree.errors().count() >= 2,
            "{text:?} has fewer than two broken clauses: {:?}",
            clause_errors(&tree)
        );
        let errors = load(text).expect_err(text);
        assert_eq!(errors.phase(), LoadPhase::Syntax, "{text:?}");
        assert_eq!(errors.errors().len(), 1, "{text:?}");
        assert_eq!(
            Some(located(&errors.errors()[0])),
            tree.first_error().map(located),
            "{text:?}"
        );
        assert_eq!(Some(&errors.errors()[0]), tree.first_error(), "{text:?}");
    }
}

// --- The shared fixtures: lossless, and load agrees -----------------------------------------------

/// Every `.plant` source under `fixtures/language/load/` (canonical texts included), and every
/// write case's expected text, as `(name, text)`.
fn fixture_sources() -> Vec<(String, String)> {
    let root = crate_path("../../../fixtures/language");
    let mut sources = Vec::new();
    let load_dir = root.join("load");
    for entry in std::fs::read_dir(&load_dir).expect("fixtures/language/load") {
        let path = entry.expect("a directory entry").path();
        if path.extension().is_some_and(|ext| ext == "plant") {
            let bytes = std::fs::read(&path).expect("a fixture source");
            let text = String::from_utf8(bytes).expect("UTF-8, BOM kept");
            sources.push((path.display().to_string(), text));
        }
    }
    let write_dir = root.join("write");
    for entry in std::fs::read_dir(&write_dir).expect("fixtures/language/write") {
        let path = entry.expect("a directory entry").path();
        let bytes = std::fs::read(&path).expect("a write case");
        let case: serde_json::Value = serde_json::from_slice(&bytes).expect("JSON");
        if let Some(text) = case["expect"]["text"].as_str() {
            sources.push((path.display().to_string(), text.to_string()));
        }
    }
    sources.sort();
    sources
}

#[test]
fn every_fixture_source_round_trips_through_the_tree() {
    let sources = fixture_sources();
    assert!(sources.len() >= 72, "found only {} sources", sources.len());
    // The fixtures cover the lexical edges the round trip must keep.
    let all: String = sources.iter().map(|(_, text)| text.as_str()).collect();
    for needle in ["\r\n", "\u{FEFF}", "//", "🌲"] {
        assert!(all.contains(needle), "no fixture source holds {needle:?}");
    }
    for (name, text) in &sources {
        let tree = parse(text);
        assert_eq!(tree.text(), *text, "{name}");
        if let Err(failure) = check_tree(text, &tree) {
            panic!("{name}: {failure}");
        }
    }
}

#[test]
fn on_every_fixture_load_case_load_agrees_with_the_tree() {
    let mut syntax_failures = 0;
    for (name, text) in fixture_sources() {
        let tree = parse(&text);
        if let Err(failure) = check_load_agrees(&text, &tree) {
            panic!("{name}: {failure}");
        }
        syntax_failures += usize::from(tree.first_error().is_some());
    }
    assert!(
        syntax_failures >= 30,
        "only {syntax_failures} syntax failures"
    );
}

// --- Properties -----------------------------------------------------------------------------------

/// Fragments that reach every lexical and grammatical edge when strung together.
const FRAGMENTS: &[&str] = &[
    "operator",
    "cost",
    "needs",
    "adds",
    "drops",
    "limit",
    "per",
    "true",
    "false",
    "?-",
    "?x",
    "?cost",
    "?",
    "-",
    ":-",
    ":",
    "//",
    "/",
    "(",
    ")",
    ",",
    ".",
    "\"",
    "\\",
    "\\\"",
    "\\t",
    "\"a b\"",
    "\"a. b\"",
    "\"\"",
    "a",
    "B_1",
    "mature",
    "Chop",
    "0",
    "4",
    "4.",
    "4.5",
    "1E5",
    "1e",
    "2E+",
    "-3",
    "007",
    "3rd",
    "9223372036854775808",
    "1E309",
    "1E-400",
    "+",
    "<",
    "<=",
    ">",
    ">=",
    "=",
    "?x-1",
    "?x + 1 > ?y",
    " ",
    "\n",
    "\r\n",
    "\r",
    "\t",
    "\u{FEFF}",
    "é",
    "🌲",
    "\u{1F600}",
    "\u{A0}",
    ";",
    "_",
];

fn fragment_text() -> impl Strategy<Value = String> {
    prop::collection::vec(prop::sample::select(FRAGMENTS), 0..48).prop_map(|parts| parts.concat())
}

fn identifier() -> impl Strategy<Value = String> {
    "[a-z][a-zA-Z0-9_]{0,4}"
}

fn argument() -> impl Strategy<Value = String> {
    prop_oneof![
        identifier(),
        "\\?[a-z]{1,3}",
        prop::sample::select(&["3", "-1", "4.5", "\"Old Tom\"", "true", "false"][..])
            .prop_map(ToString::to_string),
    ]
}

fn term_of(argument: impl Strategy<Value = String>) -> impl Strategy<Value = String> {
    (identifier(), prop::collection::vec(argument, 0..3)).prop_map(|(functor, arguments)| {
        if arguments.is_empty() {
            functor
        } else {
            format!("{functor}({})", arguments.join(", "))
        }
    })
}

fn term() -> impl Strategy<Value = String> {
    term_of(argument())
}

/// One operand, or several with signs between them, with and without spaces.
fn expression() -> impl Strategy<Value = String> {
    let operand = || {
        prop_oneof![
            "\\?[a-z]{1,3}",
            prop::sample::select(&["3", "-1", "4.5", "1E2"][..]).prop_map(ToString::to_string),
        ]
    };
    let sign = prop::sample::select(&["+", "-", " + ", " - ", " -"][..]);
    (operand(), prop::collection::vec((sign, operand()), 0..3)).prop_map(|(first, rest)| {
        rest.into_iter()
            .fold(first, |text, (sign, operand)| text + sign + &operand)
    })
}

/// A term or a comparison.
fn condition() -> impl Strategy<Value = String> {
    prop_oneof![
        3 => term(),
        1 => (
            expression(),
            prop::sample::select(&["<", "<=", " > ", ">="][..]),
            expression(),
        )
            .prop_map(|(left, relation, right)| left + relation + &right),
    ]
}

fn section() -> impl Strategy<Value = String> {
    prop_oneof![
        prop::sample::select(&["1", "2.5", "0", "-1"][..]).prop_map(|cost| format!("cost {cost}")),
        prop::collection::vec(condition(), 1..3)
            .prop_map(|items| format!("needs {}", items.join(", "))),
        prop::collection::vec(term_of(prop_oneof![argument(), expression()]), 1..3)
            .prop_map(|terms| format!("adds {}", terms.join(", "))),
        prop::collection::vec(term(), 1..3).prop_map(|terms| format!("drops {}", terms.join(", "))),
    ]
}

/// One clause that is valid, or nearly so (a variable in a fact, a reserved word, a negative
/// cost, a repeated section, a limit of zero).
fn clause() -> impl Strategy<Value = String> {
    prop_oneof![
        term().prop_map(|fact| format!("{fact}.")),
        (
            prop::sample::select(&["1", "2", "007", "0", "1.5"][..]),
            prop::collection::vec("\\?[a-z]{1,3}", 0..3),
            prop::collection::vec(term(), 1..3),
        )
            .prop_map(|(count, key, patterns)| {
                let key = if key.is_empty() {
                    String::new()
                } else {
                    format!(" per {}", key.join(", "))
                };
                format!("limit {count}{key} {}.", patterns.join(", "))
            }),
        (
            identifier(),
            prop::collection::vec("\\?[a-z]{1,3}", 0..3),
            prop::collection::vec(section(), 0..4),
        )
            .prop_map(|(name, parameters, sections)| {
                let parameters = if parameters.is_empty() {
                    String::new()
                } else {
                    format!("({})", parameters.join(", "))
                };
                let sections: String = sections.iter().flat_map(|s| [" ", s.as_str()]).collect();
                format!("operator {name}{parameters}{sections}.")
            }),
        (
            prop::option::of(identifier()),
            prop::collection::vec(condition(), 0..3)
        )
            .prop_map(|(name, terms)| {
                let name = name.map(|name| format!("{name} ")).unwrap_or_default();
                format!("{name}?- {}.", terms.join(", "))
            }),
    ]
}

#[derive(Clone, Debug)]
enum Mutation {
    Delete(usize),
    Insert(&'static str),
}

/// A few clauses with separators, then a few random deletions and insertions, at code-point
/// boundaries.
fn near_valid_text() -> impl Strategy<Value = String> {
    let separator = prop::sample::select(&[" ", "\n", "\r\n", " // note\n", "", "\n\n"][..]);
    let mutation = prop_oneof![
        (1usize..4).prop_map(Mutation::Delete),
        prop::sample::select(FRAGMENTS).prop_map(Mutation::Insert),
    ];
    (
        prop::option::of(Just("\u{FEFF}")),
        prop::collection::vec((clause(), separator), 1..6),
        prop::collection::vec((any::<prop::sample::Index>(), mutation), 0..4),
    )
        .prop_map(|(bom, clauses, mutations)| {
            let mut chars: Vec<char> = bom.unwrap_or_default().chars().collect();
            for (clause, separator) in clauses {
                chars.extend(clause.chars());
                chars.extend(separator.chars());
            }
            for (index, mutation) in mutations {
                let at = index.index(chars.len() + 1);
                match mutation {
                    Mutation::Delete(count) => {
                        let end = (at + count).min(chars.len());
                        chars.drain(at..end);
                    }
                    Mutation::Insert(fragment) => {
                        chars.splice(at..at, fragment.chars());
                    }
                }
            }
            chars.into_iter().collect()
        })
}

fn check_parse(text: &str) -> Result<(), TestCaseError> {
    let tree = parse(text);
    check_tree(text, &tree)?;
    // Pure: the same text gives the same tree.
    prop_assert_eq!(&parse(text), &tree);
    Ok(())
}

proptest! {
    #[test]
    fn parsing_any_string_is_lossless_and_never_panics(text in any::<String>()) {
        check_parse(&text)?;
    }

    #[test]
    fn parsing_any_token_soup_is_lossless_and_never_panics(text in fragment_text()) {
        check_parse(&text)?;
    }

    #[test]
    fn parsing_near_valid_text_is_lossless_and_never_panics(text in near_valid_text()) {
        check_parse(&text)?;
    }

    #[test]
    fn loads_error_is_the_trees_first_error_over_near_valid_text(text in near_valid_text()) {
        check_load_agrees(&text, &parse(&text))?;
    }

    #[test]
    fn loads_error_is_the_trees_first_error_over_token_soup(text in fragment_text()) {
        check_load_agrees(&text, &parse(&text))?;
    }
}

//! Loading goal clauses, and the error policies: the `domain-language` spec's "Goal clauses are
//! queries", "Several goals must all be named", "Reserved words and reserved syntax are
//! rejected", "The first syntax error stops loading", and "Semantic errors are collected".

use planter_language::{Document, LoadErrorKind, LoadPhase, load};
use planter_unification::{Constant, Fact, Term, Variable};

fn document(text: &str) -> Document {
    load(text).unwrap_or_else(|errors| panic!("{text:?} failed to load: {errors}"))
}

/// Every error `text` reports in `phase`, as (kind name, line, column).
fn errors(text: &str, phase: LoadPhase) -> Vec<(&'static str, usize, usize)> {
    let errors = match load(text) {
        Ok(document) => panic!("{text:?} loaded: {document:?}"),
        Err(errors) => errors,
    };
    assert_eq!(errors.phase(), phase, "{errors}");
    errors
        .iter()
        .map(|error| (error.kind().name(), error.line(), error.column()))
        .collect()
}

fn syntax_error(text: &str) -> (&'static str, usize, usize) {
    let errors = errors(text, LoadPhase::Syntax);
    assert_eq!(errors.len(), 1, "{errors:?}");
    errors[0]
}

fn semantic_errors(text: &str) -> Vec<(&'static str, usize, usize)> {
    errors(text, LoadPhase::Semantic)
}

fn str(value: &str) -> Term {
    Term::Constant(Constant::str(value).unwrap())
}

fn var(name: &str) -> Term {
    Term::Variable(Variable::new(name).unwrap())
}

fn fact(functor: &str, args: impl IntoIterator<Item = Term>) -> Fact {
    Fact::new(functor, args).unwrap()
}

// --- Goal clauses are queries -------------------------------------------------------------------

#[test]
fn an_anonymous_goal() {
    let document = document("?- hasFirewood.");
    assert_eq!(document.goals().len(), 1);
    assert_eq!(document.goals()[0].name(), None);
    assert_eq!(
        document.goals()[0].goal().conditions(),
        [fact("hasFirewood", [])]
    );
}

#[test]
fn a_named_goal_with_variables() {
    let document = document("home ?- at(agent, camp), log(?any).");
    let goal = &document.goals()[0];
    assert_eq!(goal.name(), Some("home"));
    assert_eq!(
        goal.goal().conditions(),
        [
            fact("at", [str("agent"), str("camp")]),
            fact("log", [var("any")])
        ]
    );
}

#[test]
fn an_empty_goal() {
    let anonymous = document("?- .");
    assert_eq!(anonymous.goals().len(), 1);
    assert_eq!(anonymous.goals()[0].goal().conditions().len(), 0);
    let named = document("fed ?- .");
    assert_eq!(named.goals()[0].name(), Some("fed"));
    assert_eq!(named.goals()[0].goal().conditions().len(), 0);
}

#[test]
fn goals_keep_their_written_order() {
    let document = document("warm ?- hasFirewood.\nhome ?- at(agent, camp).\nfed ?- .");
    let names: Vec<_> = document.goals().iter().map(|goal| goal.name()).collect();
    assert_eq!(names, [Some("warm"), Some("home"), Some("fed")]);
}

#[test]
fn goal_punctuation() {
    assert_eq!(syntax_error("?- hasAxe"), ("unexpectedEndOfText", 1, 10));
    assert_eq!(
        syntax_error("?- hasAxe hasLog."),
        ("unexpectedToken", 1, 11)
    );
    assert_eq!(syntax_error("?- ,hasAxe."), ("unexpectedToken", 1, 4));
    assert_eq!(syntax_error("?- hasAxe,."), ("unexpectedToken", 1, 11));
    // A number begins a comparison, so the error is where its sign should be.
    assert_eq!(syntax_error("?- 42."), ("unexpectedToken", 1, 6));
    assert_eq!(syntax_error("?-"), ("unexpectedEndOfText", 1, 3));
    assert_eq!(syntax_error("?- hasAxe()."), ("emptyArguments", 1, 11));
    // An identifier not followed by `?-` starts a fact.
    assert_eq!(syntax_error("warm hasAxe."), ("unexpectedToken", 1, 6));
}

// --- Several goals must all be named ------------------------------------------------------------

#[test]
fn one_anonymous_goal_loads() {
    assert!(load("mature(oak3).\n?- mature(?x).").is_ok());
}

#[test]
fn an_unnamed_goal_among_several_is_rejected_at_its_query_token() {
    assert_eq!(
        semantic_errors("warm ?- hasFirewood.\n?- hasAxe."),
        [("unnamedGoal", 2, 1)]
    );
    assert_eq!(
        semantic_errors("?- hasFirewood.\n  ?- hasAxe."),
        [("unnamedGoal", 1, 1), ("unnamedGoal", 2, 3)]
    );
}

#[test]
fn a_repeated_goal_name_is_rejected_at_the_later_name() {
    assert_eq!(
        semantic_errors("warm ?- hasFirewood.\nwarm ?- hasAxe."),
        [("duplicateGoalName", 2, 1)]
    );
    assert_eq!(
        semantic_errors("warm ?- a.\nwarm ?- b.\n warm ?- c."),
        [("duplicateGoalName", 2, 1), ("duplicateGoalName", 3, 2)]
    );
}

#[test]
fn no_goals_is_valid() {
    let document = document("axeAvailable.\noperator GetAxe needs axeAvailable adds hasAxe.");
    assert_eq!(document.goals().len(), 0);
}

// --- Reserved words and reserved syntax are rejected -------------------------------------------

#[test]
fn a_reserved_word_as_a_functor_is_rejected_at_the_word() {
    assert_eq!(syntax_error("cost(axe, 5)."), ("reservedWord", 1, 1));
    assert_eq!(syntax_error("true."), ("reservedWord", 1, 1));
    assert_eq!(syntax_error("?- needs."), ("reservedWord", 1, 4));
    assert_eq!(
        syntax_error("operator A adds drops(x)."),
        ("reservedWord", 1, 17)
    );
}

#[test]
fn a_reserved_word_as_a_goal_name_or_operator_name_is_rejected() {
    assert_eq!(syntax_error("adds ?- x."), ("reservedWord", 1, 1));
    assert_eq!(syntax_error("operator false."), ("reservedWord", 1, 10));
}

#[test]
fn a_reserved_word_as_an_argument_is_rejected_unless_true_or_false() {
    assert_eq!(syntax_error("label(item, cost)."), ("reservedWord", 1, 13));
    assert_eq!(syntax_error("label(operator)."), ("reservedWord", 1, 7));
    assert!(load("flag(true, false).").is_ok());
}

#[test]
fn a_reserved_word_as_a_variable_name_is_rejected_at_the_question_mark() {
    assert_eq!(syntax_error("?- at(?cost)."), ("reservedWord", 1, 7));
    assert_eq!(
        syntax_error("operator A(?true) needs p(?true)."),
        ("reservedWord", 1, 12)
    );
    // Raised when the variable is read, not by the parser deciding it does not belong.
    assert_eq!(syntax_error("mature(oak3 ?cost)."), ("reservedWord", 1, 13));
}

#[test]
fn a_reserved_word_as_a_quoted_string_is_a_string() {
    let document = document("label(item, \"cost\").");
    let fact = document.state().facts().next().unwrap().clone();
    assert_eq!(
        fact.args(),
        [
            Constant::str("item").unwrap(),
            Constant::str("cost").unwrap()
        ]
    );
}

#[test]
fn reserved_words_are_case_sensitive() {
    let document = document("Cost(axe).\ncosts(axe).\noperator Operator.");
    assert_eq!(document.state().len(), 2);
    assert_eq!(document.schemas().schemas()[0].name(), "Operator");
}

#[test]
fn rule_syntax_is_rejected_at_the_colon() {
    assert_eq!(
        syntax_error("canChop(?t) :- mature(?t), hasAxe."),
        ("rulesNotSupported", 1, 13)
    );
    // Inside a string or a comment it means nothing.
    assert!(load("note(\":-\"). // :-").is_ok());
}

#[test]
fn a_clause_starting_with_a_section_word_is_reserved() {
    assert_eq!(syntax_error("needs x."), ("reservedWord", 1, 1));
}

// --- The first syntax error stops loading -------------------------------------------------------

#[test]
fn of_two_syntax_errors_only_the_first_is_reported() {
    assert_eq!(
        syntax_error("axeAvailable.\nmature(oak3 birch7).\nready.\nhasAxe.\n;\n"),
        ("unexpectedToken", 2, 13)
    );
}

#[test]
fn a_syntax_error_hides_semantic_errors() {
    assert_eq!(
        syntax_error(
            "operator Careless(?tree) needs mature(?tree) adds marked(?stray).\n?- a.\n?- b.\nmature(oak3).\n\n\n\n\n?- hasAxe()."
        ),
        ("emptyArguments", 9, 11)
    );
}

// --- Semantic errors are collected --------------------------------------------------------------

#[test]
fn several_semantic_errors_are_reported_together_and_sorted() {
    assert_eq!(
        semantic_errors(
            "?- hasFirewood.\nnamed ?- hasAxe.\noperator Careless(?tree, ?spare)\n    needs mature(?tree)\n    adds marked(?stray).\noperator Careless(?a, ?b) needs p(?a, ?b).\nnamed ?- ready.\n"
        ),
        [
            ("unnamedGoal", 1, 1),
            ("unbindableParameter", 3, 10),
            ("unboundEffectVariable", 3, 10),
            ("unusedParameter", 3, 10),
            ("duplicateSchemaSignature", 6, 10),
            ("duplicateGoalName", 7, 1),
        ]
    );
}

#[test]
fn an_unbound_effect_variable_is_reported_once_at_the_operator_name() {
    assert_eq!(
        semantic_errors(
            "operator Careless(?tree)\n    needs mature(?tree)\n    adds marked(?stray), marked(?other)."
        ),
        [("unboundEffectVariable", 1, 10)]
    );
}

#[test]
fn a_duplicate_signature_is_reported_at_each_later_clause() {
    assert_eq!(
        semantic_errors("operator Wait.\noperator Wait.\noperator Wait."),
        [
            ("duplicateSchemaSignature", 2, 10),
            ("duplicateSchemaSignature", 3, 10)
        ]
    );
    // The same name with a different parameter count is a legal overload.
    assert!(
        load("operator Chop(?t) needs mature(?t) adds log(?t).\noperator Chop needs a adds b.")
            .is_ok()
    );
}

#[test]
fn an_unused_parameter_is_also_unbindable() {
    assert_eq!(
        semantic_errors("operator Idle(?unused)\n    adds idle."),
        [("unbindableParameter", 1, 10), ("unusedParameter", 1, 10)]
    );
}

#[test]
fn a_delete_only_parameter_is_unbindable() {
    assert_eq!(
        semantic_errors(
            "operator Clean(?spot, ?dirt)\n    needs at(agent, ?spot)\n    adds clean(?spot)\n    drops dirty(?dirt)."
        ),
        [("unbindableParameter", 1, 10)]
    );
}

#[test]
fn every_semantic_kind_is_a_semantic_phase_kind() {
    for kind in [
        "unnamedGoal",
        "duplicateGoalName",
        "unboundEffectVariable",
        "duplicateSchemaSignature",
        "unusedParameter",
        "unbindableParameter",
    ] {
        assert_eq!(
            LoadErrorKind::from_name(kind).map(LoadErrorKind::phase),
            Some(LoadPhase::Semantic)
        );
    }
}

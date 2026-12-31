//! Loading operator clauses: the `domain-language` spec's "Operator clauses define operator
//! schemas" and "Operator costs are static numbers".

use planter_language::{Document, LoadPhase, load};
use planter_planner::{ActionCost, Cost, OperatorSchema};
use planter_unification::{Constant, Fact, Term, Variable};

fn document(text: &str) -> Document {
    load(text).unwrap_or_else(|errors| panic!("{text:?} failed to load: {errors}"))
}

/// The only operator schema in `text`.
fn only_schema(text: &str) -> OperatorSchema {
    let document = document(text);
    let schemas = document.schemas().schemas();
    assert_eq!(schemas.len(), 1, "{text:?}");
    schemas[0].clone()
}

fn syntax_error(text: &str) -> (&'static str, usize, usize) {
    let errors = match load(text) {
        Ok(document) => panic!("{text:?} loaded: {document:?}"),
        Err(errors) => errors,
    };
    assert_eq!(errors.phase(), LoadPhase::Syntax, "{errors}");
    assert_eq!(errors.errors().len(), 1, "{errors}");
    let error = &errors.errors()[0];
    (error.kind().name(), error.line(), error.column())
}

fn static_cost(schema: &OperatorSchema) -> f64 {
    match schema.cost() {
        ActionCost::Static(cost) => cost.value(),
        ActionCost::Computed(_) => panic!("a loaded operator has a host-computed cost"),
    }
}

fn var(name: &str) -> Term {
    Term::Variable(Variable::new(name).unwrap())
}

fn fact(functor: &str, args: impl IntoIterator<Item = Term>) -> Fact {
    Fact::new(functor, args).unwrap()
}

const FULL: &str = "operator ChopLog(?tree) cost 4 needs mature(?tree), hasAxe adds log(?tree), felled(?tree) drops mature(?tree).";

// --- Operator clauses define operator schemas --------------------------------------------------

#[test]
fn a_full_operator() {
    let schema = only_schema(FULL);
    assert_eq!(schema.name(), "ChopLog");
    assert_eq!(schema.parameters(), [Variable::new("tree").unwrap()]);
    assert_eq!(static_cost(&schema).to_bits(), 4.0_f64.to_bits());
    assert_eq!(
        schema.preconditions(),
        [fact("mature", [var("tree")]), fact("hasAxe", [])]
    );
    assert_eq!(
        schema.add_list(),
        [fact("log", [var("tree")]), fact("felled", [var("tree")])]
    );
    assert_eq!(schema.delete_list(), [fact("mature", [var("tree")])]);
}

#[test]
fn an_operator_without_parameters_or_sections() {
    let schema = only_schema("operator Wait.");
    assert_eq!(schema.name(), "Wait");
    let none: [Fact; 0] = [];
    assert_eq!(schema.parameters(), []);
    assert_eq!(schema.preconditions(), none);
    assert_eq!(schema.add_list(), none);
    assert_eq!(schema.delete_list(), none);
    assert_eq!(static_cost(&schema).to_bits(), 1.0_f64.to_bits());
}

#[test]
fn sections_in_another_order_load_to_the_same_schema() {
    let reordered = only_schema(
        "operator ChopLog(?tree) drops mature(?tree) adds log(?tree), felled(?tree) needs mature(?tree), hasAxe cost 4.",
    );
    let conventional = only_schema(FULL);
    assert_eq!(reordered, conventional);
    assert_eq!(
        static_cost(&reordered).to_bits(),
        static_cost(&conventional).to_bits()
    );
}

#[test]
fn a_repeated_section_is_rejected_at_the_second_word() {
    assert_eq!(
        syntax_error(
            "operator ChopLog(?tree)\n    needs mature(?tree)\n    adds log(?tree)\n    needs hasAxe."
        ),
        ("duplicateSection", 4, 5)
    );
    // Raised when the word is read, before its contents are parsed.
    assert_eq!(
        syntax_error("operator A cost 1 cost ;"),
        ("duplicateSection", 1, 19)
    );
}

#[test]
fn a_parameter_that_is_not_a_variable_is_rejected_at_that_token() {
    assert_eq!(
        syntax_error("operator Chop(oak3)."),
        ("parameterNotVariable", 1, 15)
    );
    assert_eq!(
        syntax_error("operator Chop(?x, 4)."),
        ("parameterNotVariable", 1, 19)
    );
    assert_eq!(
        syntax_error("operator Chop(\"oak3\")."),
        ("parameterNotVariable", 1, 15)
    );
    assert_eq!(
        syntax_error("operator Chop(true)."),
        ("parameterNotVariable", 1, 15)
    );
    assert_eq!(
        syntax_error("operator Chop(cost)."),
        ("parameterNotVariable", 1, 15)
    );
}

#[test]
fn parameter_list_punctuation() {
    assert_eq!(syntax_error("operator Chop()."), ("emptyArguments", 1, 15));
    assert_eq!(
        syntax_error("operator Chop(?x ?y)."),
        ("unexpectedToken", 1, 18)
    );
    assert_eq!(
        syntax_error("operator Chop(?x,)."),
        ("unexpectedToken", 1, 18)
    );
    assert_eq!(
        syntax_error("operator Chop(?x)(?y)."),
        ("unexpectedToken", 1, 18)
    );
    assert_eq!(
        syntax_error("operator Chop(?x"),
        ("unexpectedEndOfText", 1, 17)
    );
}

#[test]
fn operator_names_and_section_terms_follow_the_identifier_rules() {
    assert_eq!(syntax_error("operator cost."), ("reservedWord", 1, 10));
    assert_eq!(syntax_error("operator ?x."), ("unexpectedToken", 1, 10));
    assert_eq!(syntax_error("operator"), ("unexpectedEndOfText", 1, 9));
    assert_eq!(
        syntax_error("operator Chop needs cost."),
        ("reservedWord", 1, 21)
    );
    assert_eq!(
        syntax_error("operator Chop needs ."),
        ("unexpectedToken", 1, 21)
    );
    assert_eq!(
        syntax_error("operator Chop adds a,."),
        ("unexpectedToken", 1, 22)
    );
    assert_eq!(
        syntax_error("operator Chop rested."),
        ("unexpectedToken", 1, 15)
    );
    assert_eq!(
        syntax_error("operator Chop adds rested"),
        ("unexpectedEndOfText", 1, 26)
    );
}

#[test]
fn no_declarations_are_needed() {
    // `sharp` appears once, in one operator's `needs`, and nowhere else.
    let schema = only_schema("operator Chop needs sharp adds chopped.");
    assert_eq!(schema.preconditions(), [fact("sharp", [])]);
}

#[test]
fn constants_and_variables_mix_in_section_terms() {
    let schema = only_schema(
        r#"operator Walk(?to) needs at(agent, "camp", 3, 2.5, true) adds at(agent, ?to)."#,
    );
    assert_eq!(
        schema.preconditions()[0].args(),
        [
            Term::Constant(Constant::str("agent").unwrap()),
            Term::Constant(Constant::str("camp").unwrap()),
            Term::Constant(Constant::Long(3)),
            Term::Constant(Constant::double(2.5).unwrap()),
            Term::Constant(Constant::Bool(true)),
        ]
    );
}

// --- Operator costs are static numbers ----------------------------------------------------------

#[test]
fn the_default_cost_is_one() {
    let schema = only_schema("operator Rest adds rested.");
    assert_eq!(static_cost(&schema).to_bits(), 1.0_f64.to_bits());
}

#[test]
fn a_fractional_cost() {
    let schema = only_schema("operator Rest cost 2.5 adds rested.");
    assert_eq!(static_cost(&schema).to_bits(), 2.5_f64.to_bits());
}

#[test]
fn a_cost_before_the_terminating_period() {
    let document = document("operator Chop cost 4.operator Split cost 3.5.");
    let schemas = document.schemas().schemas();
    assert_eq!(schemas.len(), 2);
    assert_eq!(static_cost(&schemas[0]).to_bits(), 4.0_f64.to_bits());
    assert_eq!(static_cost(&schemas[1]).to_bits(), 3.5_f64.to_bits());
}

#[test]
fn an_integer_cost_becomes_the_double_of_the_same_value() {
    let schema = only_schema("operator Rest cost 7.");
    assert_eq!(static_cost(&schema).to_bits(), 7.0_f64.to_bits());
    // The integer 1E17 and the double 1E+17 are the same cost.
    let integer = only_schema("operator Rest cost 100000000000000000.");
    let double = only_schema("operator Rest cost 1E+17.");
    let evaluate = |schema: &OperatorSchema| {
        schema.cost().evaluate(
            &planter_planner::StepArguments::new([]),
            &planter_fact_store::State::empty(),
        )
    };
    assert_eq!(evaluate(&integer), Cost::new(1e17).unwrap());
    assert_eq!(evaluate(&integer), evaluate(&double));
    // Beyond 2^53 an integer cost becomes the nearest double.
    let large = only_schema("operator Rest cost 9007199254740993.");
    assert_eq!(
        static_cost(&large).to_bits(),
        9_007_199_254_740_992.0_f64.to_bits()
    );
}

#[test]
fn a_negative_cost_is_rejected_at_the_literal() {
    assert_eq!(
        syntax_error("operator Chop cost -1."),
        ("invalidCost", 1, 20)
    );
    assert_eq!(
        syntax_error("operator Chop cost -0.5."),
        ("invalidCost", 1, 20)
    );
}

#[test]
fn negative_zero_is_a_cost_of_zero() {
    for text in ["operator Rest cost -0.", "operator Rest cost -0.0."] {
        let schema = only_schema(text);
        assert_eq!(
            static_cost(&schema).to_bits(),
            0.0_f64.to_bits(),
            "{text:?}"
        );
    }
}

#[test]
fn a_cost_must_be_a_number() {
    assert_eq!(
        syntax_error("operator Chop cost x."),
        ("unexpectedToken", 1, 20)
    );
    assert_eq!(
        syntax_error("operator Chop cost \"4\"."),
        ("unexpectedToken", 1, 20)
    );
    assert_eq!(
        syntax_error("operator Chop cost"),
        ("unexpectedEndOfText", 1, 19)
    );
    assert_eq!(
        syntax_error("operator Chop cost 1E309."),
        ("numberOutOfRange", 1, 20)
    );
}

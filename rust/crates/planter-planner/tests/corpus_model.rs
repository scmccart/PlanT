//! Unit tests for the corpus term parser, DTO strictness, and scenario validation (Task 15).
//!
//! The `corpus` module tree lives under `tests/corpus/` so the Task 16 harness (a separate
//! `[[test]] harness = false` target) can `#[path = "corpus/mod.rs"] mod corpus;` and reuse the
//! exact same parser/model/validation code this file tests.

#[path = "corpus/mod.rs"]
mod corpus;

use std::path::Path;

use corpus::backward::settings;
use corpus::model::{Expectation, Refusal};
use corpus::terms::{parse_fact, parse_ground_fact};
use corpus::validate::load_scenario_str;
use planter_fact_store::State;
use planter_planner::{
    ActionCost, Cost, PlanningFailureKind, SchemaValidationErrorKind, StepArguments, StrategyName,
};
use planter_unification::{Constant, Fact, GroundFact, Term, Variable};

fn var(name: &str) -> Term {
    Term::Variable(Variable::new(name).unwrap())
}

fn str_const(value: &str) -> Term {
    Term::Constant(Constant::str(value).unwrap())
}

// ============================================================================
// Term parser: constant shapes
// ============================================================================

#[test]
fn parse_fact_identifier_argument_returns_string_constant() {
    let fact = parse_fact("f(abc)").unwrap();
    assert_eq!(fact, Fact::new("f", [str_const("abc")]).unwrap());
}

#[test]
fn parse_fact_integer_argument_returns_long_constant() {
    let fact = parse_fact("f(42)").unwrap();
    assert_eq!(
        fact,
        Fact::new("f", [Term::Constant(Constant::from(42_i64))]).unwrap()
    );
}

#[test]
fn parse_fact_decimal_argument_returns_double_constant() {
    let fact = parse_fact("f(4.5)").unwrap();
    assert_eq!(
        fact,
        Fact::new("f", [Term::Constant(Constant::double(4.5).unwrap())]).unwrap()
    );
}

#[test]
fn parse_fact_true_argument_returns_bool_constant_true() {
    let fact = parse_fact("f(true)").unwrap();
    assert_eq!(
        fact,
        Fact::new("f", [Term::Constant(Constant::from(true))]).unwrap()
    );
}

#[test]
fn parse_fact_false_argument_returns_bool_constant_false() {
    let fact = parse_fact("f(false)").unwrap();
    assert_eq!(
        fact,
        Fact::new("f", [Term::Constant(Constant::from(false))]).unwrap()
    );
}

#[test]
fn parse_fact_negative_integer_returns_negative_long_constant() {
    let fact = parse_fact("cost(-3)").unwrap();
    assert_eq!(
        fact,
        Fact::new("cost", [Term::Constant(Constant::from(-3_i64))]).unwrap()
    );
}

#[test]
fn parse_fact_negative_decimal_returns_negative_double_constant() {
    let fact = parse_fact("cost(-4.5)").unwrap();
    assert_eq!(
        fact,
        Fact::new("cost", [Term::Constant(Constant::double(-4.5).unwrap())]).unwrap()
    );
}

#[test]
fn parse_fact_multi_arg_returns_arguments_in_order() {
    let fact = parse_fact("at(agent, camp)").unwrap();
    assert_eq!(
        fact,
        Fact::new("at", [str_const("agent"), str_const("camp")]).unwrap()
    );
}

// ============================================================================
// Term parser: variables
// ============================================================================

#[test]
fn parse_fact_variable_argument_returns_variable() {
    let fact = parse_fact("mature(?tree)").unwrap();
    assert_eq!(fact, Fact::new("mature", [var("tree")]).unwrap());
}

#[test]
fn parse_fact_mixed_variable_and_constant_returns_both() {
    let fact = parse_fact("owns(?who, axe)").unwrap();
    assert_eq!(
        fact,
        Fact::new("owns", [var("who"), str_const("axe")]).unwrap()
    );
}

// ============================================================================
// Term parser: bare zero-arity functors, compounds
// ============================================================================

#[test]
fn parse_fact_bare_functor_returns_zero_arity_fact() {
    let fact = parse_fact("axeAvailable").unwrap();
    assert_eq!(fact, Fact::new("axeAvailable", []).unwrap());
}

#[test]
fn parse_fact_empty_parens_rejected_at_close_paren_position() {
    // The grammar requires at least one arg once "(" opens.
    let err = parse_fact("hasAxe()").unwrap_err();
    assert_eq!(err.input, "hasAxe()");
    assert_eq!(err.position, 7);
}

#[test]
fn parse_fact_nested_compound_rejected_at_inner_paren() {
    let err = parse_fact("f(g(x))").unwrap_err();
    assert_eq!(err.input, "f(g(x))");
    assert_eq!(err.position, 3);
    assert!(err.expected.to_lowercase().contains("flat"));
}

// ============================================================================
// Term parser: whitespace tolerance
// ============================================================================

#[test]
fn parse_fact_tolerates_whitespace_around_args_and_commas() {
    let fact = parse_fact("at( agent , camp )").unwrap();
    assert_eq!(
        fact,
        Fact::new("at", [str_const("agent"), str_const("camp")]).unwrap()
    );
}

// ============================================================================
// Term parser: malformed / unterminated input, position-carrying errors
// ============================================================================

#[test]
fn parse_fact_malformed_input_rejected_at_expected_position() {
    let cases: &[(&str, usize)] = &[
        ("", 0),
        ("f(", 2),
        ("f(a,)", 4),
        ("f a", 2),
        ("?", 0),
        ("f(a) extra", 5),
        ("f(@)", 2),
    ];

    for (input, expected_position) in cases {
        let err = parse_fact(input).unwrap_err();
        assert_eq!(err.input, *input, "input mismatch for {input:?}");
        assert_eq!(
            err.position, *expected_position,
            "position mismatch for {input:?}"
        );
    }
}

// ============================================================================
// Term parser: ground facts
// ============================================================================

#[test]
fn parse_ground_fact_all_constants_returns_ground_fact() {
    let ground = parse_ground_fact("at(agent, camp)").unwrap();
    assert_eq!(ground.functor(), "at");
    assert_eq!(
        ground.args(),
        &[
            Constant::str("agent").unwrap(),
            Constant::str("camp").unwrap()
        ]
    );
}

#[test]
fn parse_ground_fact_zero_arity_returns_ground_fact() {
    let ground = parse_ground_fact("axeAvailable").unwrap();
    assert_eq!(ground.functor(), "axeAvailable");
    assert_eq!(ground.args(), []);
}

#[test]
fn parse_ground_fact_contains_variable_rejected_at_variable_position() {
    let err = parse_ground_fact("mature(?tree)").unwrap_err();
    assert_eq!(err.input, "mature(?tree)");
    assert_eq!(err.position, 7);
    assert!(err.expected.contains("?tree"));
}

// ============================================================================
// DTO strictness: unknown fields, wrong case, wrong types
// ============================================================================

#[test]
fn dto_unknown_top_level_property_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "alreadySatisfied" },
      "notAField": true
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("malformed json"));
}

#[test]
fn dto_unknown_nested_property_in_expect_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "plan", "step": ["GetAxe"] }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("malformed json"));
}

#[test]
fn dto_wrong_case_property_rejected() {
    // Case-sensitive camelCase: "Name" (capitalized) is an unknown field, not an alias for "name".
    let json = r#"
    {
      "Name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("malformed json"));
}

#[test]
fn dto_wrong_type_for_cost_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [ { "name": "Foo", "add": ["done"], "cost": "expensive" } ],
      "goal": [],
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("malformed json"));
}

#[test]
fn malformed_json_syntax_rejected() {
    let json = r#"{ "name": "t", "facts": [""#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("malformed json"));
}

// ============================================================================
// Scenario validation: name rules
// ============================================================================

fn minimal_scenario(expect_kind: &str, name: &str) -> String {
    format!(
        r#"{{
          "name": "{name}",
          "facts": [],
          "schemas": [],
          "goal": [],
          "options": {{ "strategy": "backward" }},
          "expect": {{ "kind": "{expect_kind}" }}
        }}"#
    )
}

#[test]
fn scenario_missing_name_rejected() {
    let json = r#"
    {
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("name"));
}

#[test]
fn scenario_name_not_matching_filename_rejected() {
    let json = minimal_scenario("alreadySatisfied", "wrong-name");

    let err = load_scenario_str("expected-name.json", "expected-name", &json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("does not match"));
}

// ============================================================================
// Scenario validation: bad term strings (facts, goal), groundness
// ============================================================================

#[test]
fn scenario_non_ground_fact_in_facts_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": ["mature(?tree)"],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("?tree"));
}

#[test]
fn scenario_malformed_term_in_facts_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": ["f(g(x))"],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("fact"));
}

#[test]
fn scenario_malformed_term_in_goal_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": ["f("],
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("goal"));
}

#[test]
fn scenario_non_ground_step_in_expect_steps_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "plan", "steps": ["ChopLog(?tree)"] }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("expect.steps"));
}

// ============================================================================
// Scenario validation: schema shape
// ============================================================================

#[test]
fn scenario_schema_missing_name_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [ { "preconditions": ["axeAvailable"], "add": ["hasAxe"] } ],
      "goal": [],
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("name"));
}

#[test]
fn scenario_schema_parameter_not_variable_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [ { "name": "Foo", "parameters": ["tree"], "preconditions": [], "add": ["done"] } ],
      "goal": [],
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("must be a '?variable'"));
}

#[test]
fn scenario_schema_negative_cost_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [ { "name": "Foo", "preconditions": [], "add": ["done"], "cost": -1 } ],
      "goal": [],
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("cost"));
}

// ============================================================================
// Scenario validation: schema cost function registry
// ============================================================================

/// Builds a scenario whose single schema `Foo(?t)` has a cost object with the fields
/// `cost_object_body`, so the negative cases below can each change exactly one of them.
fn scenario_with_cost_object(cost_object_body: &str) -> String {
    format!(
        r#"{{
          "name": "t",
          "facts": [],
          "schemas": [ {{ "name": "Foo", "parameters": ["?t"], "preconditions": ["want(?t)"],
            "add": ["done"], "cost": {{ {cost_object_body} }} }} ],
          "goal": ["done", "other(?g)"],
          "options": {{ "strategy": "backward" }},
          "expect": {{ "kind": "alreadySatisfied" }}
        }}"#
    )
}

/// The detail of the error that `cost_object_body` causes.
fn cost_object_error(cost_object_body: &str) -> String {
    let json = scenario_with_cost_object(cost_object_body);
    load_scenario_str("t.json", "t", &json)
        .expect_err(cost_object_body)
        .detail
}

/// What the cost function of `cost_object_body` charges for each of `arguments`.
fn charges<const N: usize>(cost_object_body: &str, arguments: [Option<Constant>; N]) -> [f64; N] {
    let json = scenario_with_cost_object(cost_object_body);
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    let cost = scenario.schemas[0].cost();
    let ActionCost::Computed(compute) = cost else {
        panic!("expected ActionCost::Computed, got {cost:?}");
    };
    arguments.map(|value| {
        let arguments = StepArguments::new([(Variable::new("t").unwrap(), value)]);
        compute(&arguments, &State::empty()).value()
    })
}

/// Builds a single-schema scenario whose schema object carries the raw JSON fragment
/// `schema_extra` (e.g. `, "cost": null`), for pinning explicit-`null` handling.
fn scenario_with_schema_extra(schema_extra: &str) -> String {
    format!(
        r#"{{
          "name": "t",
          "schemas": [ {{ "name": "Foo", "add": ["done"] {schema_extra} }} ],
          "goal": ["done"],
          "options": {{ "strategy": "backward" }},
          "expect": {{ "kind": "plan", "length": 1 }}
        }}"#
    )
}

#[test]
fn scenario_explicit_null_cost_loads_with_default_cost() {
    let json = scenario_with_schema_extra(r#", "cost": null"#);

    let scenario = load_scenario_str("t.json", "t", &json).unwrap();

    let ActionCost::Static(cost) = scenario.schemas[0].cost() else {
        panic!("expected the default static cost");
    };
    assert_eq!(*cost, Cost::new(1.0).unwrap());
}

#[test]
fn scenario_explicit_null_delete_loads_as_empty() {
    let json = scenario_with_schema_extra(r#", "delete": null"#);

    let scenario = load_scenario_str("t.json", "t", &json).unwrap();

    assert_eq!(scenario.schemas[0].delete_list(), [] as [Fact; 0]);
}

#[test]
fn argument_known_charges_by_whether_the_argument_is_known() {
    let oak = Constant::str("oak3").unwrap();
    assert_eq!(
        charges(
            r#""fn": "argumentKnown", "parameter": "?t", "unknown": 1, "known": 5"#,
            [None, Some(oak)],
        ),
        [1.0, 5.0]
    );
}

#[test]
fn argument_price_charges_the_listed_price_and_otherwise_the_other_one() {
    let body = r#""fn": "argumentPrice", "parameter": "?t",
        "prices": [["oak", 2], ["3", 4.5], ["true", 0]], "otherwise": 9"#;
    let oak = Constant::str("oak").unwrap();
    let elm = Constant::str("elm").unwrap();
    assert_eq!(
        charges(
            body,
            [
                None,
                Some(oak),
                Some(Constant::from(3)),
                Some(Constant::from(true)),
                Some(elm),
            ],
        ),
        [9.0, 2.0, 4.5, 0.0, 9.0]
    );
}

#[test]
fn a_cost_function_reads_only_its_own_schemas_parameters() {
    // `?g` is a variable of the goal, which is no longer enough.
    for name in ["?g", "?gg"] {
        for rest in [
            r#""fn": "argumentKnown", "unknown": 1, "known": 5"#,
            r#""fn": "argumentPrice", "prices": [], "otherwise": 5"#,
        ] {
            let detail = cost_object_error(&format!(r#"{rest}, "parameter": "{name}""#));
            assert!(detail.contains(&format!("'{name}'")), "{detail}");
            assert!(detail.contains("schema's parameters"), "{detail}");
        }
    }
}

#[test]
fn an_unknown_cost_function_is_rejected_naming_the_offending_value() {
    for name in ["boundParameterCount", "goalVariableBound"] {
        let detail = cost_object_error(&format!(
            r#""fn": "{name}", "parameter": "?t", "unknown": 1, "known": 5"#
        ));
        assert!(detail.contains("unknown cost function"), "{detail}");
        assert!(detail.contains(name), "{detail}");
    }
}

#[test]
fn scenario_cost_object_extra_property_rejected() {
    let detail = cost_object_error(
        r#""fn": "argumentKnown", "parameter": "?t", "unknown": 1, "known": 5, "extra": true"#,
    );
    assert!(detail.to_lowercase().contains("malformed json"));
}

#[test]
fn a_field_of_the_other_cost_function_is_rejected() {
    let known = r#""fn": "argumentKnown", "parameter": "?t", "unknown": 1, "known": 5"#;
    let price = r#""fn": "argumentPrice", "parameter": "?t", "prices": [], "otherwise": 5"#;
    for (body, field, extra) in [
        (known, "prices", "[]"),
        (known, "otherwise", "1"),
        (price, "unknown", "1"),
        (price, "known", "1"),
    ] {
        let detail = cost_object_error(&format!(r#"{body}, "{field}": {extra}"#));
        assert!(
            detail.contains(&format!("'{field}' is not a field of")),
            "{detail}"
        );
    }
}

#[test]
fn a_price_list_that_is_not_constants_each_listed_once_is_rejected() {
    for (prices, expected) in [
        (r#"["oak", 1], ["oak", 1]"#, "lists 'oak' twice"),
        (r#"["?t", 1]"#, "must be a constant"),
        (r#"["a, b", 1]"#, "must be one term"),
        (r#"["f(a)", 1]"#, "not a valid term"),
        (r#"["oak", -1]"#, "'prices' cost -1 is invalid"),
        (r#"["oak"]"#, "malformed JSON"),
        (r#"["oak", 1, 2]"#, "malformed JSON"),
    ] {
        let detail = cost_object_error(&format!(
            r#""fn": "argumentPrice", "parameter": "?t", "prices": [{prices}], "otherwise": 5"#
        ));
        assert!(detail.contains(expected), "{prices}: {detail}");
    }
}

/// Builds a scenario whose single schema's `cost` is the raw JSON `cost_json`, for shapes that are
/// neither a number nor an object.
fn scenario_with_raw_cost(cost_json: &str) -> String {
    format!(
        r#"{{
          "name": "t",
          "facts": [],
          "schemas": [ {{ "name": "Foo", "preconditions": [], "add": ["done"],
            "cost": {cost_json} }} ],
          "goal": [],
          "expect": {{ "kind": "alreadySatisfied" }}
        }}"#
    )
}

#[test]
fn scenario_cost_array_rejected_even_when_shaped_like_a_cost_function() {
    let json = scenario_with_raw_cost(r#"["argumentKnown", "?t", 1, 5]"#);

    let err = load_scenario_str("t.json", "t", &json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("malformed json"));
    assert!(err.detail.contains("cost"));
}

// Duplicate properties are rejected, never last-wins; the .NET loader pins the same
// (`Parse_CostObjectDuplicateProperty_Throws`, `Parse_DuplicateTopLevelProperty_Throws`).
#[test]
fn scenario_cost_object_duplicate_property_rejected() {
    let json = scenario_with_raw_cost(
        r#"{ "fn": "argumentKnown", "fn": "other", "parameter": "?t", "unknown": 1, "known": 5 }"#,
    );

    let err = load_scenario_str("t.json", "t", &json).unwrap_err();
    assert!(
        err.detail.contains("duplicate field `fn`"),
        "{}",
        err.detail
    );
}

#[test]
fn scenario_duplicate_top_level_property_rejected() {
    let json = r#"{ "name": "t", "facts": [], "facts": ["done"], "schemas": [], "goal": [],
        "expect": { "kind": "alreadySatisfied" } }"#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(
        err.detail.contains("duplicate field `facts`"),
        "{}",
        err.detail
    );
}

#[test]
fn scenario_cost_string_rejected() {
    let json = scenario_with_raw_cost(r#""5""#);

    let err = load_scenario_str("t.json", "t", &json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("malformed json"));
    assert!(err.detail.contains("cost"));
}

#[test]
fn scenario_cost_bool_rejected() {
    let json = scenario_with_raw_cost("true");

    let err = load_scenario_str("t.json", "t", &json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("malformed json"));
    assert!(err.detail.contains("cost"));
}

#[test]
fn a_missing_cost_function_field_is_rejected_naming_it() {
    for (body, field) in [
        (r#""parameter": "?t", "unknown": 1, "known": 5"#, "fn"),
        (
            r#""fn": "argumentKnown", "unknown": 1, "known": 5"#,
            "parameter",
        ),
        (
            r#""fn": "argumentKnown", "parameter": "?t", "known": 5"#,
            "unknown",
        ),
        (
            r#""fn": "argumentKnown", "parameter": "?t", "unknown": 1"#,
            "known",
        ),
        (
            r#""fn": "argumentPrice", "prices": [], "otherwise": 5"#,
            "parameter",
        ),
        (
            r#""fn": "argumentPrice", "parameter": "?t", "otherwise": 5"#,
            "prices",
        ),
        (
            r#""fn": "argumentPrice", "parameter": "?t", "prices": []"#,
            "otherwise",
        ),
    ] {
        let detail = cost_object_error(body);
        assert!(
            detail.contains(&format!("'{field}' is required")),
            "{detail}"
        );
    }
}

#[test]
fn a_cost_function_parameter_that_is_not_a_variable_token_is_rejected() {
    let detail =
        cost_object_error(r#""fn": "argumentKnown", "parameter": "t", "unknown": 1, "known": 5"#);
    assert!(detail.contains("'?variable'"), "{detail}");
}

#[test]
fn a_negative_cost_in_a_cost_function_is_rejected_naming_its_field() {
    for (body, field) in [
        (
            r#""fn": "argumentKnown", "parameter": "?t", "unknown": -1, "known": 5"#,
            "unknown",
        ),
        (
            r#""fn": "argumentKnown", "parameter": "?t", "unknown": 1, "known": -1"#,
            "known",
        ),
        (
            r#""fn": "argumentPrice", "parameter": "?t", "prices": [], "otherwise": -1"#,
            "otherwise",
        ),
    ] {
        let detail = cost_object_error(body);
        assert!(
            detail.contains(&format!("'{field}' cost -1 is invalid")),
            "{detail}"
        );
    }
}

#[test]
fn scenario_cost_object_non_finite_bound_rejected() {
    // 1e400 overflows f64 to infinity. serde_json itself rejects an out-of-range JSON number
    // before validation ever runs, so this is caught one layer up from `Cost::new` — still a
    // loud, non-silent failure, which is what "malformed files always fail" requires.
    let json = scenario_with_cost_object(
        r#""fn": "argumentKnown", "parameter": "?t", "unknown": 1, "known": 1e400"#,
    );

    let err = load_scenario_str("t.json", "t", &json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("malformed json"));
    assert!(err.detail.to_lowercase().contains("out of range"));
}

#[test]
fn scenario_numeric_cost_still_parses_as_static_unchanged() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [ { "name": "Foo", "preconditions": [], "add": ["done"], "cost": 3 } ],
      "goal": [],
      "options": { "strategy": "backward" },
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let scenario = load_scenario_str("t.json", "t", json).unwrap();

    let ActionCost::Static(cost) = scenario.schemas[0].cost() else {
        panic!(
            "expected ActionCost::Static, got {:?}",
            scenario.schemas[0].cost()
        );
    };
    assert_eq!(*cost, Cost::new(3.0).unwrap());
}

// ============================================================================
// Scenario validation: expectation shape
// ============================================================================

#[test]
fn scenario_unknown_expectation_kind_rejected() {
    let json = minimal_scenario("somethingElse", "t");

    let err = load_scenario_str("t.json", "t", &json).unwrap_err();
    assert!(
        err.detail
            .to_lowercase()
            .contains("unknown expectation kind")
    );
}

#[test]
fn scenario_plan_expectation_with_no_fields_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "plan" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(
        err.detail
            .to_lowercase()
            .contains("requires at least one of")
    );
}

#[test]
fn scenario_failure_expectation_missing_failure_kind_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "failure" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("failureKind"));
}

#[test]
fn scenario_failure_expectation_unknown_failure_kind_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "failure", "failureKind": "cancelled" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("unknown failurekind"));
}

#[test]
fn scenario_failure_expectation_ungrounded_schema_and_symbol_parsed_when_present() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "options": { "strategy": "backward" },
      "expect": {
        "kind": "failure",
        "failureKind": "ungroundPlanStep",
        "ungroundedSchema": "Explore",
        "ungroundedSymbol": "?to"
      }
    }
    "#;

    let scenario = load_scenario_str("t.json", "t", json).unwrap();

    match scenario.expectation {
        Expectation::Failure {
            failure_kind,
            ungrounded_schema,
            ungrounded_symbol,
            ..
        } => {
            assert_eq!(failure_kind, PlanningFailureKind::UngroundPlanStep);
            assert_eq!(ungrounded_schema.as_deref(), Some("Explore"));
            assert_eq!(ungrounded_symbol.as_deref(), Some("?to"));
        }
        other => panic!("expected Expectation::Failure, got {other:?}"),
    }
}

#[test]
fn scenario_failure_expectation_ungrounded_fields_absent_yield_no_assertion() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "options": { "strategy": "backward" },
      "expect": { "kind": "failure", "failureKind": "ungroundPlanStep" }
    }
    "#;

    let scenario = load_scenario_str("t.json", "t", json).unwrap();

    match scenario.expectation {
        Expectation::Failure {
            failure_kind,
            ungrounded_schema,
            ungrounded_symbol,
            ..
        } => {
            assert_eq!(failure_kind, PlanningFailureKind::UngroundPlanStep);
            assert_eq!(ungrounded_schema, None);
            assert_eq!(ungrounded_symbol, None);
        }
        other => panic!("expected Expectation::Failure, got {other:?}"),
    }
}

#[test]
fn scenario_failure_expectation_ungrounded_schema_with_mismatched_failure_kind_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": {
        "kind": "failure",
        "failureKind": "searchExhausted",
        "ungroundedSchema": "Explore"
      }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("ungroundedSchema"));
}

#[test]
fn scenario_failure_expectation_ungrounded_symbol_with_mismatched_failure_kind_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": {
        "kind": "failure",
        "failureKind": "iterationLimitReached",
        "ungroundedSymbol": "?to"
      }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("ungroundedSymbol"));
}

#[test]
fn scenario_schema_rejection_missing_error_kinds_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "schemaRejection" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("errorKinds"));
}

#[test]
fn scenario_schema_rejection_empty_error_kinds_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "schemaRejection", "errorKinds": [] }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("errorKinds"));
}

#[test]
fn scenario_schema_rejection_unknown_error_kind_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "schemaRejection", "errorKinds": ["totallyMadeUp"] }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.to_lowercase().contains("unknown errorkind"));
}

// ============================================================================
// Positive: full scenario mapping
// ============================================================================

#[test]
fn scenario_full_example_maps_facts_schemas_goal_options_and_expectation() {
    let json = r#"
    {
      "name": "full-example",
      "description": "The planner design's worked trace.",
      "facts": ["mature(oak3)", "mature(birch7)", "axeAvailable"],
      "schemas": [
        { "name": "GetAxe", "preconditions": ["axeAvailable"], "add": ["hasAxe"], "cost": 2 },
        { "name": "ChopLog", "parameters": ["?tree"],
          "preconditions": ["mature(?tree)", "hasAxe"],
          "add": ["log(?tree)", "felled(?tree)"], "delete": ["mature(?tree)"], "cost": 4 },
        { "name": "MakeFirewood", "parameters": ["?log"],
          "preconditions": ["log(?log)"], "add": ["hasFirewood"], "cost": 1 }
      ],
      "goal": ["hasFirewood"],
      "options": { "strategy": "backward", "maxIterations": 10000 },
      "expect": { "kind": "plan", "steps": ["GetAxe", "ChopLog(oak3)", "MakeFirewood(oak3)"], "totalCost": 7 }
    }
    "#;

    let scenario = load_scenario_str("full-example.json", "full-example", json).unwrap();

    assert_eq!(scenario.name, "full-example");
    assert_eq!(
        scenario.description.as_deref(),
        Some("The planner design's worked trace.")
    );

    assert_eq!(scenario.initial_state.len(), 3);
    assert!(
        scenario
            .initial_state
            .contains(&GroundFact::new("mature", [Constant::str("oak3").unwrap()]).unwrap())
    );
    assert!(
        scenario
            .initial_state
            .contains(&GroundFact::new("axeAvailable", []).unwrap())
    );

    assert_eq!(scenario.schemas.len(), 3);
    let get_axe = &scenario.schemas[0];
    assert_eq!(get_axe.name(), "GetAxe");
    match get_axe.cost() {
        ActionCost::Static(cost) => assert_eq!(*cost, Cost::new(2.0).unwrap()),
        ActionCost::Computed(_) => panic!("expected Static"),
    }

    let chop_log = &scenario.schemas[1];
    assert_eq!(chop_log.name(), "ChopLog");
    assert_eq!(chop_log.parameters(), [Variable::new("tree").unwrap()]);
    match chop_log.cost() {
        ActionCost::Static(cost) => assert_eq!(*cost, Cost::new(4.0).unwrap()),
        ActionCost::Computed(_) => panic!("expected Static"),
    }

    assert_eq!(
        scenario.goal.conditions(),
        [Fact::new("hasFirewood", []).unwrap()]
    );

    assert_eq!(scenario.options.max_iterations(), Some(10_000));
    assert_eq!(scenario.options.timeout(), None);
    assert_eq!(scenario.options.max_plan_length(), None);

    match scenario.expectation {
        Expectation::Plan {
            steps,
            length,
            total_cost,
            max_total_cost,
            nodes_expanded: _,
        } => {
            let steps = steps.expect("expected steps to be present");
            assert_eq!(
                steps,
                vec![
                    GroundFact::new("GetAxe", []).unwrap(),
                    GroundFact::new("ChopLog", [Constant::str("oak3").unwrap()]).unwrap(),
                    GroundFact::new("MakeFirewood", [Constant::str("oak3").unwrap()]).unwrap(),
                ]
            );
            assert_eq!(total_cost, Some(Cost::new(7.0).unwrap()));
            assert_eq!(length, None);
            assert_eq!(max_total_cost, None);
        }
        other => panic!("expected Expectation::Plan, got {other:?}"),
    }
}

#[test]
fn scenario_no_options_uses_library_defaults() {
    let json = minimal_scenario("alreadySatisfied", "t");
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();

    let defaults = planter_planner::PlannerOptions::default();
    assert_eq!(scenario.options.max_iterations(), defaults.max_iterations());
    assert_eq!(scenario.options.timeout(), defaults.timeout());
    assert_eq!(
        scenario.options.max_plan_length(),
        defaults.max_plan_length()
    );
}

#[test]
fn scenario_partial_options_defaults_omitted_fields() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "options": { "strategy": "backward", "timeoutMs": 500 },
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let scenario = load_scenario_str("t.json", "t", json).unwrap();

    assert_eq!(
        scenario.options.timeout(),
        Some(std::time::Duration::from_millis(500))
    );
    assert_eq!(
        scenario.options.max_iterations(),
        planter_planner::PlannerOptions::default().max_iterations()
    );
    assert_eq!(scenario.options.max_plan_length(), None);
}

// ============================================================================
// Scenario validation: negative option/length fields always fail (never clamp to 0)
// ============================================================================

#[test]
fn scenario_negative_max_iterations_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "options": { "maxIterations": -5 },
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("options.maxIterations"));
    assert!(err.detail.contains("-5"));
    assert!(err.detail.to_lowercase().contains("non-negative"));
}

#[test]
fn scenario_negative_timeout_ms_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "options": { "timeoutMs": -100 },
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("options.timeoutMs"));
    assert!(err.detail.contains("-100"));
    assert!(err.detail.to_lowercase().contains("non-negative"));
}

#[test]
fn scenario_negative_max_plan_length_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "options": { "maxPlanLength": -3 },
      "expect": { "kind": "alreadySatisfied" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("options.maxPlanLength"));
    assert!(err.detail.contains("-3"));
    assert!(err.detail.to_lowercase().contains("non-negative"));
}

#[test]
fn scenario_negative_expect_length_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "plan", "length": -1 }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("expect.length"));
    assert!(err.detail.contains("-1"));
    assert!(err.detail.to_lowercase().contains("non-negative"));
}

#[test]
fn scenario_zero_valued_option_and_length_fields_are_accepted() {
    // 0 is a legal value for every one of these fields (e.g. maxIterations: 0 is a valid, if
    // useless, bound) — only negative values are rejected.
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "options": { "strategy": "backward", "maxIterations": 0, "timeoutMs": 0, "maxPlanLength": 0 },
      "expect": { "kind": "plan", "length": 0 }
    }
    "#;

    let scenario = load_scenario_str("t.json", "t", json).unwrap();

    assert_eq!(scenario.options.max_iterations(), Some(0));
    assert_eq!(
        scenario.options.timeout(),
        Some(std::time::Duration::from_millis(0))
    );
    assert_eq!(scenario.options.max_plan_length(), Some(0));

    match scenario.expectation {
        Expectation::Plan { length, .. } => assert_eq!(length, Some(0)),
        other => panic!("expected Expectation::Plan, got {other:?}"),
    }
}

// ============================================================================
// `maxNodesCreated` and `nodeLimitReached` (specs/scenario-corpus, "The format expresses the
// created-node limit")
// ============================================================================

fn scenario_with_options(options: &str) -> String {
    scenario_with_strategy("backward", options)
}

/// A scenario that names `strategy` and also sets the raw JSON fragment `options`.
fn scenario_with_strategy(strategy: &str, options: &str) -> String {
    let separator = if options.is_empty() { "" } else { ", " };
    scenario_with_raw_options(&format!(r#""strategy": "{strategy}"{separator}{options}"#))
}

fn scenario_with_raw_options(options: &str) -> String {
    format!(
        r#"{{
          "name": "t",
          "facts": [],
          "schemas": [],
          "goal": [],
          "options": {{ {options} }},
          "expect": {{ "kind": "alreadySatisfied" }}
        }}"#
    )
}

#[test]
fn scenario_option_honoured_max_nodes_created_243() {
    let json = scenario_with_options(r#""maxNodesCreated": 243"#);
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();

    assert_eq!(scenario.options.max_nodes_created(), Some(243));
    // Only that option moved.
    let defaults = planter_planner::PlannerOptions::default();
    assert_eq!(scenario.options.max_iterations(), defaults.max_iterations());
    assert_eq!(scenario.options.timeout(), defaults.timeout());
}

#[test]
fn scenario_option_omitted_max_nodes_created_uses_the_library_default() {
    let json = minimal_scenario("alreadySatisfied", "t");
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    assert_eq!(
        scenario.options.max_nodes_created(),
        planter_planner::PlannerOptions::default().max_nodes_created()
    );
    assert_eq!(scenario.options.max_nodes_created(), Some(200_000));

    // An options object that sets something else leaves the limit at its default too.
    let json = scenario_with_options(r#""maxIterations": 5"#);
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    assert_eq!(scenario.options.max_nodes_created(), Some(200_000));
}

#[test]
fn scenario_zero_max_nodes_created_is_accepted_as_a_limit_of_zero() {
    let json = scenario_with_options(r#""maxNodesCreated": 0"#);
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    assert_eq!(scenario.options.max_nodes_created(), Some(0));
}

#[test]
fn scenario_malformed_limit_rejected_loudly_negative_max_nodes_created() {
    let json = scenario_with_options(r#""maxNodesCreated": -1"#);

    let err = load_scenario_str("t.json", "t", &json).unwrap_err();
    assert!(err.detail.contains("options.maxNodesCreated"));
    assert!(err.detail.contains("-1"));
    assert!(err.detail.to_lowercase().contains("non-negative"));
}

#[test]
fn scenario_malformed_limit_rejected_loudly_fractional_max_nodes_created() {
    let json = scenario_with_options(r#""maxNodesCreated": 243.5"#);

    let result = load_scenario_str("t.json", "t", &json);
    assert!(
        result.is_err(),
        "expected a fractional maxNodesCreated to fail loading, got {result:?}"
    );
}

#[test]
fn scenario_malformed_limit_rejected_loudly_non_numeric_max_nodes_created() {
    for raw in [r#""many""#, "true"] {
        let json = scenario_with_options(&format!(r#""maxNodesCreated": {raw}"#));
        assert!(load_scenario_str("t.json", "t", &json).is_err(), "{raw}");
    }
}

#[test]
fn scenario_failure_kind_expected_node_limit_reached_loads() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "options": { "strategy": "backward", "maxNodesCreated": 243 },
      "expect": { "kind": "failure", "failureKind": "nodeLimitReached", "nodesExpanded": 1 }
    }
    "#;

    let scenario = load_scenario_str("t.json", "t", json).unwrap();
    match scenario.expectation {
        Expectation::Failure {
            failure_kind,
            nodes_expanded,
            ..
        } => {
            assert_eq!(failure_kind, PlanningFailureKind::NodeLimitReached);
            assert_eq!(nodes_expanded, Some(1));
        }
        other => panic!("expected Expectation::Failure, got {other:?}"),
    }
}

#[test]
fn scenario_node_limit_reached_with_a_ungrounded_field_is_rejected_like_any_other_kind() {
    // `ungroundedSymbol` is only meaningful with `ungroundPlanStep`.
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "failure", "failureKind": "nodeLimitReached", "ungroundedSymbol": "?to" }
    }
    "#;

    let err = load_scenario_str("t.json", "t", json).unwrap_err();
    assert!(err.detail.contains("ungroundedSymbol"));
}

#[test]
fn scenario_failure_kind_node_limit_spelled_differently_is_rejected() {
    for raw in ["NodeLimitReached", "nodeLimit", "nodesCreatedLimitReached"] {
        let json = format!(
            r#"{{
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": {{ "kind": "failure", "failureKind": "{raw}" }}
            }}"#
        );
        let err = load_scenario_str("t.json", "t", &json).unwrap_err();
        assert!(
            err.detail.to_lowercase().contains("unknown failurekind"),
            "{raw}: {err}"
        );
    }
}

// `maxSelectionRevisits` (specs/scenario-corpus, "The corpus can pin the selection-revisit bound").

#[test]
fn max_selection_revisits_is_honoured_and_defaults_to_the_library_default() {
    let json = scenario_with_options(r#""maxSelectionRevisits": 0"#);
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    assert_eq!(
        settings(&scenario.options).max_selection_revisits(),
        Some(0)
    );

    let json = scenario_with_options(r#""maxIterations": 5"#);
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    assert_eq!(
        settings(&scenario.options).max_selection_revisits(),
        planter_planner::BackwardSettings::default().max_selection_revisits()
    );
}

#[test]
fn a_max_selection_revisits_that_is_not_a_whole_number_of_zero_or_more_is_malformed() {
    let json = scenario_with_options(r#""maxSelectionRevisits": -1"#);
    let err = load_scenario_str("t.json", "t", &json).unwrap_err();
    assert!(err.detail.contains("options.maxSelectionRevisits"));

    for raw in ["1.5", r#""1""#] {
        let json = scenario_with_options(&format!(r#""maxSelectionRevisits": {raw}"#));
        assert!(load_scenario_str("t.json", "t", &json).is_err(), "{raw}");
    }
}

#[test]
fn a_trace_case_can_override_max_nodes_created() {
    // The search-trace fixtures take their options through the same function, with the scenario's
    // own options under them.
    let json = scenario_with_options(r#""maxNodesCreated": 243"#);
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    let dto: corpus::model::OptionsDto =
        serde_json::from_str(r#"{ "maxNodesCreated": 4 }"#).unwrap();

    let options =
        corpus::validate::apply_options("t", scenario.options.clone(), Some(dto)).unwrap();
    assert_eq!(options.max_nodes_created(), Some(4));

    let dto: corpus::model::OptionsDto =
        serde_json::from_str(r#"{ "maxNodesCreated": -4 }"#).unwrap();
    let err = corpus::validate::apply_options("t", scenario.options, Some(dto)).unwrap_err();
    assert!(err.to_string().contains("options.maxNodesCreated"), "{err}");
}

// ============================================================================
// Strategies (specs/scenario-corpus, "Every scenario names its strategy")
// ============================================================================

#[test]
fn a_scenario_plans_with_the_strategy_it_names() {
    for (name, expected) in [
        ("forward", StrategyName::Forward),
        ("forwardFast", StrategyName::ForwardFast),
        ("backward", StrategyName::Backward),
    ] {
        let json = scenario_with_strategy(name, "");
        let scenario = load_scenario_str("t.json", "t", &json).unwrap();
        assert_eq!(scenario.options.strategy().name(), expected);
    }
}

#[test]
fn a_scenario_that_plans_must_name_a_known_strategy() {
    for (options, expected) in [
        ("", "'options.strategy' is required"),
        (r#""strategy": null"#, "'options.strategy' is required"),
        (r#""maxIterations": 5"#, "'options.strategy' is required"),
        (r#""strategy": "Forward""#, "unknown strategy 'Forward'"),
        (r#""strategy": "sideways""#, "unknown strategy 'sideways'"),
        (r#""strategy": 1"#, "malformed JSON"),
    ] {
        let json = scenario_with_raw_options(options);
        let err = load_scenario_str("t.json", "t", &json).unwrap_err();
        assert!(err.detail.contains(expected), "{options}: {err}");
    }
}

#[test]
fn an_option_that_the_strategy_does_not_read_is_rejected_naming_both() {
    for (strategy, option, value) in [
        ("backward", "maxGroundSteps", "5"),
        ("forward", "maxSelectionRevisits", "5"),
        ("forward", "branchOverTiedConditions", "true"),
        ("forwardFast", "maxSelectionRevisits", "5"),
        ("forwardFast", "branchOverTiedConditions", "false"),
    ] {
        let json = scenario_with_strategy(strategy, &format!(r#""{option}": {value}"#));
        let err = load_scenario_str("t.json", "t", &json).unwrap_err();
        assert!(err.detail.contains(option), "{err}");
        assert!(err.detail.contains(&format!("'{strategy}'")), "{err}");
    }
}

#[test]
fn max_ground_steps_is_honoured_and_defaults_to_the_library_default() {
    let limit_of = |options: &str| {
        let json = scenario_with_strategy("forward", options);
        load_scenario_str("t.json", "t", &json).map(|scenario| scenario.options.max_ground_steps())
    };
    assert_eq!(limit_of(r#""maxGroundSteps": 0"#).unwrap(), Some(0));
    assert_eq!(limit_of(r#""maxGroundSteps": 7"#).unwrap(), Some(7));
    assert_eq!(limit_of("").unwrap(), Some(500_000));

    let err = limit_of(r#""maxGroundSteps": -1"#).unwrap_err();
    assert!(err.detail.contains("options.maxGroundSteps"), "{err}");
    assert!(limit_of(r#""maxGroundSteps": 1.5"#).is_err());
}

#[test]
fn a_trace_case_cannot_name_a_strategy() {
    let json = scenario_with_options("");
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    let dto: corpus::model::OptionsDto =
        serde_json::from_str(r#"{ "strategy": "backward" }"#).unwrap();
    let err = corpus::validate::apply_options("t", scenario.options, Some(dto)).unwrap_err();
    assert!(err.detail.contains("options.strategy"), "{err}");
}

/// A `forward` scenario that expects `failure_kind`, with the raw JSON fragment `extra` after it.
fn scenario_expecting_failure(failure_kind: &str, extra: &str) -> String {
    format!(
        r#"{{
          "name": "t",
          "options": {{ "strategy": "forward" }},
          "expect": {{ "kind": "failure", "failureKind": "{failure_kind}" {extra} }}
        }}"#
    )
}

#[test]
fn a_refusal_names_an_operator_a_parameter_or_the_goal() {
    let operator = "Teleport".to_string();
    for (fields, expected) in [
        (
            r#", "refusedOperator": "Teleport", "refusedParameter": "?to""#,
            Refusal::Parameter {
                operator: operator.clone(),
                parameter: "?to".to_string(),
            },
        ),
        (
            r#", "refusedOperator": "Teleport""#,
            Refusal::Numbers {
                operator: Some(operator.clone()),
            },
        ),
        (
            r#", "refusedGoal": true"#,
            Refusal::Numbers { operator: None },
        ),
    ] {
        let json = scenario_expecting_failure("strategyCannotHandleModel", fields);
        let scenario = load_scenario_str("t.json", "t", &json).unwrap();
        let Expectation::Failure { refusal, .. } = scenario.expectation else {
            panic!(
                "expected Expectation::Failure, got {:?}",
                scenario.expectation
            );
        };
        assert_eq!(refusal, Some(expected));
    }
}

#[test]
fn refusal_fields_that_are_missing_or_misplaced_are_rejected() {
    let operator = r#", "refusedOperator": "Teleport""#;
    let parameter = r#", "refusedParameter": "?to""#;
    let goal = r#", "refusedGoal": true"#;
    let both = format!("{operator}{parameter}");
    let operator_and_goal = format!("{operator}{goal}");
    let parameter_and_goal = format!("{parameter}{goal}");
    for (kind, extra) in [
        ("strategyCannotHandleModel", ""),
        ("strategyCannotHandleModel", parameter),
        ("strategyCannotHandleModel", operator_and_goal.as_str()),
        ("strategyCannotHandleModel", parameter_and_goal.as_str()),
        ("strategyCannotHandleModel", r#", "refusedGoal": false"#),
        ("searchExhausted", both.as_str()),
        ("searchExhausted", goal),
        ("groundStepLimitReached", operator),
    ] {
        let json = scenario_expecting_failure(kind, extra);
        let err = load_scenario_str("t.json", "t", &json).unwrap_err();
        assert!(
            err.detail.contains("refusedOperator"),
            "{kind}{extra}: {err}"
        );
    }
}

// --- comparisons and sums ---

/// A scenario with one operator, whose lists and the goal are given as JSON arrays.
fn numeric_scenario(preconditions: &str, add: &str, delete: &str, goal: &str) -> String {
    format!(
        r#"{{
          "name": "t",
          "facts": ["hp(goblin, 7)"],
          "schemas": [{{ "name": "Shoot", "parameters": ["?e"], "preconditions": {preconditions},
                         "add": {add}, "delete": {delete} }}],
          "goal": {goal},
          "options": {{ "strategy": "forward" }},
          "expect": {{ "kind": "failure", "failureKind": "searchExhausted" }}
        }}"#
    )
}

fn written(items: &[impl ToString]) -> Vec<String> {
    items.iter().map(ToString::to_string).collect()
}

#[test]
fn comparisons_and_sums_are_read_as_they_are_written() {
    let json = numeric_scenario(
        r#"["?a >= 1", "hp(?e, ?h)", "?h+2.5<?a - -1", "ammo(?a)"]"#,
        r#"["hp(?e, ?h - 3)", "ammo(?a-1)", "seen(?e, -3)", "log( ?a +1 , 2 - 3 -4 )"]"#,
        r#"["hp(?e, ?h)"]"#,
        r#"["?h <= -5", "hp(goblin, ?h)", " ?h>-9 "]"#,
    );
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();

    let shoot = &scenario.schemas[0];
    assert_eq!(written(shoot.preconditions()), ["hp(?e, ?h)", "ammo(?a)"]);
    assert_eq!(
        written(shoot.comparisons()),
        ["?a >= 1", "?h + 2.5 < ?a - -1"]
    );
    assert_eq!(
        written(shoot.add_list()),
        [
            "hp(?e, ?h - 3)",
            "ammo(?a - 1)",
            "seen(?e, -3)",
            "log(?a + 1, 2 - 3 - 4)"
        ]
    );
    assert_eq!(written(scenario.goal.conditions()), ["hp(goblin, ?h)"]);
    assert_eq!(
        written(scenario.goal.comparisons()),
        ["?h <= -5", "?h > -9"]
    );
}

#[test]
fn a_comparison_or_a_sum_in_the_wrong_place_is_rejected() {
    let needs = r#"["hp(?e, ?h)"]"#;
    for (preconditions, add, delete, goal, named) in [
        (r#"["hp(?e, ?h - 1)"]"#, "[]", "[]", "[]", "hp(?e, ?h - 1)"),
        (needs, r#"["?h > 1"]"#, "[]", "[]", "?h > 1"),
        (needs, r#"["hp(?e, ?h > 1)"]"#, "[]", "[]", "?h > 1"),
        (needs, "[]", r#"["hp(?e, ?h - 1)"]"#, "[]", "hp(?e, ?h - 1)"),
        (needs, "[]", r#"["?h > 1"]"#, "[]", "?h > 1"),
        (needs, "[]", "[]", r#"["hp(goblin, 7 - 1)"]"#, "7 - 1"),
        // Malformed.
        (needs, r#"["hp(?e, ?h - )"]"#, "[]", "[]", "?h - "),
        (needs, r#"["hp(?e, ?h - none)"]"#, "[]", "[]", "none"),
        (needs, r#"["hp(?e, none - 1)"]"#, "[]", "[]", "none - 1"),
        (r#"["?h"]"#, "[]", "[]", "[]", "?h"),
        (r#"["?h = 1"]"#, "[]", "[]", "[]", "?h = 1"),
        (r#"["?h > 1 > 0"]"#, "[]", "[]", "[]", "?h > 1 > 0"),
        (r#"["?h > none"]"#, "[]", "[]", "[]", "?h > none"),
        // Nothing gives the variable a value.
        (needs, "[]", "[]", r#"["hp(goblin, ?h)", "?x > 1"]"#, "?x"),
    ] {
        let json = numeric_scenario(preconditions, add, delete, goal);
        let err = load_scenario_str("t.json", "t", &json).unwrap_err();
        assert!(err.detail.contains(named), "{json}: {err}");
    }
    for json in [
        r#"{ "name": "t", "facts": ["hp(goblin, 10 - 3)"] }"#,
        r#"{ "name": "t", "limits": [{ "count": 1, "patterns": ["hp(?u, 1 + 1)"] }] }"#,
    ] {
        assert!(load_scenario_str("t.json", "t", json).is_err(), "{json}");
    }
}

#[test]
fn scenario_schema_rejection_expectation_multiple_kinds_returns_all_kinds_in_order() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "schemaRejection", "errorKinds": ["unboundEffectVariable", "unusedParameter"] }
    }
    "#;

    let scenario = load_scenario_str("t.json", "t", json).unwrap();

    match scenario.expectation {
        Expectation::SchemaRejection { error_kinds } => assert_eq!(
            error_kinds,
            vec![
                SchemaValidationErrorKind::UnboundEffectVariable,
                SchemaValidationErrorKind::UnusedParameter,
            ]
        ),
        other => panic!("expected Expectation::SchemaRejection, got {other:?}"),
    }
}

#[test]
fn scenario_failure_expectation_maps_every_known_failure_kind() {
    let cases = [
        ("searchExhausted", PlanningFailureKind::SearchExhausted),
        (
            "iterationLimitReached",
            PlanningFailureKind::IterationLimitReached,
        ),
        ("timeoutReached", PlanningFailureKind::TimeoutReached),
        ("ungroundPlanStep", PlanningFailureKind::UngroundPlanStep),
        (
            "groundStepLimitReached",
            PlanningFailureKind::GroundStepLimitReached,
        ),
    ];

    for (raw, expected) in cases {
        let json = scenario_expecting_failure(raw, "");

        let scenario = load_scenario_str("t.json", "t", &json).unwrap();
        match scenario.expectation {
            Expectation::Failure { failure_kind, .. } => assert_eq!(failure_kind, expected),
            other => panic!("expected Expectation::Failure, got {other:?}"),
        }
    }
}

// ============================================================================
// Limits
// ============================================================================

const ONE_PLACE: &str = r#"{ "count": 1, "patterns": ["at(robot, ?room)"] }"#;

fn with_limits(limits: &str, expect: &str) -> String {
    format!(
        r#"{{ "name": "t", "limits": [{limits}], "options": {{ "strategy": "backward" }},
              "expect": {{ {expect} }} }}"#
    )
}

fn limit_error(limits: &str, expect: &str) -> String {
    load_scenario_str("t.json", "t", &with_limits(limits, expect))
        .unwrap_err()
        .detail
}

#[test]
fn limits_are_read_with_their_key_and_patterns() {
    let json = with_limits(
        r#"{ "count": 2, "key": ["?item"], "patterns": ["in(?item, ?room)", "holding(?item)"] },
           { "count": 1, "key": null, "patterns": ["handEmpty"] }"#,
        r#""kind": "alreadySatisfied""#,
    );
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    let shown: Vec<_> = scenario.limits.iter().map(ToString::to_string).collect();
    assert_eq!(
        shown,
        [
            "limit 2 per ?item in(?item, ?room), holding(?item)",
            "limit 1 handEmpty"
        ]
    );
}

// Registration judges them, so that a scenario can expect the rejection.
#[test]
fn a_malformed_limit_loads_as_data() {
    let json = with_limits(
        r#"{ "count": 0 }"#,
        r#""kind": "schemaRejection", "errorKinds": ["limitCountOutOfRange", "limitWithoutPattern"]"#,
    );
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    let kinds: Vec<_> = scenario
        .register()
        .unwrap_err()
        .iter()
        .map(planter_planner::SchemaValidationError::kind)
        .collect();
    assert_eq!(
        kinds,
        [
            SchemaValidationErrorKind::LimitCountOutOfRange,
            SchemaValidationErrorKind::LimitWithoutPattern
        ]
    );
}

#[test]
fn a_limit_that_is_not_data_is_rejected() {
    for (limit, expected) in [
        ("null", "limit entry is null"),
        (r#"{ "patterns": ["a"] }"#, "missing its 'count'"),
        (r#"{ "count": -1, "patterns": ["a"] }"#, "not -1"),
        (
            r#"{ "count": 2147483648, "patterns": ["a"] }"#,
            "not 2147483648",
        ),
        (r#"{ "count": 1.5, "patterns": ["a"] }"#, "malformed JSON"),
        (r#"{ "count": 1, "pattern": ["a"] }"#, "malformed JSON"),
        (
            r#"{ "count": 1, "key": ["item"], "patterns": ["a"] }"#,
            "must be a '?variable'",
        ),
        (r#"{ "count": 1, "patterns": ["a("] }"#, "limit pattern"),
    ] {
        let detail = limit_error(limit, r#""kind": "alreadySatisfied""#);
        assert!(detail.contains(expected), "{limit}: {detail}");
    }
}

#[test]
fn a_broken_limit_expectation_keeps_its_positions() {
    let json = with_limits(
        ONE_PLACE,
        r#""kind": "failure", "failureKind": "limitBroken", "brokenLimit": 0, "brokenAtStep": 2"#,
    );
    let scenario = load_scenario_str("t.json", "t", &json).unwrap();
    assert!(matches!(
        scenario.expectation,
        Expectation::Failure {
            failure_kind: PlanningFailureKind::LimitBroken,
            broken_limit: Some(0),
            broken_at_step: Some(2),
            ..
        }
    ));
}

#[test]
fn a_broken_limit_expectation_out_of_place_is_rejected() {
    for (expect, expected) in [
        (r#""failureKind": "limitBroken""#, "is required"),
        (
            r#""failureKind": "limitBroken", "brokenLimit": 1"#,
            "not the position of a limit",
        ),
        (
            r#""failureKind": "limitBroken", "brokenLimit": -1"#,
            "non-negative",
        ),
        (
            r#""failureKind": "timeoutReached", "brokenLimit": 0"#,
            "'brokenLimit' is only meaningful",
        ),
        (
            r#""failureKind": "searchExhausted", "brokenLimit": 0, "brokenAtStep": 0"#,
            "'brokenAtStep' is only meaningful",
        ),
    ] {
        let detail = limit_error(ONE_PLACE, &format!(r#""kind": "failure", {expect}"#));
        assert!(detail.contains(expected), "{expect}: {detail}");
    }
}

// ============================================================================
// Positive: every real corpus file parses and validates successfully
// ============================================================================

#[test]
fn every_real_corpus_file_loads_successfully() {
    let corpus_root = Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../corpus");
    assert!(
        corpus_root.is_dir(),
        "expected corpus directory at {}",
        corpus_root.display()
    );

    let files = collect_json_files(&corpus_root);
    assert!(
        !files.is_empty(),
        "expected at least one corpus scenario file"
    );

    let mut failures = Vec::new();
    for file in &files {
        if let Err(err) = corpus::validate::load_scenario_file(file) {
            failures.push(format!("{}: {err}", file.display()));
        }
    }

    assert!(
        failures.is_empty(),
        "the following real corpus files failed to load:\n{}",
        failures.join("\n")
    );
}

fn collect_json_files(dir: &Path) -> Vec<std::path::PathBuf> {
    let mut files = Vec::new();
    let Ok(entries) = std::fs::read_dir(dir) else {
        return files;
    };

    for entry in entries.flatten() {
        let path = entry.path();
        if path.is_dir() {
            files.extend(collect_json_files(&path));
        } else if path.extension().is_some_and(|ext| ext == "json") {
            files.push(path);
        }
    }

    files.sort();
    files
}

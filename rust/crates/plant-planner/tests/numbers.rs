//! Comparisons and sums in the model (`docs/designs/planner.md`, "Numbers"; ADR-0021): which goals
//! hold, which schemas and goals are accepted, what a plan says about numbers, and which strategies
//! turn such a model down. The arithmetic itself is covered in `src/numbers.rs`, and checked here
//! against wider integers.

use plant_fact_store::State;
use plant_planner::{
    Comparison, Cost, Effect, Expression, Goal, Number, OperatorSchema, Plan, PlanStep,
    PlanValidity, PlannerOptions, PlanningFailure, PlanningFailureKind, PlanningStrategy,
    RefusalReason, Relation, SchemaSet, SchemaValidationErrorKind, Sign, StrategyName, plan,
};
use plant_unification::{Constant, Fact, GroundFact, Term, Variable};
use proptest::prelude::*;

fn var(name: &str) -> Variable {
    Variable::new(name).unwrap()
}

// `?name` is a variable, an integer is itself, and anything else is a string.
fn fact(functor: &str, args: &[&str]) -> Fact {
    let args = args.iter().map(|arg| match arg.strip_prefix('?') {
        Some(name) => Term::Variable(var(name)),
        None => Term::Constant(constant(arg)),
    });
    Fact::new(functor, args).unwrap()
}

fn constant(text: &str) -> Constant {
    text.parse::<i64>()
        .map_or_else(|_| Constant::str(text).unwrap(), Constant::from)
}

fn ground(functor: &str, args: &[&str]) -> GroundFact {
    fact(functor, args).to_ground().unwrap()
}

fn compare(variable: &str, relation: Relation, number: i64) -> Comparison {
    Comparison::new(
        Expression::of(var(variable)),
        relation,
        Expression::of(number),
    )
}

fn dead(who: &str) -> Goal {
    Goal::with_comparisons(
        [fact("hp", &[who, "?h"])],
        [compare("h", Relation::AtMost, 0)],
    )
    .unwrap()
}

/// `Shoot(?e)` takes 3 from the health of `?e`.
fn shoot() -> OperatorSchema {
    let left = Expression::of(var("h")).minus(3);
    let hit = Effect::new("hp", [Term::Variable(var("e")).into(), left.into()]).unwrap();
    let health = fact("hp", &["?e", "?h"]);
    OperatorSchema::new("Shoot", [var("e")], [health.clone()], [], [health])
        .unwrap()
        .with_add_list([hit])
}

/// `Walk(?p)`, without a number in it.
fn walk() -> OperatorSchema {
    let place = fact("place", &["?p"]);
    OperatorSchema::new("Walk", [var("p")], [place], [fact("at", &["?p"])], []).unwrap()
}

// --- goals ---

#[test]
fn a_goal_with_a_threshold_holds_at_and_past_it() {
    for (health, holds) in [("-2", true), ("0", true), ("1", false), ("none", false)] {
        let state = State::from_facts([ground("hp", &["goblin", health])]);
        assert_eq!(dead("goblin").is_satisfied_by(&state).is_some(), holds);
    }
}

#[test]
fn one_binding_has_to_meet_the_facts_and_the_comparisons() {
    let goal = Goal::with_comparisons(
        [fact("hp", &["?e", "?h"]), fact("enemy", &["?e"])],
        [compare("h", Relation::AtMost, 0)],
    )
    .unwrap();
    let state = |goblin| {
        State::from_facts([
            ground("hp", &["crate", "0"]),
            ground("hp", &["goblin", goblin]),
            ground("enemy", &["goblin"]),
        ])
    };

    assert_eq!(goal.is_satisfied_by(&state("5")), None);
    assert!(goal.is_satisfied_by(&state("0")).is_some());
}

#[test]
fn a_goal_that_compares_a_variable_of_no_condition_is_rejected() {
    let error = Goal::with_comparisons(
        [fact("ammo", &["?a"])],
        [
            compare("a", Relation::AtLeast, 1),
            compare("amo", Relation::AtLeast, 1),
        ],
    )
    .unwrap_err();

    assert_eq!(error.variable(), &var("amo"));
    assert!(error.to_string().contains("?amo"));
}

// --- registration ---

fn findings(schema: OperatorSchema) -> Vec<(SchemaValidationErrorKind, String)> {
    SchemaSet::create([schema])
        .unwrap_err()
        .iter()
        .map(|error| {
            assert!(error.to_string().contains(error.schema_name()));
            (error.kind(), error.offending_symbol().to_string())
        })
        .collect()
}

#[test]
fn a_misspelled_variable_in_a_comparison_is_found_once() {
    let schema = OperatorSchema::new(
        "Shoot",
        [],
        [fact("ammo", &["?a"])],
        [fact("shot", &[])],
        [],
    )
    .unwrap()
    .with_comparisons([
        compare("amo", Relation::AtLeast, 1),
        compare("amo", Relation::AtMost, 9),
    ]);

    assert_eq!(
        findings(schema),
        [(
            SchemaValidationErrorKind::UnboundNumericVariable,
            "?amo".to_string()
        )]
    );
}

#[test]
fn a_parameter_alone_gives_a_compared_variable_no_value() {
    let schema = OperatorSchema::new("Wait", [var("n")], [], [fact("waited", &[])], [])
        .unwrap()
        .with_comparisons([compare("n", Relation::Greater, 0)]);

    // Not also an unused or an unbindable parameter.
    assert_eq!(
        findings(schema),
        [(
            SchemaValidationErrorKind::UnboundNumericVariable,
            "?n".to_string()
        )]
    );
}

#[test]
fn a_variable_of_a_sum_needs_a_precondition_and_is_reported_once() {
    let sum = Expression::of(var("n")).plus(1);
    let schema = OperatorSchema::new("Count", [], [], [], [])
        .unwrap()
        .with_add_list([
            Effect::new("count", [sum.into()]).unwrap(),
            fact("last", &["?n"]).into(),
        ]);

    assert_eq!(
        findings(schema),
        [(
            SchemaValidationErrorKind::UnboundNumericVariable,
            "?n".to_string()
        )]
    );
}

#[test]
fn schemas_that_differ_in_a_comparison_or_a_sum_are_not_equal() {
    let more = shoot().with_comparisons([compare("h", Relation::Greater, 0)]);
    assert_ne!(shoot(), more);
    assert_ne!(
        shoot(),
        shoot().with_add_list([fact("hp", &["?e", "3"]).into()])
    );
    assert_eq!(shoot(), shoot());
    assert!(SchemaSet::create([more]).is_ok());
}

// --- plans ---

fn two_shots(goal: Goal) -> Plan {
    let shot = |from: &str, to: &str| {
        PlanStep::new(
            "Shoot",
            [constant("goblin")],
            [ground("hp", &["goblin", from])],
            [ground("hp", &["goblin", to])],
            [ground("hp", &["goblin", from])],
            Cost::new(1.0).unwrap(),
        )
        .unwrap()
    };
    Plan::new(
        [shot("10", "7"), shot("7", "4")],
        goal,
        Cost::new(2.0).unwrap(),
    )
}

fn goblin(health: &str) -> State {
    State::from_facts([ground("hp", &["goblin", health])])
}

#[test]
fn a_simulated_plan_passes_through_its_numbers() {
    let trace = two_shots(Goal::of([])).simulate(&goblin("10")).unwrap();

    assert_eq!(trace.states(), ["10", "7", "4"].map(goblin));
}

#[test]
fn a_number_that_has_drifted_is_a_missing_precondition() {
    assert_eq!(
        two_shots(Goal::of([])).validate(&goblin("9")),
        PlanValidity::PreconditionsNotMet {
            first_failing_step: 0,
            missing: vec![ground("hp", &["goblin", "10"])],
        }
    );
}

#[test]
fn a_threshold_that_the_last_state_misses_leaves_the_goal_unsatisfied() {
    assert_eq!(
        two_shots(dead("goblin")).validate(&goblin("10")),
        PlanValidity::GoalNotSatisfied {
            missing: vec![fact("hp", &["goblin", "?h"])],
        }
    );
    let four_or_less = Goal::with_comparisons(
        [fact("hp", &["goblin", "?h"])],
        [compare("h", Relation::AtMost, 4)],
    );
    assert!(
        two_shots(four_or_less.unwrap())
            .validate(&goblin("10"))
            .is_valid()
    );
}

// --- refusals ---

fn refused(
    schemas: impl IntoIterator<Item = OperatorSchema>,
    goal: &Goal,
    strategy: PlanningStrategy,
) -> PlanningFailure {
    let state = State::from_facts([ground("hp", &["goblin", "4"]), ground("place", &["hill"])]);
    let schemas = SchemaSet::create(schemas).unwrap();
    let options = PlannerOptions::default().with_strategy(strategy);
    let failure = plan(&state, &schemas, goal, &options).unwrap_err();

    assert_eq!(
        failure.kind(),
        PlanningFailureKind::StrategyCannotHandleModel
    );
    assert_eq!(failure.diagnostics().nodes_expanded(), 0);
    assert_eq!(failure.diagnostics().nodes_created(), 0);
    failure
}

fn assert_refused_for_numbers(strategy: &PlanningStrategy, name: StrategyName) {
    let at_hill = Goal::of([fact("at", &["hill"])]);
    let compares = OperatorSchema::new(
        "Finish",
        [],
        [fact("hp", &["?e", "?h"])],
        [fact("won", &[])],
        [],
    )
    .unwrap()
    .with_comparisons([compare("h", Relation::AtMost, 0)]);

    for (schemas, goal, operator) in [
        (vec![walk(), shoot(), compares.clone()], &at_hill, "Shoot"),
        (vec![walk(), compares, shoot()], &at_hill, "Finish"),
        (vec![walk(), shoot()], &dead("goblin"), "Shoot"),
    ] {
        let failure = refused(schemas, goal, strategy.clone());
        let refusal = failure.refusal().unwrap();
        assert_eq!(refusal.strategy(), name);
        assert_eq!(refusal.operator(), Some(operator));
        assert_eq!(refusal.reason(), &RefusalReason::Numbers);
    }

    let failure = refused([walk()], &dead("goblin"), strategy.clone());
    let refusal = failure.refusal().unwrap();
    assert_eq!(refusal.operator(), None);
    assert_eq!(
        refusal.to_string(),
        format!("strategy '{name}', the goal: it compares or computes numbers")
    );
}

#[test]
fn backward_refuses_a_model_that_compares_or_computes() {
    assert_refused_for_numbers(
        &PlanningStrategy::Backward(plant_planner::BackwardSettings::default()),
        StrategyName::Backward,
    );
}

// Until these strategies can plan with numbers.
#[test]
fn the_forward_strategies_refuse_such_a_model_for_now() {
    assert_refused_for_numbers(&PlanningStrategy::Forward, StrategyName::Forward);
    assert_refused_for_numbers(&PlanningStrategy::ForwardFast, StrategyName::ForwardFast);
}

#[test]
fn numbers_that_are_only_matched_are_not_refused() {
    let take = OperatorSchema::new(
        "Take",
        [var("n")],
        [fact("slot", &["?n"])],
        [fact("taken", &["?n"])],
        [],
    )
    .unwrap();
    let schemas = SchemaSet::create([take]).unwrap();
    let state = State::from_facts([ground("slot", &["1"])]);
    let backward = PlanningStrategy::Backward(plant_planner::BackwardSettings::default());
    let options = PlannerOptions::default().with_strategy(backward);

    let success = plan(
        &state,
        &schemas,
        &Goal::of([fact("taken", &["1"])]),
        &options,
    )
    .unwrap();
    assert_eq!(success.plan().to_string(), "Take(1)");
}

// --- the arithmetic, against wider integers ---

fn no_variables(_: &Variable) -> Option<Constant> {
    None
}

fn integers() -> impl Strategy<Value = i64> {
    prop_oneof![
        -20_i64..20,
        any::<i64>(),
        (0_i64..4).prop_map(|below| i64::MAX - below),
        (0_i64..4).prop_map(|above| i64::MIN + above),
    ]
}

proptest! {
    #[test]
    fn an_integer_sum_is_exact_or_nothing(
        first in integers(),
        rest in prop::collection::vec((any::<bool>(), integers()), 0..5),
    ) {
        let mut sum = Expression::of(first);
        let mut expected = Some(i128::from(first));
        for (plus, operand) in rest {
            sum = sum.then(if plus { Sign::Plus } else { Sign::Minus }, operand);
            let operand = i128::from(operand);
            expected = expected
                .map(|total| if plus { total + operand } else { total - operand })
                .filter(|&total| i64::try_from(total).is_ok());
        }

        let expected = expected.map(|total| Number::from(i64::try_from(total).unwrap()));
        prop_assert_eq!(sum.evaluate(no_variables), expected);
    }

    // The double is `mantissa * 2^exponent`, which an `i128` holds exactly once both sides are
    // scaled, and the integer is often right beside it.
    #[test]
    fn an_integer_and_a_double_are_compared_by_exact_value(
        mantissa in -(1_i64 << 53)..=(1_i64 << 53),
        exponent in -12_i32..=12,
        beside in prop::option::of(-2_i64..=2),
        anywhere in integers(),
    ) {
        #[allow(clippy::cast_precision_loss)] // at most 2^53, which a double holds exactly
        let double = mantissa as f64 * f64::from(exponent).exp2();
        let (scale, scaled) = if exponent < 0 {
            (1_i128 << -exponent, i128::from(mantissa))
        } else {
            (1, i128::from(mantissa) << exponent)
        };
        let integer = beside
            .and_then(|offset| i64::try_from(scaled / scale + i128::from(offset)).ok())
            .unwrap_or(anywhere);
        let order = (i128::from(integer) * scale).cmp(&scaled);

        let double = Expression::of(Number::double(double).unwrap());
        for (relation, mirrored, expected) in [
            (Relation::Less, Relation::Greater, order.is_lt()),
            (Relation::AtMost, Relation::AtLeast, order.is_le()),
            (Relation::Greater, Relation::Less, order.is_gt()),
            (Relation::AtLeast, Relation::AtMost, order.is_ge()),
        ] {
            let one = Comparison::new(Expression::of(integer), relation, double.clone());
            let other = Comparison::new(double.clone(), mirrored, Expression::of(integer));
            prop_assert_eq!(one.holds(no_variables), expected);
            prop_assert_eq!(other.holds(no_variables), expected);
        }
    }
}

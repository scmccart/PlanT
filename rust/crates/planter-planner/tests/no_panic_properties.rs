//! Property test for the epic's headline no-panic promise (`openspec/changes/archive/2026-09-15-post-port-hardening/design.md`,
//! "The `unreachable!`/`throw` sites are removed, not merely bypassed: after this epic the
//! extraction path has no panic or throw on any caller-constructible input, asserted by a 'no
//! panics on caller input' property test over the planner"). The property checked is narrower
//! than that sentence: **no generated input drives [`planter_planner::plan`] into a panic on the
//! groundness path.**
//!
//! **Scope of the evidence.** This suite does not prove that promise for every input. It checks the
//! invariant this epic changed: solution extraction's groundness check returns a failure value
//! instead of panicking. It checks it over generated domains built from four fixed schema shapes
//! with static costs of `1.0` only. Three things are outside it. First, a host's
//! `ActionCost::Computed` callback runs inside the planner, so a panic in it propagates, which is
//! documented on `ActionCost`. Second, summing plan costs panics if the total overflows to
//! infinity. That can only happen with step costs near `f64::MAX`, and it is a documented
//! `Cost: Add` panic, mirroring .NET's throw (Epic 11 design, amended), not something this epic
//! changed. Third, schema shapes beyond the four blueprints are not generated. The panic and
//! throw sites this epic removed are covered by deletion plus this extraction-path check, not by
//! the property test alone.
//!
//! `planter-planner` had no property-test suite before this test existed (unlike `planter-unification`,
//! which already had one) — this file is that suite's first member, added by this epic rather than
//! extending a pre-existing one, per the design's "Amended during implementation" note under this
//! same use case.
//!
//! The domain generator below is built from four fixed, hand-verified "blueprint" schemas, each of
//! which individually satisfies every `SchemaSet::create` registration rule (`UnboundEffectVariable`,
//! `DuplicateSchemaSignature`, `UnusedParameter`, `UnbindableParameter`) by construction, and whose
//! names are pairwise distinct so no subset of them can ever collide on `DuplicateSchemaSignature`
//! either. That means `SchemaSet::create` never fails for a generated case, so every generated case
//! reaches `planter_planner::plan` — the function under test.
//!
//! One of the four blueprints (`Explore`) is deliberately the ADR-0005 add-only-bindable pattern:
//! it registers cleanly but, planned against an existential goal nothing else pins (e.g.
//! `visited(?somewhere)`), reaches a solution node whose step cannot be fully grounded. Pairing
//! that blueprint with such a goal is exactly the code path this epic's extraction rewrite touches
//! (`PlanningFailureKind::UngroundPlanStep`), so the generator exercises `extract_solution`'s two
//! outcomes — successful grounding and `UngroundPlanStep` — not just the search's other bounded
//! exits. [`generator_reaches_extraction`] below confirms empirically that both outcomes occur
//! often enough across generated cases for that coverage claim to be real, not incidental.

use std::collections::HashMap;

use planter_fact_store::State;
use planter_planner::{
    ActionCost, Cost, Goal, OperatorSchema, PlannerOptions, PlanningFailureKind, PlanningStrategy,
    SchemaSet, plan,
};
use planter_unification::{Constant, Fact, GroundFact, Term, Variable};
use proptest::prelude::*;
use proptest::strategy::ValueTree;
use proptest::test_runner::TestRunner;

// --- the four blueprint schemas --------------------------------------------------------------
// Each is a fixed definition (no randomized shape) that provably satisfies every SchemaSet
// registration rule; only which subset is included, and which initial facts/goal accompany them,
// varies per generated case. See the module doc for why this guarantees `SchemaSet::create`
// always succeeds.

fn var(name: &str) -> Variable {
    Variable::new(name).unwrap()
}

fn vterm(name: &str) -> Term {
    Term::Variable(var(name))
}

fn cterm(value: &str) -> Term {
    Term::Constant(Constant::str(value).unwrap())
}

fn fact0(functor: &str) -> Fact {
    Fact::new(functor, Vec::new()).unwrap()
}

fn fact1_var(functor: &str, param: &str) -> Fact {
    Fact::new(functor, vec![vterm(param)]).unwrap()
}

fn gfact0(functor: &str) -> GroundFact {
    GroundFact::new(functor, Vec::new()).unwrap()
}

fn gfact1(functor: &str, arg: &str) -> GroundFact {
    GroundFact::new(functor, vec![Constant::str(arg).unwrap()]).unwrap()
}

/// Zero-param, precondition-only, no variables anywhere: `resource -> gotResource`.
fn get_resource_blueprint() -> OperatorSchema {
    OperatorSchema::new(
        "GetResource",
        [],
        [fact0("resource")],
        [fact0("gotResource")],
        [],
    )
    .unwrap()
    .with_cost(ActionCost::Static(Cost::new(1.0).unwrap()))
}

/// Zero-param, no preconditions at all: unconditionally adds `gotResource`.
fn no_op_blueprint() -> OperatorSchema {
    OperatorSchema::new("NoOp", [], [], [fact0("gotResource")], []).unwrap()
}

/// One-param, `?x` bindable via its precondition: the classic STRIPS transform pattern.
fn transform_blueprint() -> OperatorSchema {
    OperatorSchema::new(
        "Transform",
        [var("x")],
        [fact1_var("pred1", "x")],
        [fact1_var("pred2", "x")],
        [fact1_var("pred1", "x")],
    )
    .unwrap()
    .with_cost(ActionCost::Static(Cost::new(1.0).unwrap()))
}

/// One-param, `?x` bindable only via the add list — the ADR-0005 `Explore(?to)` pattern that can
/// still fail to ground against an existential goal nothing else pins.
fn explore_blueprint() -> OperatorSchema {
    OperatorSchema::new(
        "Explore",
        [var("x")],
        [fact0("gate")],
        [fact1_var("visited", "x")],
        [],
    )
    .unwrap()
    .with_cost(ActionCost::Static(Cost::new(1.0).unwrap()))
}

// --- the domain-case strategy -----------------------------------------------------------------

const OBJECTS: [&str; 3] = ["a", "b", "c"];

#[derive(Debug, Clone)]
struct DomainCase {
    schemas: Vec<OperatorSchema>,
    facts: Vec<GroundFact>,
    goal_conditions: Vec<Fact>,
}

/// Independently includes each blueprint (weighted toward inclusion, so multi-schema cases are
/// common), independently includes each of a handful of initial facts drawn from the same small
/// object pool the blueprints' add lists use, and picks one goal shape from a set that spans
/// ground goals, existential goals, and (for `visited(?x)`) the shape that specifically drives the
/// `Explore` blueprint into `UngroundPlanStep`.
fn domain_case_strategy() -> impl Strategy<Value = DomainCase> {
    let include_get_resource = prop::bool::weighted(0.6);
    let include_no_op = prop::bool::weighted(0.6);
    let include_transform = prop::bool::weighted(0.6);
    let include_explore = prop::bool::weighted(0.6);

    let has_resource = prop::bool::weighted(0.5);
    let has_gate = prop::bool::weighted(0.5);
    let pred1_objects = prop::collection::vec(prop::bool::weighted(0.5), OBJECTS.len());

    let goal_shape = prop_oneof![
        Just(GoalShape::GotResource),
        Just(GoalShape::Pred2Ground),
        Just(GoalShape::Pred2Existential),
        Just(GoalShape::VisitedGround),
        Just(GoalShape::VisitedExistential),
        Just(GoalShape::Conjunction),
    ];
    let goal_object = prop::sample::select(OBJECTS.to_vec());

    (
        include_get_resource,
        include_no_op,
        include_transform,
        include_explore,
        has_resource,
        has_gate,
        pred1_objects,
        goal_shape,
        goal_object,
    )
        .prop_map(
            |(
                get_resource,
                no_op,
                transform,
                explore,
                has_resource,
                has_gate,
                pred1_objects,
                goal_shape,
                goal_object,
            )| {
                let mut schemas = Vec::new();
                if get_resource {
                    schemas.push(get_resource_blueprint());
                }
                if no_op {
                    schemas.push(no_op_blueprint());
                }
                if transform {
                    schemas.push(transform_blueprint());
                }
                if explore {
                    schemas.push(explore_blueprint());
                }

                let mut facts = Vec::new();
                if has_resource {
                    facts.push(gfact0("resource"));
                }
                if has_gate {
                    facts.push(gfact0("gate"));
                }
                for (object, include) in OBJECTS.iter().zip(pred1_objects.iter()) {
                    if *include {
                        facts.push(gfact1("pred1", object));
                    }
                }

                let goal_conditions = build_goal(goal_shape, goal_object);

                DomainCase {
                    schemas,
                    facts,
                    goal_conditions,
                }
            },
        )
}

#[derive(Debug, Clone, Copy)]
enum GoalShape {
    GotResource,
    Pred2Ground,
    Pred2Existential,
    VisitedGround,
    VisitedExistential,
    Conjunction,
}

fn build_goal(shape: GoalShape, object: &str) -> Vec<Fact> {
    match shape {
        GoalShape::GotResource => vec![fact0("gotResource")],
        GoalShape::Pred2Ground => vec![Fact::new("pred2", vec![cterm(object)]).unwrap()],
        GoalShape::Pred2Existential => vec![fact1_var("pred2", "somewhere")],
        GoalShape::VisitedGround => vec![Fact::new("visited", vec![cterm(object)]).unwrap()],
        // The case that can drive `Explore` into `UngroundPlanStep`: nothing in the domain ever
        // pins `?somewhere` to a constant.
        GoalShape::VisitedExistential => vec![fact1_var("visited", "somewhere")],
        GoalShape::Conjunction => vec![
            fact0("gotResource"),
            Fact::new("pred2", vec![cterm(object)]).unwrap(),
        ],
    }
}

fn run_case(case: &DomainCase) -> RunOutcome {
    let schemas =
        SchemaSet::create(case.schemas.clone()).expect("every blueprint subset must register");
    let state = State::from_facts(case.facts.clone());
    let goal = Goal::of(case.goal_conditions.clone());
    let options = PlannerOptions::default().with_strategy(PlanningStrategy::backward());

    match plan(&state, &schemas, &goal, &options) {
        Ok(_) => RunOutcome::Success,
        Err(failure) if failure.kind() == PlanningFailureKind::UngroundPlanStep => {
            RunOutcome::UngroundPlanStep
        }
        Err(_) => RunOutcome::OtherFailure,
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
enum RunOutcome {
    Success,
    UngroundPlanStep,
    OtherFailure,
}

proptest! {
    /// The property under test: `plan(...)` never panics on any input this generator can produce.
    /// Reaching `Ok(_)` or any `Err(_)` — never unwinding — is the entire assertion; *which*
    /// outcome occurred is deliberately not asserted here, since over-constraining it would make
    /// the property flaky (that is other, example-based tests' job).
    #[test]
    fn planning_call_never_panics_on_generated_domain_cases(case in domain_case_strategy()) {
        let _ = run_case(&case);
    }
}

/// Confirms, independently of the property test above, that the generator actually drives
/// `plan(...)` through `extract_solution` — not merely through the search's other bounded exits —
/// by sampling the same strategy directly and tallying outcomes. `Success` and `UngroundPlanStep`
/// both require a solution node to have been found (an empty open set), so extraction must have
/// run for either to occur; `OtherFailure` (e.g. `SearchExhausted`) never reaches extraction at
/// all. This is the "how I confirmed the generator reaches extraction" evidence, kept as a
/// permanent regression check so a future change to the generator or the search cannot silently
/// stop exercising this path.
#[test]
fn generator_reaches_extraction() {
    let mut runner = TestRunner::default();
    let strategy = domain_case_strategy();

    let mut counts: HashMap<RunOutcome, usize> = HashMap::new();
    let sample_size = 300;
    for _ in 0..sample_size {
        let case = strategy
            .new_tree(&mut runner)
            .expect("strategy generation must not fail")
            .current();
        *counts.entry(run_case(&case)).or_insert(0) += 1;
    }

    let reached_extraction = counts.get(&RunOutcome::Success).copied().unwrap_or(0)
        + counts
            .get(&RunOutcome::UngroundPlanStep)
            .copied()
            .unwrap_or(0);

    assert!(
        reached_extraction > 0,
        "generator never reached extract_solution over {sample_size} sampled cases: {counts:?}"
    );
    // Both extraction outcomes should appear, not just one, or the `UngroundPlanStep` path this
    // epic added would be untested by this generator in practice.
    assert!(
        counts.get(&RunOutcome::Success).copied().unwrap_or(0) > 0,
        "generator never produced a successful plan over {sample_size} sampled cases: {counts:?}"
    );
    assert!(
        counts
            .get(&RunOutcome::UngroundPlanStep)
            .copied()
            .unwrap_or(0)
            > 0,
        "generator never produced an UngroundPlanStep failure over {sample_size} sampled cases: {counts:?}"
    );
}

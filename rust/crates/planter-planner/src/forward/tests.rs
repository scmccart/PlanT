//! Unit tests of forward progression, and a comparison with an exhaustive search on generated
//! worlds. The scenario corpus pins the plans and counts that every port shares.

use std::collections::{HashMap, HashSet};
use std::sync::atomic::{AtomicU64, AtomicUsize, Ordering as Atomic};
use std::sync::{Arc, Mutex};
use std::time::Duration;

use planter_unification::{Constant, GroundFact, Substitution, Variable};

use super::*;
use crate::numbers::{Effect, EffectArgument};
use crate::options::{CancellationToken, Clock};
use crate::plan::PlanValidity;
use crate::planner;
use crate::schema::{ActionCost, StepArguments};
use crate::strategy::{BackwardSettings, PlanningStrategy, StrategyName};

mod numbers;

type Outcome = Result<PlanningSuccess, PlanningFailure>;

// --- a small notation: "at(?x) path(?x,?y)", with no space inside a fact ---

fn term(text: &str) -> Term {
    match text.strip_prefix('?') {
        Some(name) => Term::Variable(Variable::new(name).unwrap()),
        None => Term::Constant(Constant::str(text).unwrap()),
    }
}

fn facts(text: &str) -> Vec<Fact> {
    text.split_whitespace()
        .map(|fact| match fact.strip_suffix(')') {
            Some(open) => {
                let (functor, args) = open.split_once('(').unwrap();
                Fact::new(functor, args.split(',').map(term)).unwrap()
            }
            None => Fact::new(fact, []).unwrap(),
        })
        .collect()
}

fn state(text: &str) -> State {
    State::from_facts(facts(text).iter().map(|fact| {
        let args = fact.args().iter().map(|term| match term {
            Term::Constant(constant) => constant.clone(),
            Term::Variable(_) => panic!("a fact of a state is ground"),
        });
        GroundFact::new(fact.functor(), args).unwrap()
    }))
}

/// `count` facts about as many objects: "tree(t0) tree(t1)".
fn many(functor: &str, count: usize) -> String {
    let facts: Vec<String> = (0..count)
        .map(|i| format!("{functor}({}{i})", &functor[..1]))
        .collect();
    facts.join(" ")
}

/// `head` is a name and its parameters: "Move ?x ?y".
fn op(head: &str, needs: &str, adds: &str, deletes: &str, cost: f64) -> OperatorSchema {
    let mut head = head.split_whitespace();
    OperatorSchema::new(
        head.next().unwrap(),
        head.map(|parameter| Variable::new(&parameter[1..]).unwrap()),
        facts(needs),
        facts(adds),
        facts(deletes),
    )
    .unwrap()
    .with_cost(ActionCost::Static(Cost::new(cost).unwrap()))
}

struct World {
    start: State,
    schemas: SchemaSet,
    goal: Goal,
}

fn world(start: &str, operators: impl IntoIterator<Item = OperatorSchema>, goal: &str) -> World {
    World {
        start: state(start),
        schemas: SchemaSet::create(operators).unwrap(),
        goal: Goal::of(facts(goal)),
    }
}

impl World {
    fn plan(&self, options: &PlannerOptions) -> Outcome {
        planner::plan(&self.start, &self.schemas, &self.goal, options)
    }

    fn plan_without_alike(&self, options: &PlannerOptions, estimate: Estimate) -> Outcome {
        let tuning = Tuning {
            detect_alike: false,
            ..Tuning::default()
        };
        self.plan_tuned(options, estimate, tuning)
    }

    fn plan_tuned(&self, options: &PlannerOptions, estimate: Estimate, tuning: Tuning) -> Outcome {
        let start = options.clock().now();
        plan_with(
            &self.start,
            &self.schemas,
            &self.goal,
            options,
            estimate,
            start,
            tuning,
        )
    }
}

fn forward() -> PlannerOptions {
    PlannerOptions::default().with_strategy(PlanningStrategy::Forward)
}

fn forward_fast() -> PlannerOptions {
    PlannerOptions::default().with_strategy(PlanningStrategy::ForwardFast)
}

fn steps(outcome: &Outcome) -> Vec<String> {
    let plan = outcome.as_ref().expect("expected a plan").plan();
    plan.steps()
        .iter()
        .map(|step| {
            let mut text = step.schema_name().to_string();
            for argument in step.arguments() {
                text = format!("{text} {argument}");
            }
            text
        })
        .collect()
}

fn cost(outcome: &Outcome) -> f64 {
    let success = outcome.as_ref().expect("expected a plan");
    success.plan().total_cost().value()
}

fn failure(outcome: &Outcome) -> &PlanningFailure {
    outcome.as_ref().expect_err("expected a failure")
}

fn diagnostics(outcome: &Outcome) -> &PlanningDiagnostics {
    match outcome {
        Ok(success) => success.diagnostics(),
        Err(failure) => failure.diagnostics(),
    }
}

/// Nodes expanded, then nodes created.
fn counts(outcome: &Outcome) -> (u64, u64) {
    let found = diagnostics(outcome);
    (found.nodes_expanded(), found.nodes_created())
}

fn move_op() -> OperatorSchema {
    op("Move ?x ?y", "at(?x) path(?x,?y)", "at(?y)", "at(?x)", 1.0)
}

/// Three rooms in a row, both ways: four moves can apply.
fn rooms(goal: &str) -> World {
    world(
        "at(a) path(a,b) path(b,a) path(b,c) path(c,b)",
        [move_op()],
        goal,
    )
}

#[test]
fn default_options_plan_as_forward_does() {
    for goal in ["at(c)", "at(moon)"] {
        let world = rooms(goal);
        let by_default = world.plan(&PlannerOptions::default());
        let named = world.plan(&forward());
        assert_eq!(counts(&by_default), counts(&named));
        match (&by_default, &named) {
            (Ok(left), Ok(right)) => assert_eq!(left.plan(), right.plan()),
            (Err(left), Err(right)) => assert_eq!(left.kind(), right.kind()),
            _ => panic!("one call planned {goal} and the other did not"),
        }
    }
}

// --- setup ---

#[test]
fn the_step_limit_holds_at_the_exact_count_and_trips_one_below() {
    let world = rooms("at(c)");
    let enough = world.plan(&forward().with_max_ground_steps(Some(4)));
    assert_eq!(steps(&enough), ["Move a b", "Move b c"]);
    assert_eq!(diagnostics(&enough).ground_steps(), 4);

    let short = world.plan(&forward().with_max_ground_steps(Some(3)));
    assert_eq!(
        failure(&short).kind(),
        PlanningFailureKind::GroundStepLimitReached
    );
    assert_eq!(counts(&short), (0, 0));
    assert_eq!(diagnostics(&short).ground_steps(), 3);
    assert_eq!(diagnostics(&short).closest_goal_set(), facts("at(c)"));
}

#[test]
fn the_default_step_limit_stops_a_million_combinations() {
    let start = many("item", 100);
    let take = op(
        "Take ?a ?b ?c",
        "item(?a) item(?b) item(?c)",
        "taken(?a,?b,?c)",
        "",
        1.0,
    );
    let world = world(&start, [take], "taken(i1,i2,i3)");
    let outcome = world.plan(&forward());
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::GroundStepLimitReached
    );
    assert_eq!(diagnostics(&outcome).ground_steps(), 500_000);
}

#[test]
fn the_step_limit_has_no_effect_on_backward() {
    let options = PlannerOptions::default()
        .with_strategy(BackwardSettings::default())
        .with_max_ground_steps(Some(0));
    let outcome = rooms("at(c)").plan(&options);
    assert_eq!(steps(&outcome).len(), 2);
    assert_eq!(diagnostics(&outcome).ground_steps(), 0);
}

#[test]
fn a_goal_no_step_can_reach_creates_no_node() {
    let outcome = rooms("at(moon)").plan(&forward());
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::SearchExhausted
    );
    assert_eq!(counts(&outcome), (0, 0));
    assert_eq!(diagnostics(&outcome).ground_steps(), 4);
}

#[test]
fn a_goal_that_holds_needs_no_setup_and_no_check_of_the_model() {
    let teleport = op("Teleport ?to", "", "at(?to)", "", 1.0);
    let outcome = world("at(a)", [teleport], "at(?x)").plan(&forward());
    assert_eq!(steps(&outcome), Vec::<String>::new());
    assert_eq!(counts(&outcome), (0, 0));
    assert_eq!(diagnostics(&outcome).ground_steps(), 0);
}

#[test]
fn a_parameter_no_precondition_binds_is_refused_naming_the_first() {
    let world = world(
        "at(a)",
        [
            op("Wait", "at(a)", "rested", "", 1.0),
            op("Send ?x ?to ?by", "at(?x)", "sent(?x,?to,?by)", "", 1.0),
            op("Teleport ?to", "", "at(?to)", "", 1.0),
        ],
        "sent(a,b,c)",
    );
    for (options, strategy) in [
        (forward(), StrategyName::Forward),
        (forward_fast(), StrategyName::ForwardFast),
    ] {
        let outcome = world.plan(&options);
        let failure = failure(&outcome);
        assert_eq!(
            failure.kind(),
            PlanningFailureKind::StrategyCannotHandleModel
        );
        let refusal = failure.refusal().expect("a refusal says why");
        assert_eq!(refusal.strategy(), strategy);
        assert_eq!(refusal.operator(), Some("Send"));
        assert_eq!(
            refusal.reason(),
            &RefusalReason::UnboundParameter {
                parameter: Variable::new("to").unwrap()
            }
        );
        assert_eq!(counts(&outcome), (0, 0));
        assert_eq!(diagnostics(&outcome).ground_steps(), 0);
    }
}

/// A clock that moves one millisecond at each reading, and can cancel at one of them.
struct TickingClock {
    start: Instant,
    readings: AtomicU64,
    cancel: Option<(u64, CancellationToken)>,
}

impl TickingClock {
    fn new(cancel: Option<(u64, CancellationToken)>) -> Arc<Self> {
        Arc::new(Self {
            start: Instant::now(),
            readings: AtomicU64::new(0),
            cancel,
        })
    }
}

impl Clock for TickingClock {
    fn now(&self) -> Instant {
        let reading = self.readings.fetch_add(1, Atomic::Relaxed);
        if let Some((at, token)) = &self.cancel {
            if reading >= *at {
                token.cancel();
            }
        }
        self.start + Duration::from_millis(reading)
    }
}

/// Setup examines ten thousand pairs of items, and the search needs one step.
fn pairs_world() -> World {
    let start = many("item", 100);
    let pair = op("Pair ?a ?b", "item(?a) item(?b)", "pair(?a,?b)", "", 1.0);
    world(&start, [pair], "pair(i0,i1)")
}

#[test]
fn setup_checks_cancellation_and_the_timeout_at_each_candidate_fact() {
    let day = Some(Duration::from_secs(86_400));
    let token = CancellationToken::new();
    let options = forward()
        .with_timeout(day)
        .with_cancellation(token.clone())
        .with_clock(TickingClock::new(Some((500, token))));
    let outcome = pairs_world().plan(&options);
    assert_eq!(failure(&outcome).kind(), PlanningFailureKind::Cancelled);
    assert_eq!(counts(&outcome), (0, 0));
    // One check a candidate: the call ends within the few hundred that came before.
    assert!((1..500).contains(&diagnostics(&outcome).ground_steps()));

    let options = forward()
        .with_timeout(Some(Duration::from_millis(500)))
        .with_clock(TickingClock::new(None));
    let outcome = pairs_world().plan(&options);
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::TimeoutReached
    );
    assert_eq!(counts(&outcome), (0, 0));
}

/// Each goal condition is matched in the state that `Open` leaves, and no binding matches them all:
/// `left` and `right` name different items. Finding that out takes over eleven thousand tries, in
/// one goal test.
fn tangled_goal_world() -> World {
    let start = format!("shut left(i0) right(i1) {}", many("item", 10));
    let goal = "open item(?a) item(?b) item(?c) item(?d) left(?a) right(?a)";
    world(&start, [op("Open", "shut", "open", "shut", 1.0)], goal)
}

#[test]
fn a_goal_test_checks_cancellation_and_the_timeout_at_each_match() {
    // Without a limit, the goal test ends and the search goes on to exhaust the world.
    let whole = TickingClock::new(None);
    let options = forward()
        .with_timeout(Some(Duration::from_secs(86_400)))
        .with_clock(whole.clone());
    let outcome = tangled_goal_world().plan(&options);
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::SearchExhausted
    );
    assert!(whole.readings.load(Atomic::Relaxed) > 11_000);

    let options = forward()
        .with_timeout(Some(Duration::from_millis(5_000)))
        .with_clock(TickingClock::new(None));
    let outcome = tangled_goal_world().plan(&options);
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::TimeoutReached
    );
    assert_eq!(counts(&outcome), (1, 2));

    let token = CancellationToken::new();
    let options = forward()
        .with_timeout(Some(Duration::from_secs(86_400)))
        .with_cancellation(token.clone())
        .with_clock(TickingClock::new(Some((5_000, token))));
    let outcome = tangled_goal_world().plan(&options);
    assert_eq!(failure(&outcome).kind(), PlanningFailureKind::Cancelled);
    assert_eq!(counts(&outcome), (1, 2));
}

/// Plans on a small stack, which one nested call for each of five thousand conditions overflows.
fn plan_on_a_small_stack(world: World) -> Vec<String> {
    std::thread::Builder::new()
        .stack_size(512 * 1024)
        .spawn(move || steps(&world.plan(&forward())))
        .unwrap()
        .join()
        .unwrap()
}

/// "p(?x0) p(?x1)", which one fact matches throughout.
fn long_list(count: usize) -> String {
    let facts: Vec<String> = (0..count).map(|i| format!("p(?x{i})")).collect();
    facts.join(" ")
}

#[test]
fn an_operator_may_have_any_number_of_preconditions() {
    let open = op("Open", &long_list(5_000), "open", "", 1.0);
    let planned = plan_on_a_small_stack(world("p(a)", [open], "open"));
    assert_eq!(planned, ["Open"]);
}

#[test]
fn a_goal_may_have_any_number_of_conditions() {
    let goal = format!("open {}", long_list(5_000));
    let open = op("Open", "p(?x)", "open", "", 1.0);
    let planned = plan_on_a_small_stack(world("p(a)", [open], &goal));
    assert_eq!(planned, ["Open"]);
}

fn priced(
    schema: OperatorSchema,
    price: impl Fn(&StepArguments, &State) -> f64 + Send + Sync + 'static,
) -> OperatorSchema {
    schema.with_cost(ActionCost::Computed(Arc::new(move |arguments, state| {
        Cost::new(price(arguments, state)).unwrap()
    })))
}

#[test]
fn a_cost_function_that_cancels_ends_setup_before_the_next_price() {
    let token = CancellationToken::new();
    let calls = Arc::new(AtomicUsize::new(0));
    let (cancel, counted) = (token.clone(), Arc::clone(&calls));
    let chop = priced(op("Chop ?t", "tree(?t)", "log", "", 1.0), move |_, _| {
        counted.fetch_add(1, Atomic::Relaxed);
        cancel.cancel();
        1.0
    });
    let outcome = world("tree(a) tree(b)", [chop], "log").plan(&forward().with_cancellation(token));
    assert_eq!(failure(&outcome).kind(), PlanningFailureKind::Cancelled);
    assert_eq!(counts(&outcome), (0, 0));
    assert_eq!(calls.load(Atomic::Relaxed), 1);
}

#[test]
fn a_cost_function_is_called_once_for_each_kept_step_in_step_order() {
    let calls = Arc::new(Mutex::new(Vec::new()));
    let seen = Arc::clone(&calls);
    let chop = priced(
        op("Chop ?t", "tree(?t)", "log", "", 1.0),
        move |arguments, state| {
            assert_eq!(state.facts().count(), 4);
            let tree = arguments.get("t").known().unwrap().to_string();
            seen.lock().unwrap().push(tree);
            1.0
        },
    );
    // The goal has no use for a pebble, so `Kick` is dropped and never priced.
    let kick = priced(
        op("Kick ?p", "pebble(?p)", "kicked(?p)", "", 1.0),
        |_, _| panic!("a dropped step was priced"),
    );
    let outcome = world("tree(c) tree(a) pebble(p) tree(b)", [chop, kick], "log").plan(&forward());
    assert_eq!(steps(&outcome), ["Chop a"]);
    assert_eq!(*calls.lock().unwrap(), ["a", "b", "c"]);
    assert_eq!(diagnostics(&outcome).ground_steps(), 4);
}

// --- the search ---

#[test]
fn queue_entries_leave_by_total_then_estimate_then_newest() {
    let mut queue = BinaryHeap::new();
    for (node, (f, h)) in [(5.0, 3.0), (4.0, 4.0), (4.0, 2.0), (4.0, 2.0), (6.0, 0.0)]
        .into_iter()
        .enumerate()
    {
        queue.push(Reverse(Entry { f, h, node }));
    }
    let order: Vec<usize> = std::iter::from_fn(|| queue.pop().map(|Reverse(e)| e.node)).collect();
    assert_eq!(order, [3, 2, 1, 0, 4]);
}

#[test]
fn an_impossible_goal_in_a_cycle_expands_each_state_once() {
    // Never two places at once, though each on its own can be reached.
    let outcome = rooms("at(a) at(c)").plan(&forward());
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::SearchExhausted
    );
    assert_eq!(counts(&outcome).0, 3);
    assert!(!diagnostics(&outcome).plan_length_bound_pruned());
}

#[test]
fn a_dead_end_counts_as_created_only() {
    // Burning the only log leaves nothing to build with, even when deletes are ignored.
    let world = world(
        "log",
        [
            op("Burn", "log", "warm", "log", 1.0),
            op("Build", "log", "hut", "", 5.0),
        ],
        "warm hut",
    );
    let outcome = world.plan(&forward());
    assert_eq!(steps(&outcome), ["Build", "Burn"]);
    // The start and the state after `Build` are expanded. The state after `Burn` is created,
    // and it is found dead before it could be expanded.
    assert_eq!(counts(&outcome), (2, 4));
}

#[test]
fn conditions_that_share_a_variable_need_one_object() {
    let world = world(
        "tree(oak) log(birch)",
        [
            op("Fell ?t", "tree(?t)", "felled(?t)", "tree(?t)", 1.0),
            op("Split ?t", "felled(?t)", "log(?t)", "", 1.0),
        ],
        "log(?x) felled(?x)",
    );
    assert_eq!(steps(&world.plan(&forward())), ["Fell oak", "Split oak"]);
}

#[test]
fn two_parameters_may_name_one_object() {
    let pair = op("Pair ?a ?b", "loose(?a) loose(?b)", "tied", "", 1.0);
    let outcome = world("loose(rope)", [pair], "tied").plan(&forward());
    assert_eq!(steps(&outcome), ["Pair rope rope"]);
}

#[test]
fn an_add_wins_over_a_delete_of_the_same_step() {
    let refresh = op("Refresh ?x", "old(?x)", "old(?x) new(?x)", "old(?x)", 1.0);
    let outcome = world("old(a)", [refresh], "old(a) new(a)").plan(&forward());
    assert_eq!(steps(&outcome), ["Refresh a"]);
}

#[test]
fn a_cheap_route_that_is_too_long_does_not_hide_the_short_one() {
    let world = world(
        "s",
        [
            op("One", "s", "half", "s", 1.0),
            op("Two", "half", "mid", "half", 1.0),
            op("Leap", "s", "mid", "s", 5.0),
            op("Last", "mid", "done", "", 1.0),
        ],
        "done",
    );
    let free = world.plan(&forward());
    assert_eq!(steps(&free), ["One", "Two", "Last"]);

    let limited = world.plan(&forward().with_max_plan_length(Some(2)));
    assert_eq!(steps(&limited), ["Leap", "Last"]);
    assert!(diagnostics(&limited).plan_length_bound_pruned());

    let none = world.plan(&forward().with_max_plan_length(Some(1)));
    assert_eq!(failure(&none).kind(), PlanningFailureKind::SearchExhausted);
    assert!(diagnostics(&none).plan_length_bound_pruned());
}

#[test]
fn a_sum_past_the_largest_cost_is_the_largest_cost() {
    let world = world(
        "s",
        [
            op("One", "s", "mid", "s", f64::MAX),
            op("Two", "mid", "done", "", f64::MAX),
        ],
        "done",
    );
    for options in [forward(), forward_fast()] {
        let outcome = world.plan(&options);
        assert_eq!(steps(&outcome), ["One", "Two"]);
        assert_eq!(cost(&outcome).to_bits(), f64::MAX.to_bits());
    }
}

#[test]
fn the_iteration_cap_is_compared_just_before_an_expansion() {
    let world = rooms("at(c)");
    // The goal state is popped after two expansions, and is returned at a cap of two.
    let outcome = world.plan(&forward().with_max_iterations(Some(2)));
    assert_eq!(counts(&outcome).0, 2);
    assert_eq!(steps(&outcome).len(), 2);

    let short = world.plan(&forward().with_max_iterations(Some(1)));
    assert_eq!(
        failure(&short).kind(),
        PlanningFailureKind::IterationLimitReached
    );
    assert_eq!(counts(&short).0, 1);

    // A queue that empties at the cap is still a search that ended.
    let impossible = rooms("at(a) at(c)").plan(&forward().with_max_iterations(Some(3)));
    assert_eq!(
        failure(&impossible).kind(),
        PlanningFailureKind::SearchExhausted
    );
}

#[test]
fn the_created_node_limit_trips_on_the_node_past_it() {
    let world = rooms("at(c)");
    let (_, created) = counts(&world.plan(&forward()));
    let at = |limit| world.plan(&forward().with_max_nodes_created(Some(limit)));
    assert!(at(created).is_ok());
    for limit in 0..created {
        let outcome = at(limit);
        assert_eq!(
            failure(&outcome).kind(),
            PlanningFailureKind::NodeLimitReached
        );
        assert_eq!(counts(&outcome).1, limit);
    }
}

#[test]
fn the_search_checks_cancellation_and_the_timeout() {
    // The clock is read at every check. A run's checks are the same each time, so stopping it
    // at each reading in turn visits every checkpoint.
    let world = rooms("at(a) at(c)");
    let full = TickingClock::new(None);
    let day = Some(Duration::from_secs(86_400));
    let whole = world.plan(
        &forward()
            .with_timeout(day)
            .with_clock(Arc::clone(&full) as _),
    );
    let readings = full.readings.load(Atomic::Relaxed);
    let mut stopped_after_an_expansion = false;
    for at in 1..readings - 1 {
        let limit = Some(Duration::from_millis(at));
        let options = forward()
            .with_timeout(limit)
            .with_clock(TickingClock::new(None));
        let outcome = world.plan(&options);
        assert_eq!(
            failure(&outcome).kind(),
            PlanningFailureKind::TimeoutReached,
            "at reading {at} of {readings}"
        );
        assert!(counts(&outcome) <= counts(&whole));
        stopped_after_an_expansion |= counts(&outcome).0 > 0;
    }
    assert!(stopped_after_an_expansion);

    let token = CancellationToken::new();
    token.cancel();
    let outcome = world.plan(&forward().with_cancellation(token));
    assert_eq!(failure(&outcome).kind(), PlanningFailureKind::Cancelled);
}

#[test]
fn a_plan_step_lists_its_facts_as_the_operator_does() {
    let outcome = world(
        "mature(oak) hasAxe",
        [op(
            "Chop ?t",
            "mature(?t) hasAxe",
            "log(?t) felled(?t)",
            "mature(?t)",
            4.0,
        )],
        "log(oak)",
    )
    .plan(&forward());
    let plan = outcome.unwrap().plan().clone();
    let step = &plan.steps()[0];
    let listed = |list: &[GroundFact]| list.iter().map(ToString::to_string).collect::<Vec<_>>();
    assert_eq!(listed(step.preconditions()), ["mature(oak)", "hasAxe"]);
    assert_eq!(listed(step.add_list()), ["log(oak)", "felled(oak)"]);
    assert_eq!(listed(step.delete_list()), ["mature(oak)"]);
}

// --- interchangeable objects ---

fn trees(count: usize, chop: OperatorSchema, goal: &str) -> World {
    let start = format!("axe {}", many("tree", count));
    let saw = op("Saw ?t", "log(?t)", "plank(?t)", "log(?t)", 1.0);
    world(&start, [chop, saw], goal)
}

fn chop() -> OperatorSchema {
    op("Chop ?t", "axe tree(?t)", "log(?t)", "tree(?t)", 1.0)
}

#[test]
fn more_trees_of_the_same_kind_cost_no_more_nodes() {
    let few = trees(10, chop(), "log(?a) plank(?b)").plan(&forward());
    let many = trees(300, chop(), "log(?a) plank(?b)").plan(&forward());
    assert_eq!(cost(&few).to_bits(), 3.0_f64.to_bits());
    assert_eq!(cost(&many).to_bits(), 3.0_f64.to_bits());
    assert_eq!(counts(&few), counts(&many));
}

#[test]
fn an_object_that_the_goal_names_is_not_interchangeable() {
    let outcome = trees(20, chop(), "log(t7)").plan(&forward());
    assert_eq!(steps(&outcome), ["Chop t7"]);
}

#[test]
fn an_object_that_a_cost_function_receives_is_not_interchangeable() {
    let far = priced(chop(), |arguments, _| {
        match arguments.get("t").known().unwrap().to_string().as_str() {
            "t0" => 9.0,
            "t1" => 2.0,
            _ => 5.0,
        }
    });
    let outcome = trees(3, far, "log(?a)").plan(&forward());
    assert_eq!(steps(&outcome), ["Chop t1"]);
    assert_eq!(cost(&outcome).to_bits(), 2.0_f64.to_bits());
}

// --- diagnostics ---

#[test]
fn the_closest_state_misses_the_fewest_conditions_and_the_earliest_wins_a_tie() {
    let world = world(
        "a",
        [op("P", "a", "p b", "a", 1.0), op("Q", "a", "q b", "a", 5.0)],
        "q p",
    );
    let outcome = world.plan(&forward());
    let found = diagnostics(&outcome);
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::SearchExhausted
    );
    // After `P` and after `Q` one condition is missing, but both are dead ends, so only the start
    // was expanded, and it misses both. They come in canonical order.
    assert_eq!(found.closest_goal_set(), facts("p q"));
    assert_eq!(found.closest_partial_plan_length(), 0);

    let outcome = rooms("at(a) at(c)").plan(&forward());
    let found = diagnostics(&outcome);
    // The start and the state at `c` each miss one condition, and the start came first.
    assert_eq!(found.closest_goal_set(), facts("at(c)"));
    assert_eq!(found.closest_partial_plan_length(), 0);

    let outcome = rooms("at(b) at(c)").plan(&forward());
    let found = diagnostics(&outcome);
    assert_eq!(found.closest_goal_set(), facts("at(c)"));
    assert_eq!(found.closest_partial_plan_length(), 1);
}

#[test]
fn an_observer_gets_no_event() {
    let events = Arc::new(AtomicUsize::new(0));
    let seen = Arc::clone(&events);
    let observed = |options: PlannerOptions| {
        let seen = Arc::clone(&seen);
        options.with_observer(Some(Arc::new(move |_| {
            seen.fetch_add(1, Atomic::Relaxed);
        })))
    };
    let world = rooms("at(c)");
    for options in [forward(), forward_fast()] {
        let plain = world.plan(&options);
        let watched = world.plan(&observed(options));
        assert_eq!(steps(&watched), steps(&plain));
        assert_eq!(counts(&watched), counts(&plain));
    }
    assert_eq!(events.load(Atomic::Relaxed), 0);
    // The same observer hears the backward search, so silence above means something.
    let backward = PlannerOptions::default().with_strategy(BackwardSettings::default());
    assert!(world.plan(&observed(backward)).is_ok());
    assert!(events.load(Atomic::Relaxed) > 0);
}

// --- generated worlds against an exhaustive search ---

/// xorshift64*, seeded by the world's number, so that a failure names a world to run again.
struct Random(u64);

impl Random {
    fn below(&mut self, limit: usize) -> usize {
        self.0 ^= self.0 >> 12;
        self.0 ^= self.0 << 25;
        self.0 ^= self.0 >> 27;
        let drawn = self.0.wrapping_mul(0x2545_F491_4F6C_DD1D) >> 33;
        usize::try_from(drawn).unwrap() % limit
    }

    fn percent(&mut self, chance: usize) -> bool {
        self.below(100) < chance
    }

    fn pick<'a>(&mut self, from: &[&'a str]) -> &'a str {
        from[self.below(from.len())]
    }
}

const PREDICATES: [(&str, usize); 5] = [("p", 1), ("q", 1), ("r", 2), ("s", 0), ("u", 1)];

fn random_fact(random: &mut Random, terms: &[&str]) -> String {
    let (name, arity) = PREDICATES[random.below(PREDICATES.len())];
    let args: Vec<&str> = (0..arity).map(|_| random.pick(terms)).collect();
    if args.is_empty() {
        name.to_string()
    } else {
        format!("{name}({})", args.join(","))
    }
}

fn random_facts(random: &mut Random, count: usize, terms: &[&str]) -> Vec<String> {
    (0..count).map(|_| random_fact(random, terms)).collect()
}

/// A small world of whole costs. `m0`, `m1` and `m2` hold the same facts in most worlds, and
/// nothing names them there, so they are interchangeable.
fn random_world(seed: u64) -> World {
    let random = &mut Random(seed.wrapping_mul(0x9E37_79B9_7F4A_7C15) | 1);
    let alike = random.percent(70);
    let named: &[&str] = if alike { &["a"] } else { &["a", "m0", "m1"] };
    let mut start = Vec::new();
    for _ in 0..=random.below(3) {
        let fact = random_fact(random, &["a", "m"]);
        for member in ["m0", "m1", "m2"] {
            start.push(fact.replace('m', member));
        }
    }
    if !alike {
        start.extend(random_facts(random, 1, named));
    }

    let mut operators = Vec::new();
    for number in 0..=random.below(4) {
        let needs = {
            let count = 1 + random.below(2);
            random_facts(random, count, &["?x", "?y", "?x", "?y", named[0]])
        };
        let bound: Vec<&str> = ["?x", "?y"]
            .into_iter()
            .filter(|v| needs.iter().any(|need| need.contains(v)))
            .collect();
        let mut terms = bound.clone();
        terms.extend(if random.percent(20) {
            named
        } else {
            &named[..1]
        });
        let count = 1 + random.below(2);
        let adds = random_facts(random, count, &terms);
        let mut deletes: Vec<String> = needs
            .iter()
            .filter(|_| random.percent(45))
            .cloned()
            .collect();
        if random.percent(20) {
            deletes.extend(random_facts(random, 1, &terms));
        }
        // Now and then a variable of the preconditions is not a parameter.
        let parameters: Vec<&str> = bound
            .iter()
            .filter(|_| random.percent(85))
            .copied()
            .collect();
        let schema = op(
            &format!("Op{number} {}", parameters.join(" ")),
            &needs.join(" "),
            &adds.join(" "),
            &deletes.join(" "),
            [0.0, 1.0, 1.0, 2.0, 3.0][random.below(5)],
        );
        operators.push(if random.percent(15) {
            priced(schema, |arguments, _| {
                let text: String = (0..arguments.len())
                    .map(|i| arguments.at(i).known().unwrap().to_string())
                    .collect();
                f64::from(text.bytes().map(u32::from).sum::<u32>() % 4)
            })
        } else {
            schema
        });
    }
    let count = 1 + random.below(3);
    let goal = random_facts(random, count, &["?x", "?z", "?x", named[0]]);
    world(&start.join(" "), operators, &goal.join(" "))
}

/// The world has more states than the exhaustive search lists.
struct TooLarge;

/// The least cost of reaching the goal within `max_length` steps, or `None` when it cannot be
/// reached: every step that matches is applied to every state, layer by layer.
fn exhaustive(world: &World, max_length: Option<usize>) -> Result<Option<f64>, TooLarge> {
    let mut costs: HashMap<State, f64> = HashMap::from([(world.start.clone(), 0.0)]);
    let mut moves: HashMap<State, Vec<(State, f64)>> = HashMap::new();
    let mut length = 0;
    while max_length != Some(length) {
        let mut next = costs.clone();
        let mut changed = false;
        for (from, reached) in &costs {
            let moves = moves
                .entry(from.clone())
                .or_insert_with(|| all_moves(world, from));
            for (to, price) in moves {
                let total = reached + *price;
                if next.get(to).is_none_or(|&known| total < known) {
                    next.insert(to.clone(), total);
                    changed = true;
                }
            }
        }
        if next.len() > 400 {
            return Err(TooLarge);
        }
        costs = next;
        length += 1;
        if !changed {
            break;
        }
    }
    let goals = costs
        .iter()
        .filter(|(state, _)| world.goal.is_satisfied_by(state).is_some());
    Ok(goals.map(|(_, &cost)| cost).min_by(f64::total_cmp))
}

fn all_moves(world: &World, from: &State) -> Vec<(State, f64)> {
    let mut moves = Vec::new();
    for schema in world.schemas.schemas() {
        let mut bindings = vec![Substitution::EMPTY];
        for need in schema.preconditions() {
            bindings = bindings
                .iter()
                .flat_map(|binding| {
                    from.matches_unordered(need, binding)
                        .map(|found| found.bindings)
                })
                .collect();
        }
        for binding in bindings {
            let holds = |comparison: &Comparison| comparison.holds_under(&binding);
            let adds: Option<Vec<GroundFact>> = schema
                .add_list()
                .iter()
                .map(|effect| ground_effect(effect, &binding))
                .collect();
            let Some(adds) = adds.filter(|_| schema.comparisons().iter().all(holds)) else {
                continue;
            };
            let deletes = schema.delete_list().iter();
            let deletes = deletes.map(|fact| binding.apply_fact(fact).to_ground().unwrap());
            let to = from.apply(deletes, adds);
            moves.push((to, schema.price(&binding, &world.start).value()));
        }
    }
    moves
}

/// The fact that the effect adds, or `None` when a sum gives no number.
fn ground_effect(effect: &Effect, binding: &Substitution) -> Option<GroundFact> {
    let constant = |term: &Term| {
        let carrier = Fact::new("carrier", [term.clone()]).unwrap();
        let ground = binding.apply_fact(&carrier).to_ground().unwrap();
        ground.args()[0].clone()
    };
    match effect {
        Effect::Fact(fact) => Some(binding.apply_fact(fact).to_ground().unwrap()),
        Effect::Computed(computed) => {
            let args: Option<Vec<Constant>> = computed
                .args()
                .iter()
                .map(|arg| match arg {
                    EffectArgument::Term(term) => Some(constant(term)),
                    EffectArgument::Sum(sum) => sum
                        .evaluate(|variable| Some(constant(&variable.clone().into())))
                        .map(|number| number.constant().clone()),
                })
                .collect();
            Some(GroundFact::new(computed.functor(), args?).unwrap())
        }
    }
}

#[test]
fn generated_worlds_agree_with_an_exhaustive_search() {
    let (mut solved, mut impossible, mut limited, mut skipping) = (0, 0, 0, 0);
    for seed in 0..6_000 {
        let world = random_world(seed);
        if world.goal.is_satisfied_by(&world.start).is_some() {
            continue;
        }
        let max_length = [None, Some(1), Some(2), Some(4)][usize::try_from(seed % 4).unwrap()];
        let Ok(least) = exhaustive(&world, max_length) else {
            continue;
        };
        for (options, estimate) in [(forward(), Estimate::Max), (forward_fast(), Estimate::Sum)] {
            let options = options.with_max_plan_length(max_length);
            let outcome = world.plan(&options);
            let untouched = world.plan_without_alike(&options, estimate);
            skipping += u32::from(counts(&outcome) != counts(&untouched));
            for outcome in [&outcome, &untouched] {
                match (outcome, least) {
                    (Ok(success), Some(least)) => {
                        let plan = success.plan();
                        let label = format!("world {seed}, {estimate:?}");
                        assert_eq!(plan.validate(&world.start), PlanValidity::Valid, "{label}");
                        assert!(
                            max_length.is_none_or(|max| plan.steps().len() <= max),
                            "{label}"
                        );
                        let sum: f64 = plan.steps().iter().map(|step| step.cost().value()).sum();
                        assert_eq!(cost(outcome).to_bits(), sum.to_bits(), "{label}");
                        if estimate == Estimate::Max {
                            assert_eq!(cost(outcome).to_bits(), least.to_bits(), "{label}");
                        }
                        solved += 1;
                        limited += u32::from(max_length.is_some());
                    }
                    (Err(failure), None) => {
                        assert_eq!(
                            failure.kind(),
                            PlanningFailureKind::SearchExhausted,
                            "world {seed}"
                        );
                        impossible += 1;
                    }
                    (found, _) => panic!(
                        "world {seed}, {estimate:?}: the least cost is {least:?}, and the \
                         planner says {found:?}"
                    ),
                }
            }
        }
    }
    // The generator still makes worlds that try each rule.
    assert!(solved > 1_000, "{solved} solved");
    assert!(impossible > 1_000, "{impossible} impossible");
    assert!(limited > 500, "{limited} with a length limit");
    assert!(skipping > 100, "{skipping} where a step was skipped");
}

#[test]
fn the_order_of_the_start_facts_changes_nothing() {
    for seed in 0..1_500 {
        let mut world = random_world(seed);
        let first = world.plan(&forward());
        let mut facts: Vec<GroundFact> = world.start.facts().cloned().collect();
        let distinct: HashSet<&GroundFact> = facts.iter().collect();
        assert_eq!(distinct.len(), facts.len());
        facts.reverse();
        world.start = State::from_facts(facts);
        let second = world.plan(&forward());
        assert_eq!(counts(&first), counts(&second), "world {seed}");
        assert_eq!(first.is_ok(), second.is_ok(), "world {seed}");
        if first.is_ok() {
            assert_eq!(steps(&first), steps(&second), "world {seed}");
        }
    }
}

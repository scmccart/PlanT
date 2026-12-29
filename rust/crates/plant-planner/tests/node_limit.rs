//! The created-node limit and the bounds checked inside an expansion (`created-node-limit`:
//! `specs/regressive-planning`, `specs/search-observation`). Every test names the spec scenario it
//! covers. The scenario corpus pins the same edge as data; these tests cover what a corpus file
//! cannot express: an observer that cancels, a clock that moves, and the events themselves.
//!
//! The central world is `Fill`: no facts, one schema with no parameters and no preconditions that
//! adds `done`, `p(a)` and `p(b)`, and the goal `[done, p(?v1), ..., p(?vn)]`. `done` is the
//! selected condition (it has one candidate and `p/1` has two). Its one regress walks the `n`
//! remaining conditions, each of which can be discharged by `p(a)`, discharged by `p(b)`, or kept,
//! so it has `3^n` children, none rejected, and the first child has no open conditions.

#[path = "corpus/mod.rs"]
mod corpus;
#[path = "trace/mod.rs"]
mod trace;

use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use corpus::backward::{backward, is_backward, with_settings};
use corpus::files::{collect_scenario_files, corpus_root};
use corpus::model::{Expectation, Scenario};
use corpus::ordering::compare_canonical;
use corpus::validate::load_scenario_file;
use plant_fact_store::{CandidateOrdering, State};
use plant_planner::{
    CancellationToken, Clock, Goal, OperatorSchema, PlannerOptions, PlanningDiagnostics,
    PlanningFailure, PlanningFailureKind, PlanningSuccess, RejectionReason, SchemaSet, SearchEvent,
    SearchMove, plan,
};
use plant_unification::{Constant, Fact, GroundFact, Term, Variable};
use trace::{Numbering, encode_trace, load_scenario};

type Outcome = Result<PlanningSuccess, PlanningFailure>;
type Events = Arc<Mutex<Vec<SearchEvent>>>;

// --- worlds ---------------------------------------------------------------------------------

struct World {
    state: State,
    schemas: SchemaSet,
    goal: Goal,
}

impl World {
    fn plan(&self, options: &PlannerOptions) -> Outcome {
        plan(&self.state, &self.schemas, &self.goal, options)
    }
}

fn constant(value: &str) -> Term {
    Term::Constant(Constant::str(value).unwrap())
}

fn variable(name: &str) -> Variable {
    Variable::new(name).unwrap()
}

fn var(name: &str) -> Term {
    Term::Variable(variable(name))
}

fn fact(functor: &str, args: impl IntoIterator<Item = Term>) -> Fact {
    Fact::new(functor, args).unwrap()
}

fn ground(functor: &str, args: &[&str]) -> GroundFact {
    GroundFact::new(functor, args.iter().map(|arg| Constant::str(arg).unwrap())).unwrap()
}

fn schema(
    name: &str,
    parameters: &[&str],
    preconditions: Vec<Fact>,
    add: Vec<Fact>,
    delete: Vec<Fact>,
) -> OperatorSchema {
    OperatorSchema::new(
        name,
        parameters.iter().map(|parameter| variable(parameter)),
        preconditions,
        add,
        delete,
    )
    .unwrap()
}

/// The `Fill` world with `n` conditions `p(?v1)` to `p(?vn)` beside `done`.
fn fill_world(n: usize) -> World {
    let fill = schema(
        "Fill",
        &[],
        vec![],
        vec![
            fact("done", []),
            fact("p", [constant("a")]),
            fact("p", [constant("b")]),
        ],
        vec![],
    );
    let mut conditions = vec![fact("done", [])];
    conditions.extend((1..=n).map(|index| fact("p", [var(&format!("v{index}"))])));
    World {
        state: State::empty(),
        schemas: SchemaSet::create([fill]).unwrap(),
        goal: Goal::of(conditions),
    }
}

/// Two schemas, `Mark(?x)` (adds `marked(?x)`, deletes `ready`) and `Ready` (adds `ready`, deletes
/// `marked(a)`), no facts, goal `[marked(a), ready]`. Whichever condition is selected, its only
/// candidate deletes the other, still-open condition, so every candidate is rejected.
fn mark_ready_world() -> World {
    let mark = schema(
        "Mark",
        &["x"],
        vec![],
        vec![fact("marked", [var("x")])],
        vec![fact("ready", [])],
    );
    let ready = schema(
        "Ready",
        &[],
        vec![],
        vec![fact("ready", [])],
        vec![fact("marked", [constant("a")])],
    );
    World {
        state: State::empty(),
        schemas: SchemaSet::create([mark, ready]).unwrap(),
        goal: Goal::of([fact("marked", [constant("a")]), fact("ready", [])]),
    }
}

/// Goal `[g]` with five schemas that each add `g`. Under `max_plan_length` 0 every one of them is
/// rejected for the plan-length limit.
fn five_rejections_world() -> World {
    let schemas = (1..=5).map(|index| {
        schema(
            &format!("G{index}"),
            &[],
            vec![],
            vec![fact("g", [])],
            vec![],
        )
    });
    World {
        state: State::empty(),
        schemas: SchemaSet::create(schemas).unwrap(),
        goal: Goal::of([fact("g", [])]),
    }
}

/// ADR-0005's world from the corpus scenario `unground-solution-keeps-searching`. `Explore(?to)`
/// at cost 1 reaches a solution first, but `?to` never grounds, so that solution is skipped. Node
/// numbers: the root is 0, `Explore` 1, `VisitKnown` 2, the unground solution 3, and the plan's
/// solution 4.
fn unground_world() -> World {
    let explore = schema(
        "Explore",
        &["to"],
        vec![fact("hasMap", [])],
        vec![fact("visited", [var("to")])],
        vec![],
    );
    let visit_known = schema(
        "VisitKnown",
        &["x"],
        vec![fact("known", [var("x")])],
        vec![fact("visited", [var("x")])],
        vec![],
    )
    .with_cost(plant_planner::ActionCost::Static(
        plant_planner::Cost::new(5.0).unwrap(),
    ));
    World {
        state: State::from_facts([ground("hasMap", &[]), ground("known", &["a"])]),
        schemas: SchemaSet::create([explore, visit_known]).unwrap(),
        goal: Goal::of([fact("visited", [var("s")])]),
    }
}

/// Goal `[a, b]` with `A` adding `a` and `B` adding `b`. The two conditions are tied for
/// selection, so with `branch_over_tied_conditions` both are selected in one expansion.
fn tied_world() -> World {
    let add_a = schema("A", &[], vec![], vec![fact("a", [])], vec![]);
    let add_b = schema("B", &[], vec![], vec![fact("b", [])], vec![]);
    World {
        state: State::empty(),
        schemas: SchemaSet::create([add_a, add_b]).unwrap(),
        goal: Goal::of([fact("a", []), fact("b", [])]),
    }
}

/// Facts `p(a)`, `p(b)`, `p(c)`, the schema `Use(?x)` (needs `p(?x)`, adds `done`) and the goal
/// `[done]`. Node 0 is the root, node 1 regresses `Use`, and expanding node 1 resolves `p(?x)`
/// against three facts: nodes 2, 3 and 4.
fn resolve_world() -> World {
    let use_schema = schema(
        "Use",
        &["x"],
        vec![fact("p", [var("x")])],
        vec![fact("done", [])],
        vec![],
    );
    World {
        state: State::from_facts([
            ground("p", &["a"]),
            ground("p", &["b"]),
            ground("p", &["c"]),
        ]),
        schemas: SchemaSet::create([use_schema]).unwrap(),
        goal: Goal::of([fact("done", [])]),
    }
}

// --- observation helpers ----------------------------------------------------------------------

/// Time that moves only when a test moves it.
struct FakeClock {
    start: Instant,
    elapsed_ms: AtomicU64,
}

impl FakeClock {
    fn new() -> Arc<Self> {
        Arc::new(Self {
            start: Instant::now(),
            elapsed_ms: AtomicU64::new(0),
        })
    }

    fn advance_ms(&self, by: u64) {
        self.elapsed_ms.fetch_add(by, Ordering::Relaxed);
    }
}

impl Clock for FakeClock {
    fn now(&self) -> Instant {
        self.start + Duration::from_millis(self.elapsed_ms.load(Ordering::Relaxed))
    }
}

/// Records every event, then lets `hook` look at all the events so far, the one just delivered
/// last.
fn observed(
    options: PlannerOptions,
    hook: impl Fn(&[SearchEvent]) + Send + Sync + 'static,
) -> (PlannerOptions, Events) {
    let events: Events = Arc::new(Mutex::new(Vec::new()));
    let sink = Arc::clone(&events);
    let options = options.with_observer(Some(Arc::new(move |event: &SearchEvent| {
        let mut events = sink.lock().unwrap();
        events.push(event.clone());
        hook(&events);
    })));
    (options, events)
}

fn recorded(options: PlannerOptions) -> (PlannerOptions, Events) {
    observed(options, |_| {})
}

/// The node of the most recent node-creation event, if the event just delivered is one.
fn created_node(events: &[SearchEvent]) -> Option<u64> {
    match events.last() {
        Some(SearchEvent::NodeCreated { node, .. }) => Some(*node),
        _ => None,
    }
}

fn count_created(events: &[SearchEvent]) -> u64 {
    let count = events
        .iter()
        .filter(|event| matches!(event, SearchEvent::NodeCreated { .. }))
        .count();
    u64::try_from(count).unwrap()
}

fn count_rejected(events: &[SearchEvent]) -> usize {
    events
        .iter()
        .filter(|event| matches!(event, SearchEvent::CandidateRejected { .. }))
        .count()
}

fn count_expanded(events: &[SearchEvent]) -> u64 {
    let count = events
        .iter()
        .filter(|event| matches!(event, SearchEvent::NodeExpanded { .. }))
        .count();
    u64::try_from(count).unwrap()
}

fn diagnostics(outcome: &Outcome) -> &PlanningDiagnostics {
    match outcome {
        Ok(success) => success.diagnostics(),
        Err(failure) => failure.diagnostics(),
    }
}

fn failure_of(outcome: Outcome) -> PlanningFailure {
    match outcome {
        Ok(success) => panic!("expected a failure, got the plan {}", success.plan()),
        Err(failure) => failure,
    }
}

/// The limit trips only inside the first expansion of a `Fill` world, so the failure's shape is
/// the same for every limit: one node expanded, `limit` nodes created.
fn assert_limit_reached(failure: &PlanningFailure, created: u64) {
    assert_eq!(failure.kind(), PlanningFailureKind::NodeLimitReached);
    assert_eq!(failure.diagnostics().nodes_created(), created);
    assert_eq!(failure.diagnostics().nodes_expanded(), 1);
    assert!(failure.ungrounded().is_none());
}

fn with_limit(limit: Option<u64>) -> PlannerOptions {
    backward().with_max_nodes_created(limit)
}

// --- Requirement: The created-node limit is on by default --------------------------------------

#[test]
fn scenario_default_options_stop_a_531441_child_expansion_at_200000_nodes() {
    // `Fill` with twelve conditions: 3^12 = 531,441 children. Planned with no options set.
    let world = fill_world(12);
    let failure = failure_of(world.plan(&backward()));
    assert_limit_reached(&failure, 200_000);
}

#[test]
fn the_library_default_is_200000_and_the_iteration_cap_is_unchanged() {
    let options = backward();
    assert_eq!(options.max_nodes_created(), Some(200_000));
    assert_eq!(options.max_iterations(), Some(20_000));
}

#[test]
fn scenario_the_host_sets_another_limit_50() {
    let failure = failure_of(fill_world(5).plan(&with_limit(Some(50))));
    assert_limit_reached(&failure, 50);
}

#[test]
fn scenario_the_host_removes_the_limit() {
    let outcome = fill_world(5).plan(&with_limit(None));
    let success = outcome.expect("no limit, so the search runs to its plan");
    assert_eq!(success.plan().steps().len(), 1);
    assert_eq!(success.plan().steps()[0].schema_name(), "Fill");
    assert_eq!(success.diagnostics().nodes_created(), 244);
    assert_eq!(success.diagnostics().nodes_expanded(), 2);
}

// --- Requirement: The created-node limit is exact ---------------------------------------------

#[test]
fn scenario_one_node_short_243_of_244() {
    let (options, events) = recorded(with_limit(Some(243)));
    let failure = failure_of(fill_world(5).plan(&options));

    assert_limit_reached(&failure, 243);
    // The first child has no open conditions, so a solution node was created, and the call still
    // fails: a stopped search does not look through the open list for a plan.
    assert_eq!(failure.diagnostics().closest_goal_set(), Vec::<Fact>::new());
    // The events count the same 243 nodes.
    assert_eq!(count_created(&events.lock().unwrap()), 243);
}

#[test]
fn scenario_exactly_enough_244_of_244() {
    let (options, events) = recorded(with_limit(Some(244)));
    let success = fill_world(5).plan(&options).expect("244 nodes are enough");

    assert_eq!(success.plan().steps().len(), 1);
    assert_eq!(success.plan().steps()[0].schema_name(), "Fill");
    assert_eq!(success.diagnostics().nodes_created(), 244);
    assert_eq!(success.diagnostics().nodes_expanded(), 2);
    assert_eq!(count_created(&events.lock().unwrap()), 244);
}

#[test]
fn a_limit_of_one_creates_the_root_and_fails_at_the_first_child() {
    let (options, events) = recorded(with_limit(Some(1)));
    let failure = failure_of(fill_world(5).plan(&options));

    assert_limit_reached(&failure, 1);
    // Root, its expansion, the selection of `done`; nothing follows the stop.
    let events = events.lock().unwrap();
    assert!(
        matches!(
            events.as_slice(),
            [
                SearchEvent::NodeCreated { node: 0, .. },
                SearchEvent::NodeExpanded { node: 0 },
                SearchEvent::ConditionSelected { node: 0, .. },
            ]
        ),
        "{events:?}"
    );
}

#[test]
fn scenario_a_limit_of_zero_fails_before_the_root_with_no_event() {
    let (options, events) = recorded(with_limit(Some(0)));
    let failure = failure_of(fill_world(5).plan(&options));

    assert_eq!(failure.kind(), PlanningFailureKind::NodeLimitReached);
    assert_eq!(failure.diagnostics().nodes_created(), 0);
    assert_eq!(failure.diagnostics().nodes_expanded(), 0);
    assert_eq!(*events.lock().unwrap(), []);
}

#[test]
fn a_limit_of_zero_is_reported_even_when_the_call_is_already_cancelled() {
    // The one place a cancelled call does not report `Cancelled` (design decision 1).
    let token = CancellationToken::new();
    token.cancel();
    let (options, events) = recorded(with_limit(Some(0)).with_cancellation(token));
    let failure = failure_of(fill_world(5).plan(&options));

    assert_eq!(failure.kind(), PlanningFailureKind::NodeLimitReached);
    assert_eq!(failure.diagnostics().nodes_created(), 0);
    assert_eq!(failure.diagnostics().nodes_expanded(), 0);
    assert_eq!(*events.lock().unwrap(), []);

    // Control: with room for the root, the same cancelled call reports the cancellation.
    let token = CancellationToken::new();
    token.cancel();
    let options = with_limit(Some(1)).with_cancellation(token);
    let failure = failure_of(fill_world(5).plan(&options));
    assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
}

#[test]
fn a_limit_of_zero_does_not_fail_a_goal_that_already_holds() {
    let world = World {
        state: State::from_facts([ground("done", &[])]),
        schemas: SchemaSet::create([]).unwrap(),
        goal: Goal::of([fact("done", [])]),
    };
    let success = world.plan(&with_limit(Some(0))).expect("no search runs");
    assert!(success.plan().is_empty());
    assert_eq!(success.diagnostics().nodes_created(), 0);
}

#[test]
fn scenario_a_rejected_candidate_does_not_trip_the_limit() {
    // Limit 1: the root is the one node created and every candidate of its expansion is rejected,
    // so the limit is never needed again and the search is exhausted rather than limited. A second
    // pass would need a root of its own.
    let (options, events) = recorded(with_settings(with_limit(Some(1)), |s| {
        s.with_max_selection_revisits(Some(0))
    }));
    let failure = failure_of(mark_ready_world().plan(&options));

    assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
    assert_eq!(failure.diagnostics().nodes_created(), 1);
    assert_eq!(failure.diagnostics().nodes_expanded(), 1);
    let events = events.lock().unwrap();
    assert!(
        count_rejected(&events) >= 1,
        "the world must really reject a candidate: {events:?}"
    );
    assert_eq!(count_created(&events), 1);
}

// --- Requirement: Nodes created are counted in every outcome ----------------------------------

#[test]
fn scenario_a_plan_reports_nodes_created() {
    let scenario = load_scenario(&corpus_root(), "firewood-basic").unwrap();
    let (options, events) = recorded(options_for(&scenario));
    let success = run(&scenario, &options).expect("firewood-basic has a plan");

    let created = success.diagnostics().nodes_created();
    assert!(created >= success.diagnostics().nodes_expanded());
    assert_eq!(created, count_created(&events.lock().unwrap()));
}

#[test]
fn scenario_goal_already_satisfied_reports_zero_nodes_created() {
    let scenario = load_scenario(&corpus_root(), "already-satisfied").unwrap();
    let (options, events) = recorded(options_for(&scenario));
    let success = run(&scenario, &options).expect("the goal already holds");

    assert!(success.plan().is_empty());
    assert_eq!(success.diagnostics().nodes_created(), 0);
    assert_eq!(success.diagnostics().nodes_expanded(), 0);
    assert_eq!(*events.lock().unwrap(), []);
}

/// Whether the tests that sweep the corpus use this scenario. A `schemaRejection` scenario never
/// plans. A scenario that expects `nodeLimitReached` is decided by the limit: it has no outcome to
/// compare once the limit is removed, two of them were written because they exhaust memory without
/// it, and recording every event of the larger ones would cost a test more than it tells. The
/// corpus runner checks those scenarios, and the `Fill` tests here count their events. A forward
/// strategy reports no events, and its limit is tested beside its own search.
fn plans_within_the_limit(scenario: &Scenario) -> bool {
    is_backward(&scenario.options)
        && !matches!(
            scenario.expectation,
            Expectation::SchemaRejection { .. }
                | Expectation::Failure {
                    failure_kind: PlanningFailureKind::NodeLimitReached,
                    ..
                }
        )
}

#[test]
fn nodes_created_equals_the_node_creation_events_in_every_outcome_of_every_corpus_scenario() {
    // Plans, exhaustion, the iteration cap and the unground failure all occur in the corpus.
    let mut checked = 0;
    let mut kinds = std::collections::BTreeSet::new();
    for (label, path) in collect_scenario_files(&corpus_root()) {
        let scenario = load_scenario_file(&path).unwrap();
        if !plans_within_the_limit(&scenario) {
            continue;
        }
        let (options, events) = recorded(options_for(&scenario));
        let outcome = run(&scenario, &options);
        let d = diagnostics(&outcome);
        assert_eq!(
            d.nodes_created(),
            count_created(&events.lock().unwrap()),
            "{label}"
        );
        assert!(d.nodes_created() >= d.nodes_expanded(), "{label}");
        kinds.insert(match &outcome {
            Ok(_) => "plan".to_string(),
            Err(failure) => format!("{:?}", failure.kind()),
        });
        checked += 1;
    }
    assert!(checked > 0);
    assert!(
        kinds.contains("plan") && kinds.contains("SearchExhausted"),
        "{kinds:?}"
    );
}

// --- Requirement: A limit that does not trip changes nothing ----------------------------------

/// Everything about an outcome except elapsed time. Variables are renumbered, because their real
/// numbers are process-wide and differ between any two calls.
fn summary(outcome: &Outcome) -> String {
    let result = match outcome {
        Ok(success) => format!("{:?}", success.plan()),
        Err(failure) => format!("{:?} {:?}", failure.kind(), failure.ungrounded()),
    };
    let d = diagnostics(outcome);
    format!(
        "{result}; expanded {}, created {}, closest {:?} at length {}",
        d.nodes_expanded(),
        d.nodes_created(),
        Numbering::default().facts(d.closest_goal_set()),
        d.closest_partial_plan_length(),
    )
}

/// The scenario's own options, made deterministic: the canonical candidate order, and a clock that
/// stands still.
fn options_for(scenario: &Scenario) -> PlannerOptions {
    with_settings(scenario.options.clone(), |s| {
        s.with_candidate_ordering(Some(CandidateOrdering::new(compare_canonical)))
    })
    .with_clock(FakeClock::new())
}

fn run(scenario: &Scenario, options: &PlannerOptions) -> Outcome {
    let schemas = SchemaSet::create(scenario.schemas.clone()).unwrap();
    plan(&scenario.initial_state, &schemas, &scenario.goal, options)
}

#[test]
fn scenario_existing_pins_hold_every_corpus_scenario_is_the_same_under_default_none_and_exact() {
    let mut compared = 0;
    for (label, path) in collect_scenario_files(&corpus_root()) {
        let scenario = load_scenario_file(&path).unwrap();
        if !plans_within_the_limit(&scenario) {
            continue;
        }
        let default = run(&scenario, &options_for(&scenario));
        let created = diagnostics(&default).nodes_created();
        let removed = run(
            &scenario,
            &options_for(&scenario).with_max_nodes_created(None),
        );
        // A limit equal to the nodes the call creates never trips: `created` pushes fit.
        let exact = run(
            &scenario,
            &options_for(&scenario).with_max_nodes_created(Some(created)),
        );

        assert_eq!(
            summary(&removed),
            summary(&default),
            "{label}: limit removed"
        );
        assert_eq!(
            summary(&exact),
            summary(&default),
            "{label}: limit {created}"
        );
        compared += 1;
    }
    assert!(compared > 0);
}

#[test]
fn a_limit_that_does_not_trip_changes_nothing_in_the_fill_world() {
    let world = fill_world(5);
    let default = world.plan(&backward());
    let removed = world.plan(&with_limit(None));
    assert_eq!(summary(&removed), summary(&default));
    assert_eq!(diagnostics(&default).nodes_created(), 244);
}

// --- Requirement: A regress examines its discharge branches one at a time ---------------------

#[test]
fn scenario_a_regress_far_wider_than_the_limit_13_conditions() {
    // 3^13 = 1,594,323 discharge branches, limit 10.
    let (options, events) = recorded(with_limit(Some(10)));
    let failure = failure_of(fill_world(13).plan(&options));

    assert_limit_reached(&failure, 10);
    assert_eq!(count_created(&events.lock().unwrap()), 10);
}

#[test]
fn a_regress_of_3_to_the_20_branches_returns_at_once_under_a_limit_of_10() {
    // 3^20 = 3,486,784,401 branches. Only a walk that yields one branch at a time can return
    // here: a walk that builds the list of branches first needs a list of that length before it
    // pushes the first child, and does not finish in any time or memory a test can afford.
    let failure = failure_of(fill_world(20).plan(&with_limit(Some(10))));
    assert_limit_reached(&failure, 10);
}

#[test]
fn scenario_order_is_unchanged_nine_children_of_a_two_condition_regress() {
    // `Fill` with `[done, p(?v1), p(?v2)]`. The walk visits `p(?v1)` then `p(?v2)` (canonical
    // order: equal functor and arity, then variables by name). For each, in this order: discharged
    // by `p(a)`, discharged by `p(b)`, kept. The first condition is the most significant, so the
    // children are, with node 0 the root:
    //
    //   node  p(?v1)  p(?v2)    open after          supplied (open ones first, in order)
    //   1     a       a         []                  [p(a), p(a)]
    //   2     a       b         []                  [p(a), p(b)]
    //   3     a       kept      [p(?v2)]            [p(a)]
    //   4     b       a         []                  [p(b), p(a)]
    //   5     b       b         []                  [p(b), p(b)]
    //   6     b       kept      [p(?v2)]            [p(b)]
    //   7     kept    a         [p(?v1)]            [p(a)]
    //   8     kept    b         [p(?v1)]            [p(b)]
    //   9     kept    kept      [p(?v1), p(?v2)]    []
    let expected: [(u64, &[&str], &[&str]); 9] = [
        (1, &[], &["p(a)", "p(a)"]),
        (2, &[], &["p(a)", "p(b)"]),
        (3, &["p(?v2)"], &["p(a)"]),
        (4, &[], &["p(b)", "p(a)"]),
        (5, &[], &["p(b)", "p(b)"]),
        (6, &["p(?v2)"], &["p(b)"]),
        (7, &["p(?v1)"], &["p(a)"]),
        (8, &["p(?v1)"], &["p(b)"]),
        (9, &["p(?v1)", "p(?v2)"], &[]),
    ];

    let (options, events) = recorded(with_limit(None));
    let success = fill_world(2)
        .plan(&options)
        .expect("the first child is a plan");
    assert_eq!(success.diagnostics().nodes_created(), 10);

    let events = events.lock().unwrap();
    let mut numbering = Numbering::default();
    let children: Vec<_> = events
        .iter()
        .filter_map(|event| match event {
            SearchEvent::NodeCreated {
                node,
                parent: Some(parent),
                r#move:
                    Some(SearchMove::Regressed {
                        operator_name,
                        supplied,
                        ..
                    }),
                open,
                ..
            } => {
                assert_eq!((*parent, operator_name.as_str()), (0, "Fill"));
                Some((*node, numbering.facts(open), numbering.facts(supplied)))
            }
            _ => None,
        })
        .collect();
    let expected: Vec<_> = expected
        .iter()
        .map(|(node, open, supplied)| {
            (
                *node,
                open.iter().map(ToString::to_string).collect::<Vec<_>>(),
                supplied.iter().map(ToString::to_string).collect::<Vec<_>>(),
            )
        })
        .collect();
    assert_eq!(children, expected);
}

// --- Requirement: A stop inside an expansion reports the search so far ------------------------

#[test]
fn scenario_counts_at_the_stop_one_expanded_and_created_equal_to_the_limit() {
    for limit in [1_u64, 2, 50, 243] {
        let failure = failure_of(fill_world(5).plan(&with_limit(Some(limit))));
        assert_limit_reached(&failure, limit);
    }
}

#[test]
fn scenario_a_solution_node_waiting_on_the_open_list_is_not_returned() {
    // Child 1 of the single expansion has no open conditions. A limit of 2 creates exactly the
    // root and that child, then trips on the second child. The open list holds a solution node,
    // and the planner still returns the failure.
    let (options, events) = recorded(with_limit(Some(2)));
    let failure = failure_of(fill_world(5).plan(&options));

    assert_limit_reached(&failure, 2);
    assert_eq!(failure.diagnostics().closest_goal_set(), Vec::<Fact>::new());
    let events = events.lock().unwrap();
    assert!(
        events.iter().any(|event| matches!(
            event,
            SearchEvent::NodeCreated { node: 1, open, .. } if open.is_empty()
        )),
        "{events:?}"
    );
    assert!(
        !events
            .iter()
            .any(|event| matches!(event, SearchEvent::SolutionAccepted { .. }))
    );
}

#[test]
fn scenario_an_unground_solution_was_skipped_earlier_and_the_limit_then_trips() {
    // Worked from the trace in `fixtures/search-trace/unground-solution-keeps-searching.json`:
    // nodes 0 to 3 are created and 3 (the cheap `Explore` solution) is skipped as unground. The
    // fifth node, the real plan, would be the one to create. A limit of 4 stops there.
    let (options, events) = recorded(with_limit(Some(4)));
    let failure = failure_of(unground_world().plan(&options));

    assert_eq!(failure.kind(), PlanningFailureKind::NodeLimitReached);
    assert!(failure.ungrounded().is_none());
    assert_eq!(failure.diagnostics().nodes_created(), 4);
    let events = events.lock().unwrap();
    assert!(
        events
            .iter()
            .any(|event| matches!(event, SearchEvent::SolutionSkipped { node: 3, .. })),
        "a solution must have been skipped before the failure: {events:?}"
    );
    assert_eq!(count_created(&events), 4);

    // The control: one more node and the same search returns the plan.
    let success = unground_world()
        .plan(&with_limit(Some(5)))
        .expect("five nodes are enough");
    assert_eq!(success.plan().steps()[0].schema_name(), "VisitKnown");
    assert_eq!(success.diagnostics().nodes_created(), 5);
}

// --- Requirement: Bounds are checked inside an expansion --------------------------------------

#[test]
fn scenario_cancelled_while_children_are_being_created() {
    // The root and three children exist when the fourth `NodeCreated` event cancels.
    let token = CancellationToken::new();
    let cancel = token.clone();
    let (options, events) = observed(with_limit(None).with_cancellation(token), move |events| {
        if count_created(events) == 4 {
            cancel.cancel();
        }
    });
    let failure = failure_of(fill_world(5).plan(&options));

    assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
    assert_eq!(failure.diagnostics().nodes_created(), 4);
    assert_eq!(failure.diagnostics().nodes_expanded(), 1);
    let events = events.lock().unwrap();
    assert_eq!(count_created(&events), 4);
    assert!(
        matches!(
            events.last(),
            Some(SearchEvent::NodeCreated { node: 3, .. })
        ),
        "the cancelling event is the last one delivered: {:?}",
        events.last()
    );
}

#[test]
fn scenario_timeout_passes_during_an_expansion() {
    let clock = FakeClock::new();
    let ticker = Arc::clone(&clock);
    let options = with_limit(None)
        .with_clock(clock)
        .with_timeout(Some(Duration::from_millis(10)));

    // Nothing else moves this clock, so without the observer the search runs to its plan.
    assert!(fill_world(5).plan(&options).is_ok());

    // The second child's creation takes the clock to the timeout, with 241 candidates to go.
    let (options, events) = observed(options, move |events| {
        if created_node(events) == Some(2) {
            ticker.advance_ms(10);
        }
    });
    let failure = failure_of(fill_world(5).plan(&options));

    assert_eq!(failure.kind(), PlanningFailureKind::TimeoutReached);
    assert_eq!(failure.diagnostics().nodes_created(), 3);
    assert_eq!(failure.diagnostics().nodes_expanded(), 1);
    assert!(failure.diagnostics().elapsed() >= Duration::from_millis(10));
    let events = events.lock().unwrap();
    assert!(
        matches!(
            events.last(),
            Some(SearchEvent::NodeCreated { node: 2, .. })
        ),
        "no candidate is examined after the timeout passes: {:?}",
        events.last()
    );
}

#[test]
fn scenario_cancelled_while_candidates_are_being_rejected() {
    let world = five_rejections_world();
    let rejecting = || with_limit(None).with_max_plan_length(Some(0));

    // The premise: left alone, the expansion rejects all five candidates and the search ends.
    let (options, events) = recorded(rejecting());
    let failure = failure_of(world.plan(&options));
    assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
    {
        let events = events.lock().unwrap();
        assert_eq!(count_rejected(&events), 5);
        assert!(events.iter().all(|event| !matches!(
            event,
            SearchEvent::CandidateRejected { reason, .. } if *reason != RejectionReason::PlanLengthLimit
        )));
    }

    // Cancelled during the first rejection: not exhausted, and no later candidate is examined.
    let token = CancellationToken::new();
    let cancel = token.clone();
    let (options, events) = observed(rejecting().with_cancellation(token), move |events| {
        if matches!(events.last(), Some(SearchEvent::CandidateRejected { .. })) {
            cancel.cancel();
        }
    });
    let failure = failure_of(world.plan(&options));

    assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
    assert_eq!(failure.diagnostics().nodes_created(), 1);
    assert_eq!(failure.diagnostics().nodes_expanded(), 1);
    let events = events.lock().unwrap();
    assert_eq!(count_rejected(&events), 1);
    assert!(matches!(
        events.last(),
        Some(SearchEvent::CandidateRejected { .. })
    ));
}

#[test]
fn cancelled_and_timed_out_while_a_resolve_is_creating_children() {
    // The `Fill` worlds only regress. The resolve loop has its own candidate checkpoint, and this
    // is the test that fails without it.
    let success = resolve_world().plan(&with_limit(None)).unwrap();
    assert_eq!(
        success.diagnostics().nodes_created(),
        5,
        "the root, `Use`, and three resolves"
    );

    // Cancelled by the event of the first resolve (node 2): the other two facts are not tried.
    let token = CancellationToken::new();
    let cancel = token.clone();
    let (options, events) = observed(with_limit(None).with_cancellation(token), move |events| {
        if created_node(events) == Some(2) {
            cancel.cancel();
        }
    });
    let failure = failure_of(resolve_world().plan(&options));
    assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
    assert_eq!(failure.diagnostics().nodes_created(), 3);
    assert_eq!(failure.diagnostics().nodes_expanded(), 2);
    assert_eq!(created_node(&events.lock().unwrap()), Some(2));

    let clock = FakeClock::new();
    let ticker = Arc::clone(&clock);
    let options = with_limit(None)
        .with_clock(clock)
        .with_timeout(Some(Duration::from_millis(10)));
    let (options, events) = observed(options, move |events| {
        if created_node(events) == Some(2) {
            ticker.advance_ms(10);
        }
    });
    let failure = failure_of(resolve_world().plan(&options));
    assert_eq!(failure.kind(), PlanningFailureKind::TimeoutReached);
    assert_eq!(failure.diagnostics().nodes_created(), 3);
    assert_eq!(failure.diagnostics().nodes_expanded(), 2);
    assert_eq!(created_node(&events.lock().unwrap()), Some(2));
}

#[test]
fn scenario_both_have_tripped_at_the_same_check_reports_cancelled() {
    let clock = FakeClock::new();
    let ticker = Arc::clone(&clock);
    let token = CancellationToken::new();
    let cancel = token.clone();
    let options = with_limit(None)
        .with_clock(clock)
        .with_timeout(Some(Duration::from_millis(10)))
        .with_cancellation(token);
    let (options, events) = observed(options, move |events| {
        if created_node(events) == Some(2) {
            ticker.advance_ms(10);
            cancel.cancel();
        }
    });
    let failure = failure_of(fill_world(5).plan(&options));

    assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
    assert_eq!(failure.diagnostics().nodes_created(), 3);
    assert!(matches!(
        events.lock().unwrap().last(),
        Some(SearchEvent::NodeCreated { node: 2, .. })
    ));
}

#[test]
fn a_tripped_bound_wins_over_a_limit_that_the_next_push_would_have_reached() {
    // Limit 3 would trip at the push of the third node; the signal set by the second node's event
    // is checked first, at the candidate checkpoint, so the call reports `Cancelled`.
    let token = CancellationToken::new();
    let cancel = token.clone();
    let (options, _events) = observed(
        with_limit(Some(3)).with_cancellation(token),
        move |events| {
            if created_node(events) == Some(2) {
                cancel.cancel();
            }
        },
    );
    let failure = failure_of(fill_world(5).plan(&options));
    assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
    assert_eq!(failure.diagnostics().nodes_created(), 3);
}

// --- Requirement: A bound tripped inside an expansion ends the events -------------------------

#[test]
fn scenario_cancelled_from_inside_an_event_that_is_not_the_last_of_its_expansion() {
    // Node 1's event is followed, in the unbounded search, by node 2's.
    let token = CancellationToken::new();
    let cancel = token.clone();
    let (options, events) = observed(with_limit(None).with_cancellation(token), move |events| {
        if created_node(events) == Some(1) {
            cancel.cancel();
        }
    });
    let failure = failure_of(fill_world(5).plan(&options));

    assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
    let events = events.lock().unwrap();
    assert!(matches!(
        events.last(),
        Some(SearchEvent::NodeCreated { node: 1, .. })
    ));
}

#[test]
fn scenario_cancelled_before_the_selection_of_a_second_tied_condition() {
    let world = tied_world();
    let branching = || {
        with_settings(with_limit(None), |s| {
            s.with_branch_over_tied_conditions(true)
        })
    };

    // The premise: the two conditions are tied, and the unbounded events run
    // selection, creation, selection, creation.
    let (options, events) = recorded(branching());
    world.plan(&options).expect("a plan exists");
    let selections: Vec<usize> = {
        let events = events.lock().unwrap();
        events
            .iter()
            .enumerate()
            .filter(|(_, event)| matches!(event, SearchEvent::ConditionSelected { node: 0, .. }))
            .map(|(index, _)| index)
            .collect()
    };
    assert_eq!(selections.len(), 2, "two tied conditions are selected");
    {
        let events = events.lock().unwrap();
        assert!(
            matches!(
                events[selections[0] + 1],
                SearchEvent::NodeCreated { node: 1, .. }
            ),
            "{events:?}"
        );
        assert_eq!(selections[1], selections[0] + 2);
    }

    // Cancelled during the first condition's last event: the second selection is not delivered.
    let token = CancellationToken::new();
    let cancel = token.clone();
    let (options, events) = observed(branching().with_cancellation(token), move |events| {
        if created_node(events) == Some(1) {
            cancel.cancel();
        }
    });
    let failure = failure_of(world.plan(&options));

    assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
    assert_eq!(failure.diagnostics().nodes_created(), 2);
    assert_eq!(failure.diagnostics().nodes_expanded(), 1);
    let events = events.lock().unwrap();
    assert!(matches!(
        events.last(),
        Some(SearchEvent::NodeCreated { node: 1, .. })
    ));
    assert_eq!(
        events
            .iter()
            .filter(|event| matches!(event, SearchEvent::ConditionSelected { .. }))
            .count(),
        1,
        "the second tied condition is never selected: {events:?}"
    );
}

#[test]
fn scenario_created_node_limit_ends_the_events_firewood_basic_limit_4() {
    // The events are the first twelve of the unbounded `firewood-basic` trace, ending with the
    // selection of `axeAvailable` at node 3, which is the fifth node's condition.
    let scenario = load_scenario(&corpus_root(), "firewood-basic").unwrap();
    let (options, events) = recorded(options_for(&scenario));
    run(&scenario, &options).expect("firewood-basic has a plan");
    let full = encode_trace(&events.lock().unwrap());

    let (options, events) = recorded(options_for(&scenario).with_max_nodes_created(Some(4)));
    let failure = failure_of(run(&scenario, &options));
    let events = events.lock().unwrap();
    let seen = encode_trace(&events);

    assert_eq!(failure.kind(), PlanningFailureKind::NodeLimitReached);
    assert_eq!(failure.diagnostics().nodes_created(), 4);
    assert_eq!(seen, full[..seen.len()]);
    assert_eq!(seen.len(), 12);
    assert!(
        matches!(
            events.last(),
            Some(SearchEvent::ConditionSelected { node: 3, condition, .. })
                if condition.functor() == "axeAvailable"
        ),
        "{:?}",
        events.last()
    );
}

#[test]
fn a_stopped_call_delivers_exactly_the_first_events_of_the_unbounded_search() {
    // `Fill` with three conditions: 27 children. Every limit below that stops inside the one
    // expansion, and the events are a prefix of the unbounded search's, ending in a creation.
    let (options, events) = recorded(with_limit(None));
    fill_world(3).plan(&options).expect("a plan exists");
    let full = encode_trace(&events.lock().unwrap());

    for limit in [1_u64, 2, 5, 10, 27] {
        let (options, events) = recorded(with_limit(Some(limit)));
        let failure = failure_of(fill_world(3).plan(&options));
        let events = events.lock().unwrap();
        let seen = encode_trace(&events);

        assert_limit_reached(&failure, limit);
        assert_eq!(count_created(&events), limit, "limit {limit}");
        assert_eq!(seen, full[..seen.len()], "limit {limit}");
        // Root, expansion, selection, then one event for each child; no event follows the stop.
        assert_eq!(
            events.len(),
            3 + usize::try_from(limit - 1).unwrap(),
            "limit {limit}"
        );
        assert_eq!(count_expanded(&events), 1, "limit {limit}");
    }
}

#[test]
fn a_stopped_search_is_deterministic() {
    let run_once = || {
        let (options, events) = recorded(with_limit(Some(100)));
        let failure = failure_of(fill_world(5).plan(&options));
        let events = events.lock().unwrap();
        (
            failure.diagnostics().nodes_created(),
            failure.diagnostics().nodes_expanded(),
            encode_trace(&events),
        )
    };
    assert_eq!(run_once(), run_once());
}

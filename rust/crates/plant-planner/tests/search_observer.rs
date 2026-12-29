//! The guarantees around the search observer (`docs/designs/planner.md`, "Search Observation").
//! `search_trace.rs` pins exact events; these tests cover what no single trace can show.

#[path = "corpus/mod.rs"]
mod corpus;
#[path = "trace/mod.rs"]
mod trace;

use std::collections::BTreeSet;
use std::panic::{AssertUnwindSafe, catch_unwind};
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
    PlanningFailure, PlanningFailureKind, PlanningSuccess, RejectionReason, SchemaSet,
    SearchCandidate, SearchEvent, plan,
};
use plant_unification::{Constant, Fact, GroundFact, Term};
use trace::{Numbering, encode_trace, load_scenario, recording};

type Outcome = Result<PlanningSuccess, PlanningFailure>;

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

fn scenario(name: &str) -> Scenario {
    load_scenario(&corpus_root(), name).unwrap()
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

fn observe(scenario: &Scenario, options: PlannerOptions) -> (Vec<SearchEvent>, Outcome) {
    let (options, events) = recording(options);
    let outcome = run(scenario, &options);
    let events = events.lock().unwrap().clone();
    (events, outcome)
}

fn diagnostics(outcome: &Outcome) -> &PlanningDiagnostics {
    match outcome {
        Ok(success) => success.diagnostics(),
        Err(failure) => failure.diagnostics(),
    }
}

/// Everything about an outcome except elapsed time. Variables are renumbered, because their real
/// numbers are process-wide and differ between any two calls.
fn summary(outcome: &Outcome) -> String {
    let result = match outcome {
        Ok(success) => format!("{:?}", success.plan()),
        Err(failure) => format!("{:?} {:?}", failure.kind(), failure.ungrounded()),
    };
    let d = diagnostics(outcome);
    format!(
        "{result}; expanded {}, closest {:?} at length {}, length-pruned {}",
        d.nodes_expanded(),
        Numbering::default().facts(d.closest_goal_set()),
        d.closest_partial_plan_length(),
        d.plan_length_bound_pruned(),
    )
}

fn expansions(events: &[SearchEvent]) -> u64 {
    let count = events
        .iter()
        .filter(|event| matches!(event, SearchEvent::NodeExpanded { .. }))
        .count();
    u64::try_from(count).unwrap()
}

/// Checks that each pass starts with its root, that identifiers are unique, and that every node is
/// reported before anything refers to it.
fn assert_tree(label: &str, events: &[SearchEvent]) {
    let mut known = BTreeSet::new();
    let mut root_is_next = true;
    for event in events {
        match event {
            SearchEvent::PassStarted { .. } => {
                assert!(!known.is_empty(), "{label}: the first pass is announced");
                assert!(!root_is_next, "{label}: a pass with no root");
                root_is_next = true;
            }
            SearchEvent::NodeCreated {
                node,
                parent,
                r#move,
                ..
            } => {
                assert_eq!(parent.is_none(), root_is_next, "{label}: {event:?}");
                root_is_next = false;
                assert_eq!(parent.is_none(), r#move.is_none(), "{label}: {event:?}");
                assert!(
                    parent.is_none_or(|p| known.contains(&p)),
                    "{label}: {event:?}"
                );
                assert!(known.insert(*node), "{label}: reported twice: {event:?}");
            }
            SearchEvent::NodeExpanded { node }
            | SearchEvent::ConditionSelected { node, .. }
            | SearchEvent::CandidateRejected { node, .. }
            | SearchEvent::SolutionAccepted { node }
            | SearchEvent::SolutionSkipped { node, .. } => {
                assert!(known.contains(node), "{label}: unreported node: {event:?}");
            }
            other => panic!("{label}: unknown event {other:?}"),
        }
    }
}

#[test]
fn every_corpus_scenario_has_the_same_outcome_observed_and_unobserved() {
    let mut compared = 0;
    for (label, path) in collect_scenario_files(&corpus_root()) {
        let scenario = load_scenario_file(&path).unwrap();
        if matches!(scenario.expectation, Expectation::SchemaRejection { .. }) {
            continue; // such a scenario never plans
        }
        if !is_backward(&scenario.options) {
            continue; // a forward strategy reports no events
        }
        // A scenario stopped by the created-node limit delivers up to 200,000 node-creation
        // events. Recording them all here costs seconds and tells nothing more than
        // `node_limit.rs`, which observes searches that the limit stops.
        if matches!(
            scenario.expectation,
            Expectation::Failure {
                failure_kind: PlanningFailureKind::NodeLimitReached,
                ..
            }
        ) {
            continue;
        }

        let plain = run(&scenario, &options_for(&scenario));
        let (events, observed) = observe(&scenario, options_for(&scenario));

        assert_eq!(summary(&observed), summary(&plain), "{label}");
        assert_eq!(
            expansions(&events),
            diagnostics(&observed).nodes_expanded(),
            "{label}"
        );
        assert_tree(&label, &events);
        let accepted = matches!(events.last(), Some(SearchEvent::SolutionAccepted { .. }));
        assert_eq!(accepted, observed.is_ok() && !events.is_empty(), "{label}");
        compared += 1;
    }
    assert!(compared > 0);
}

#[test]
fn a_satisfied_goal_gives_no_events() {
    let scenario = scenario("already-satisfied");
    let (events, outcome) = observe(&scenario, options_for(&scenario));
    assert!(outcome.unwrap().plan().is_empty());
    assert_eq!(events, []);
}

#[test]
fn cancelling_inside_an_observer_stops_after_the_current_expansion() {
    let scenario = scenario("survival-agent");
    let token = CancellationToken::new();
    let events = Arc::new(Mutex::new(Vec::new()));
    let (cancel, sink) = (token.clone(), Arc::clone(&events));
    let options = options_for(&scenario)
        .with_cancellation(token)
        .with_observer(Some(Arc::new(move |event: &SearchEvent| {
            let mut events = sink.lock().unwrap();
            events.push(event.clone());
            let created = events
                .iter()
                .filter(|event| matches!(event, SearchEvent::NodeCreated { .. }))
                .count();
            if created == 100 {
                cancel.cancel();
            }
        })));

    let failure = run(&scenario, &options).unwrap_err();

    assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
    let events = events.lock().unwrap();
    assert_eq!(expansions(&events), failure.diagnostics().nodes_expanded());
    let hundredth = events
        .iter()
        .enumerate()
        .filter(|(_, event)| matches!(event, SearchEvent::NodeCreated { .. }))
        .nth(99)
        .map(|(index, _)| index)
        .expect("the scenario creates at least 100 nodes");
    assert_eq!(expansions(&events[hundredth..]), 0);
    // The cancelled call saw exactly the start of the full search.
    let (full, _) = observe(&scenario, options_for(&scenario));
    let seen = encode_trace(&events);
    assert!(full.len() > seen.len());
    assert_eq!(seen, encode_trace(&full)[..seen.len()]);
}

/// `planner.md`: no bound check follows the expansion of a solution node.
#[test]
fn cancelling_on_the_accepted_solution_does_not_withhold_the_plan() {
    let scenario = scenario("firewood-basic");
    let token = CancellationToken::new();
    let cancel = token.clone();
    let options = options_for(&scenario)
        .with_cancellation(token.clone())
        .with_observer(Some(Arc::new(move |event: &SearchEvent| {
            if matches!(event, SearchEvent::SolutionAccepted { .. }) {
                cancel.cancel();
            }
        })));
    assert!(run(&scenario, &options).is_ok());
    assert!(token.is_cancelled());
}

#[test]
fn a_panicking_observer_reaches_the_caller_and_later_calls_are_unaffected() {
    let scenario = scenario("firewood-basic");
    let schemas = SchemaSet::create(scenario.schemas.clone()).unwrap();
    let call =
        |options: &PlannerOptions| plan(&scenario.initial_state, &schemas, &scenario.goal, options);
    let (options, events) = recording(options_for(&scenario));
    let before = call(&options);
    let trace_before = encode_trace(&std::mem::take(&mut *events.lock().unwrap()));

    // Part-way through, so the search has state to abandon.
    let faulty = options_for(&scenario).with_observer(Some(Arc::new(|event: &SearchEvent| {
        assert!(
            !matches!(event, SearchEvent::NodeExpanded { node: 2 }),
            "observer fault"
        );
    })));
    let payload = catch_unwind(AssertUnwindSafe(|| call(&faulty))).unwrap_err();
    assert_eq!(payload.downcast_ref::<&str>(), Some(&"observer fault"));

    // The same state and schemas, so anything the panic left behind would show.
    let after = call(&options);
    assert!(after.is_ok());
    assert_eq!(summary(&after), summary(&before));
    assert_eq!(encode_trace(&events.lock().unwrap()), trace_before);
}

#[test]
fn an_observers_time_counts_toward_the_timeout() {
    let scenario = scenario("firewood-basic");
    let clock = FakeClock::new();
    let options = options_for(&scenario)
        .with_clock(clock.clone())
        .with_timeout(Some(Duration::from_millis(10)));
    // Nothing else moves this clock, so without the observer the limit is never reached.
    assert!(run(&scenario, &options).is_ok());

    let expanded = Arc::new(AtomicU64::new(0));
    let count = Arc::clone(&expanded);
    let options = options.with_observer(Some(Arc::new(move |event: &SearchEvent| {
        clock.advance_ms(4);
        if matches!(event, SearchEvent::NodeExpanded { .. }) {
            count.fetch_add(1, Ordering::Relaxed);
        }
    })));
    let failure = run(&scenario, &options).unwrap_err();

    assert_eq!(failure.kind(), PlanningFailureKind::TimeoutReached);
    // Three events of 4 ms: the root's creation, its expansion, and a selection. The check before
    // the first candidate then finds 12 ms gone, so no second node is created. Before bounds were
    // checked inside an expansion, the second node's event ran too and this read 16 ms.
    assert_eq!(failure.diagnostics().elapsed(), Duration::from_millis(12));
    assert_eq!(failure.diagnostics().nodes_created(), 1);
    assert_eq!(failure.diagnostics().nodes_expanded(), 1);
    assert_eq!(expanded.load(Ordering::Relaxed), 1);
}

fn part(name: &str) -> Fact {
    Fact::new("part", [Term::Constant(Constant::str(name).unwrap())]).unwrap()
}

fn site() -> Fact {
    Fact::new("site", []).unwrap()
}

fn builder(name: &str, add: &[Fact], delete: &[Fact]) -> OperatorSchema {
    OperatorSchema::new(name, [], [], add.to_vec(), delete.to_vec()).unwrap()
}

/// Plans for `site` and two parts from `{site}`, where `Build` supplies both parts and deletes
/// `site`, and gives the events as they arrive.
fn build_two_parts(
    schemas: Vec<OperatorSchema>,
    cancel_on_rejection: bool,
) -> (Vec<SearchEvent>, Outcome) {
    let token = CancellationToken::new();
    let events = Arc::new(Mutex::new(Vec::new()));
    let (cancel, recorder) = (token.clone(), Arc::clone(&events));
    let options = with_settings(backward(), |s| s.with_max_selection_revisits(Some(0)))
        .with_cancellation(token)
        .with_observer(Some(Arc::new(move |event: &SearchEvent| {
            recorder.lock().unwrap().push(event.clone());
            if cancel_on_rejection && matches!(event, SearchEvent::CandidateRejected { .. }) {
                cancel.cancel();
            }
        })));
    let state = State::from_facts([GroundFact::new("site", []).unwrap()]);
    let goal = Goal::of([site(), part("p01"), part("p02")]);
    let outcome = plan(
        &state,
        &SchemaSet::create(schemas).unwrap(),
        &goal,
        &options,
    );
    let events = events.lock().unwrap().clone();
    (events, outcome)
}

#[test]
fn ways_of_applying_an_operator_that_are_ruled_out_together_give_one_rejection() {
    let build = builder("Build", &[part("p01"), part("p02")], &[site()]);

    let (events, outcome) = build_two_parts(vec![build], false);

    let rejections: Vec<&SearchEvent> = events
        .iter()
        .filter(|event| matches!(event, SearchEvent::CandidateRejected { .. }))
        .collect();
    assert_eq!(
        rejections,
        [&SearchEvent::CandidateRejected {
            node: 1,
            condition: part("p01"),
            candidate: SearchCandidate::Operator {
                operator_name: "Build".to_string()
            },
            reason: RejectionReason::DeletesNeeded { fact: site() },
        }]
    );
    let failure = outcome.unwrap_err();
    assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
    assert_eq!(failure.diagnostics().nodes_created(), 2);
}

#[test]
fn cancelling_on_the_rejection_of_an_abandoned_branch_stops_at_once() {
    // `Make` would create a node after `Build` is rejected.
    let schemas = || {
        vec![
            builder("Build", &[part("p01"), part("p02")], &[site()]),
            builder("Make", &[part("p01")], &[]),
        ]
    };
    let (uncancelled, _) = build_two_parts(schemas(), false);

    let (events, outcome) = build_two_parts(schemas(), true);

    assert!(matches!(
        events.last(),
        Some(SearchEvent::CandidateRejected { .. })
    ));
    assert!(matches!(
        uncancelled[events.len()],
        SearchEvent::NodeCreated { .. }
    ));
    let failure = outcome.unwrap_err();
    assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
    assert_eq!(failure.diagnostics().nodes_created(), 2);
}

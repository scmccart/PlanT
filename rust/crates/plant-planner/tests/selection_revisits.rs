//! Revisiting condition selection (`docs/designs/planner.md`, "Preferred Conditions and
//! Alternatives"; ADR-0020). The scenario corpus pins the plans and the node counts; these tests
//! cover the passes themselves, which only the observer shows.

#[path = "corpus/mod.rs"]
mod corpus;
#[path = "trace/mod.rs"]
mod trace;

use corpus::backward::{backward, with_settings};
use corpus::model::Scenario;
use corpus::validate::load_scenario_str;
use plant_planner::{
    PlannerOptions, PlanningFailure, PlanningFailureKind, PlanningSuccess, SchemaSet, SearchEvent,
    SearchMove, plan,
};
use trace::recording;

type Outcome = Result<PlanningSuccess, PlanningFailure>;

/// `item` has one candidate and `key` two, so the first pass makes `Use` the step before `Op2`,
/// and `Use` deletes the `key` that `Op2` needs.
const CONSUME_AND_RESTORE: &str = r#"
    "facts": ["key"],
    "schemas": [
      { "name": "Use", "preconditions": ["key"], "add": ["item"], "delete": ["key"] },
      { "name": "Return", "add": ["key"] },
      { "name": "Op2", "preconditions": ["item", "key"], "add": ["done"] }
    ],
    "goal": ["done"]"#;

/// The first pass never ends: it extends a chain of `Walk`s.
const FETCH_AND_RETURN: &str = r#"
    "facts": ["at(yard)", "path(yard, shop)", "path(shop, home)"],
    "schemas": [
      { "name": "Walk", "parameters": ["?x", "?y"], "preconditions": ["at(?x)", "path(?x, ?y)"],
        "add": ["at(?y)"], "delete": ["at(?x)"] },
      { "name": "PickUp", "preconditions": ["at(shop)"], "add": ["has(item)"] }
    ],
    "goal": ["has(item)", "at(home)"]"#;

/// As [`FETCH_AND_RETURN`], with a goal no path leads to. No pass ends.
const NO_WAY_THERE: &str = r#"
    "facts": ["at(yard)", "path(yard, shop)", "path(shop, home)"],
    "schemas": [
      { "name": "Walk", "parameters": ["?x", "?y"], "preconditions": ["at(?x)", "path(?x, ?y)"],
        "add": ["at(?y)"], "delete": ["at(?x)"] },
      { "name": "PickUp", "preconditions": ["at(shop)"], "add": ["has(item)"] }
    ],
    "goal": ["has(item)", "at(moon)"]"#;

/// `Both` adds both goal conditions and can never run.
const ONE_OPERATOR_FOR_BOTH: &str = r#"
    "facts": [],
    "schemas": [ { "name": "Both", "preconditions": ["never"], "add": ["p", "q"] } ],
    "goal": ["p", "q"]"#;

fn world(body: &str) -> Scenario {
    let json = format!(
        r#"{{ "name": "world", "description": "d", {body}, "options": {{ "strategy": "backward" }}, "expect": {{ "kind": "plan", "length": 1 }} }}"#
    );
    load_scenario_str("world.json", "world", &json).unwrap()
}

fn options(max_iterations: Option<u64>, max_selection_revisits: Option<u64>) -> PlannerOptions {
    with_settings(backward(), |s| {
        s.with_max_selection_revisits(max_selection_revisits)
    })
    .with_max_iterations(max_iterations)
}

fn observe(body: &str, options: PlannerOptions) -> (Vec<SearchEvent>, Outcome) {
    let world = world(body);
    let schemas = SchemaSet::create(world.schemas.clone()).unwrap();
    let (options, events) = recording(options);
    let outcome = plan(&world.initial_state, &schemas, &world.goal, &options);
    let events = events.lock().unwrap().clone();
    (events, outcome)
}

/// Each announced pass: its revisit limit and its iterations.
fn passes(events: &[SearchEvent]) -> Vec<(Option<u64>, Option<u64>)> {
    events
        .iter()
        .filter_map(|event| match event {
            SearchEvent::PassStarted {
                max_revisits,
                iterations,
            } => Some((*max_revisits, *iterations)),
            _ => None,
        })
        .collect()
}

fn steps(outcome: &Outcome) -> Vec<String> {
    let success = outcome.as_ref().expect("a plan");
    let steps = success.plan().steps();
    steps.iter().map(ToString::to_string).collect()
}

fn failure(outcome: &Outcome) -> (PlanningFailureKind, u64) {
    let failure = outcome.as_ref().expect_err("a failure");
    (failure.kind(), failure.diagnostics().nodes_expanded())
}

#[test]
fn at_zero_revisits_consume_and_restore_exhausts_after_two_nodes() {
    let (events, outcome) = observe(CONSUME_AND_RESTORE, options(Some(20_000), Some(0)));
    assert_eq!(failure(&outcome), (PlanningFailureKind::SearchExhausted, 2));
    assert_eq!(passes(&events), []);
}

#[test]
fn one_revisit_or_no_limit_finds_the_consume_and_restore_plan() {
    for limit in [Some(1), Some(2), Some(7), None] {
        let (_, outcome) = observe(CONSUME_AND_RESTORE, options(Some(20_000), limit));
        assert_eq!(steps(&outcome), ["Use", "Return", "Op2"], "{limit:?}");
    }
}

#[test]
fn a_later_pass_is_announced_before_its_root_and_counts_go_on() {
    let (events, outcome) = observe(CONSUME_AND_RESTORE, options(Some(20_000), None));
    assert_eq!(passes(&events), [(Some(1), Some(5_000))]);

    let started = events
        .iter()
        .position(|event| matches!(event, SearchEvent::PassStarted { .. }))
        .unwrap();
    let created_before = events[..started]
        .iter()
        .filter(|event| matches!(event, SearchEvent::NodeCreated { .. }))
        .count() as u64;
    let SearchEvent::NodeCreated {
        node,
        parent: None,
        r#move: None,
        open,
        ..
    } = &events[started + 1]
    else {
        panic!("not a root: {:?}", events[started + 1]);
    };
    assert_eq!(*node, created_before);
    assert_eq!(open[0].to_string(), "done");

    let expanded = events
        .iter()
        .filter(|event| matches!(event, SearchEvent::NodeExpanded { .. }))
        .count() as u64;
    let diagnostics = outcome.as_ref().unwrap().diagnostics();
    assert_eq!(diagnostics.nodes_expanded(), expanded);
}

#[test]
fn alternatives_are_marked_and_follow_the_preferred_condition() {
    let (events, _) = observe(CONSUME_AND_RESTORE, options(Some(20_000), None));
    let selections = |events: &[SearchEvent]| -> Vec<(u64, String, bool)> {
        events
            .iter()
            .filter_map(|event| match event {
                SearchEvent::ConditionSelected {
                    node,
                    condition,
                    alternative,
                } => Some((*node, condition.to_string(), *alternative)),
                _ => None,
            })
            .collect()
    };
    let started = events
        .iter()
        .position(|event| matches!(event, SearchEvent::PassStarted { .. }))
        .unwrap();
    assert!(selections(&events[..started]).iter().all(|(_, _, a)| !a));

    let later = selections(&events[started..]);
    let key = later
        .iter()
        .position(|(_, condition, alternative)| condition == "key" && *alternative)
        .expect("`key` is an alternative");
    let (node, _, _) = later[key];
    assert_eq!(later[key - 1], (node, "item".to_string(), false));
}

#[test]
fn a_first_pass_that_never_ends_gives_way_at_its_share() {
    let (events, outcome) = observe(FETCH_AND_RETURN, options(Some(20_000), None));
    assert_eq!(
        steps(&outcome),
        ["Walk(yard, shop)", "PickUp", "Walk(shop, home)"]
    );
    assert_eq!(passes(&events), [(Some(1), Some(5_000))]);
    let expanded = outcome.unwrap().diagnostics().nodes_expanded();
    assert!((5_001..5_100).contains(&expanded), "{expanded}");
}

#[test]
fn a_call_with_no_iteration_cap_still_leaves_its_first_pass() {
    let (events, outcome) = observe(FETCH_AND_RETURN, options(None, None));
    assert_eq!(steps(&outcome).len(), 3);
    assert_eq!(passes(&events), [(Some(1), Some(5_000))]);
}

#[test]
fn a_small_cap_goes_to_the_first_pass() {
    let (events, outcome) = observe(FETCH_AND_RETURN, options(Some(1_000), None));
    assert_eq!(
        failure(&outcome),
        (PlanningFailureKind::IterationLimitReached, 1_000)
    );
    assert_eq!(passes(&events), []);

    let (_, outcome) = observe(FETCH_AND_RETURN, options(Some(1_100), None));
    assert_eq!(steps(&outcome).len(), 3);
}

#[test]
fn the_passes_share_the_iteration_cap() {
    let run = |cap, limit| {
        let (events, outcome) = observe(NO_WAY_THERE, options(Some(cap), limit));
        assert_eq!(
            failure(&outcome),
            (PlanningFailureKind::IterationLimitReached, cap)
        );
        passes(&events)
    };
    assert_eq!(
        run(4_003, None),
        [
            (Some(1), Some(1_000)),
            (Some(2), Some(1_000)),
            (None, Some(1_003))
        ]
    );
    // The first pass's minimum leaves the third pass less than its share, and the last nothing.
    assert_eq!(
        run(1_500, None),
        [(Some(1), Some(375)), (Some(2), Some(125))]
    );
    // The pass at the option's value is the last, and takes what is left.
    assert_eq!(run(4_000, Some(1)), [(Some(1), Some(3_000))]);
    assert_eq!(run(4_000, Some(0)), []);
}

#[test]
fn the_created_node_limit_spans_the_passes() {
    let (_, outcome) = observe(CONSUME_AND_RESTORE, options(Some(20_000), None));
    let created = outcome.unwrap().diagnostics().nodes_created();
    let limited = |limit| {
        let options = options(Some(20_000), None).with_max_nodes_created(Some(limit));
        observe(CONSUME_AND_RESTORE, options).1
    };
    assert_eq!(steps(&limited(created)).len(), 3);
    let outcome = limited(created - 1);
    assert_eq!(failure(&outcome).0, PlanningFailureKind::NodeLimitReached);

    // Two nodes are created in the first pass, which leaves no room for the second pass's root:
    // the pass is not announced.
    let options = options(Some(20_000), None).with_max_nodes_created(Some(2));
    let (events, outcome) = observe(CONSUME_AND_RESTORE, options);
    assert_eq!(
        failure(&outcome),
        (PlanningFailureKind::NodeLimitReached, 2)
    );
    assert_eq!(passes(&events), []);
}

#[test]
fn a_pass_that_withheld_nothing_is_the_last() {
    // One condition at every node, so there is never an alternative.
    let (events, outcome) = observe(
        r#""facts": [],
           "schemas": [ { "name": "Make", "preconditions": ["never"], "add": ["p"] } ],
           "goal": ["p"]"#,
        options(Some(20_000), None),
    );
    assert_eq!(failure(&outcome), (PlanningFailureKind::SearchExhausted, 2));
    assert_eq!(passes(&events), []);
}

#[test]
fn an_alternative_does_not_discharge_what_was_regressed_before_it() {
    let (events, outcome) = observe(ONE_OPERATOR_FOR_BOTH, options(Some(20_000), None));
    assert_eq!(failure(&outcome).0, PlanningFailureKind::SearchExhausted);
    let started = events
        .iter()
        .position(|event| matches!(event, SearchEvent::PassStarted { .. }))
        .expect("a second pass");
    // The second pass's root: `Both` for `p` with `q` discharged and kept, then `Both` for `q`
    // with `p` kept only.
    let SearchEvent::NodeCreated { node: root, .. } = &events[started + 1] else {
        panic!("no root");
    };
    let children: Vec<(String, usize)> = events
        .iter()
        .filter_map(|event| match event {
            SearchEvent::NodeCreated {
                parent: Some(parent),
                r#move:
                    Some(SearchMove::Regressed {
                        condition,
                        supplied,
                        ..
                    }),
                ..
            } if parent == root => Some((condition.to_string(), supplied.len())),
            _ => None,
        })
        .collect();
    assert_eq!(
        children,
        [
            ("p".to_string(), 1),
            ("p".to_string(), 0),
            ("q".to_string(), 0)
        ]
    );
}

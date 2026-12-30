//! Limits a model states about its own world (`docs/designs/planner.md`, "Limits"; ADR-0017): how a
//! planning call uses them, and how it reports one that is false. The two breach tests themselves
//! are covered in `src/limit.rs`, and registration in `src/schema_set.rs`.

#[path = "corpus/mod.rs"]
mod corpus;
#[path = "trace/mod.rs"]
mod trace;

use corpus::backward::backward;
use corpus::model::Scenario;
use corpus::validate::load_scenario_str;
use planter_planner::{
    Limit, PlanValidity, PlannerOptions, PlanningFailure, PlanningFailureKind, PlanningStrategy,
    PlanningSuccess, RejectionReason, SchemaSet, SearchCandidate, SearchEvent, plan,
};
use planter_unification::{Constant, Fact, Term, Variable};
use trace::recording;

type Outcome = Result<PlanningSuccess, PlanningFailure>;

const MOVE: &str = r#"{ "name": "Move", "parameters": ["?from", "?to"],
    "preconditions": ["at(robot, ?from)", "door(?from, ?to)"],
    "add": ["at(robot, ?to)"], "delete": ["at(robot, ?from)"] }"#;

const TAKE: &str = r#"{ "name": "Take", "parameters": ["?item"],
    "preconditions": ["onTable(?item)"],
    "add": ["holding(?item)"], "delete": ["onTable(?item)"] }"#;

fn rooms(facts: &str, goal: &str) -> Scenario {
    world(
        &format!(r#""door(hall, lab)", "door(lab, hall)", "door(hall, office)", {facts}"#),
        MOVE,
        goal,
    )
}

fn world(facts: &str, schemas: &str, goal: &str) -> Scenario {
    let json = format!(
        r#"{{ "name": "world", "description": "d", "facts": [{facts}], "schemas": [{schemas}],
              "goal": [{goal}], "options": {{ "strategy": "backward" }},
              "expect": {{ "kind": "plan", "length": 1 }} }}"#
    );
    load_scenario_str("world.json", "world", &json).unwrap()
}

// `?name` is a variable and anything else a string.
fn fact(functor: &str, args: &[&str]) -> Fact {
    let args = args.iter().map(|arg| match arg.strip_prefix('?') {
        Some(name) => Term::Variable(Variable::new(name).unwrap()),
        None => Term::Constant(Constant::str(arg).unwrap()),
    });
    Fact::new(functor, args).unwrap()
}

fn one_place() -> Limit {
    Limit::new(1, [], [fact("at", &["robot", "?place"])])
}

fn hands(count: u32) -> Limit {
    Limit::new(count, [], [fact("holding", &["?item"])])
}

fn run(world: &Scenario, limits: &[Limit], options: &PlannerOptions) -> Outcome {
    let schemas =
        SchemaSet::create_with_limits(world.schemas.clone(), limits.iter().cloned()).unwrap();
    plan(&world.initial_state, &schemas, &world.goal, options)
}

fn strategies() -> [PlannerOptions; 3] {
    [
        PlannerOptions::default(),
        PlannerOptions::default().with_strategy(PlanningStrategy::ForwardFast),
        backward(),
    ]
}

fn shown(facts: &[impl ToString]) -> Vec<String> {
    facts.iter().map(ToString::to_string).collect()
}

#[test]
fn a_goal_that_breaks_a_limit_is_impossible_with_no_search() {
    let world = rooms(
        r#""at(robot, hall)""#,
        r#""at(robot, lab)", "at(robot, office)""#,
    );
    for options in strategies() {
        let (options, events) = recording(options);
        let failure = run(&world, &[hands(1), one_place()], &options).unwrap_err();
        assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
        assert_eq!(failure.impossible_by(), Some(&one_place()));
        assert_eq!(failure.breach(), None);
        let diagnostics = failure.diagnostics();
        assert_eq!(
            (diagnostics.nodes_expanded(), diagnostics.nodes_created()),
            (0, 0)
        );
        assert_eq!(
            shown(diagnostics.closest_goal_set()),
            ["at(robot, lab)", "at(robot, office)"]
        );
        assert!(events.lock().unwrap().is_empty());
        assert!(
            failure
                .to_string()
                .ends_with("[the goal breaks 'limit 1 at(robot, ?place)']"),
            "{failure}"
        );
    }
}

#[test]
fn an_exhausted_search_names_no_limit() {
    let world = rooms(r#""at(robot, hall)""#, r#""at(robot, moon)""#);
    let failure = run(&world, &[one_place()], &PlannerOptions::default()).unwrap_err();
    assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
    assert_eq!(failure.impossible_by(), None);
}

#[test]
fn a_goal_whose_conditions_could_be_one_fact_is_searched() {
    let world = rooms(
        r#""at(cart, hall)", "door(cellar, lab)", "at(robot, cellar)""#,
        r#""at(robot, ?x)", "at(robot, ?y)", "door(?x, office)""#,
    );
    for options in strategies() {
        let success = run(&world, &[one_place()], &options).unwrap();
        assert_eq!(success.plan().steps().len(), 2);
    }
}

#[test]
fn start_facts_that_break_a_limit_are_reported_even_if_the_goal_holds() {
    let world = rooms(
        r#""at(robot, lab)", "at(robot, hall)""#,
        r#""at(robot, hall)""#,
    );
    for options in strategies() {
        assert!(run(&world, &[], &options).unwrap().plan().is_empty());
        let failure = run(&world, &[hands(1), one_place()], &options).unwrap_err();
        assert_eq!(failure.kind(), PlanningFailureKind::LimitBroken);
        assert_eq!(failure.diagnostics().nodes_created(), 0);
        let breach = failure.breach().unwrap();
        assert_eq!(breach.limit(), &one_place());
        assert_eq!(breach.step_index(), None);
        assert_eq!(breach.step(), None);
        assert_eq!(shown(breach.facts()), ["at(robot, hall)", "at(robot, lab)"]);
    }
}

#[test]
fn a_plan_that_breaks_a_limit_is_not_returned() {
    let world = world(
        r#""onTable(cup)", "onTable(plate)""#,
        &format!(
            r#"{TAKE}, {{ "name": "Serve", "preconditions": ["holding(cup)", "holding(plate)"],
                         "add": ["served"] }}"#
        ),
        r#""served""#,
    );
    for options in strategies() {
        assert_eq!(run(&world, &[], &options).unwrap().plan().steps().len(), 3);
        assert!(run(&world, &[hands(2)], &options).is_ok());
    }
    for strategy in [PlanningStrategy::Forward, PlanningStrategy::ForwardFast] {
        let options = PlannerOptions::default().with_strategy(strategy);
        let failure = run(&world, &[hands(1)], &options).unwrap_err();
        assert_eq!(failure.kind(), PlanningFailureKind::LimitBroken);
        let breach = failure.breach().unwrap();
        assert_eq!(breach.limit(), &hands(1));
        assert_eq!(breach.step_index(), Some(1));
        assert_eq!(breach.step().unwrap().schema_name(), "Take");
        assert_eq!(shown(breach.facts()), ["holding(cup)", "holding(plate)"]);
        assert!(failure.diagnostics().nodes_expanded() > 0);
        assert!(failure.to_string().contains("after step 2, Take("));
    }
    // Backward regression believes the limit, so it finds no plan to check.
    let failure = run(&world, &[hands(1)], &backward()).unwrap_err();
    assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
}

#[test]
fn a_goal_can_ask_for_as_many_facts_as_a_limit_allows() {
    let table = r#""onTable(a)", "onTable(b)", "onTable(c)""#;
    let two = world(table, TAKE, r#""holding(a)", "holding(b)""#);
    let three = world(table, TAKE, r#""holding(a)", "holding(b)", "holding(c)""#);
    for options in strategies() {
        assert!(run(&two, &[hands(2)], &options).is_ok());
        let failure = run(&three, &[hands(2)], &options).unwrap_err();
        assert_eq!(failure.impossible_by(), Some(&hands(2)));
    }
}

// The strategy would refuse this model, and the goal is impossible whatever the strategy.
#[test]
fn an_impossible_goal_is_reported_before_a_refused_model() {
    let jump = r#"{ "name": "Jump", "parameters": ["?to"], "add": ["at(robot, ?to)"] }"#;
    let world = world(
        r#""at(robot, hall)""#,
        jump,
        r#""at(robot, lab)", "at(robot, office)""#,
    );
    let options = PlannerOptions::default();
    let refused = run(&world, &[], &options).unwrap_err();
    assert_eq!(
        refused.kind(),
        PlanningFailureKind::StrategyCannotHandleModel
    );
    let failure = run(&world, &[one_place()], &options).unwrap_err();
    assert_eq!(failure.impossible_by(), Some(&one_place()));
}

fn limit_rejections(events: &[SearchEvent]) -> Vec<(String, &SearchCandidate, Vec<String>)> {
    events
        .iter()
        .filter_map(|event| match event {
            SearchEvent::CandidateRejected {
                condition,
                candidate,
                reason: RejectionReason::BreaksLimit { limit, conditions },
                ..
            } => {
                assert_eq!(limit, &one_place());
                Some((condition.to_string(), candidate, shown(conditions)))
            }
            _ => None,
        })
        .collect()
}

// `Look` needs the robot in the lab, and the goal needs it in the hall at the same time.
#[test]
fn backward_drops_a_candidate_that_breaks_a_limit() {
    let look = r#"{ "name": "Look", "preconditions": ["at(robot, lab)"], "add": ["seen"] }"#;
    let world = rooms(r#""at(robot, hall)""#, r#""seen", "at(robot, hall)""#);
    let world = Scenario {
        schemas: [
            world.schemas.clone(),
            self::world("", look, r#""seen""#).schemas,
        ]
        .concat(),
        ..world
    };
    let (options, events) = recording(backward());
    let success = run(&world, &[one_place()], &options).unwrap();
    assert_eq!(success.plan().steps().len(), 3);
    assert_eq!(
        success.plan().validate(&world.initial_state),
        PlanValidity::Valid
    );
    let events = events.lock().unwrap();
    assert!(
        limit_rejections(&events).iter().any(|(_, candidate, conditions)| {
            matches!(candidate, SearchCandidate::Operator { operator_name } if operator_name == "Look")
                && *conditions == ["at(robot, hall)", "at(robot, lab)"]
        }),
        "{events:?}"
    );
    let created = events
        .iter()
        .filter(|event| matches!(event, SearchEvent::NodeCreated { .. }))
        .count();
    assert_eq!(
        u64::try_from(created).unwrap(),
        success.diagnostics().nodes_created()
    );
}

// The robot's start place is matched first. The candidate that needs it elsewhere at the same time
// is dropped only because matched conditions count as well as open ones.
#[test]
fn a_condition_already_matched_to_a_start_fact_counts() {
    let look = r#"{ "name": "Look", "parameters": ["?x"],
                    "preconditions": ["at(robot, lab)", "lit(?x)"], "add": ["seen"] }"#;
    let world = world(
        r#""at(robot, hall)", "lit(lamp)", "lit(torch)""#,
        look,
        r#""at(robot, hall)", "seen""#,
    );
    let (options, events) = recording(backward());
    let failure = run(&world, &[one_place()], &options).unwrap_err();
    assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
    let events = events.lock().unwrap();
    let matched = events.iter().find_map(|event| match event {
        SearchEvent::NodeCreated { node, open, .. } if shown(open) == ["seen"] => Some(*node),
        _ => None,
    });
    let matched = matched.expect("a node with the place matched and only `seen` open");
    assert!(
        events.iter().any(|event| matches!(
            event,
            SearchEvent::CandidateRejected {
                node,
                reason: RejectionReason::BreaksLimit { conditions, .. },
                ..
            } if *node == matched
                && shown(conditions) == ["at(robot, hall)", "at(robot, lab)"]
        )),
        "{events:?}"
    );
}

// The plan-length limit would reject the same candidate, and comes later.
#[test]
fn a_broken_limit_is_reported_before_the_plan_length_limit() {
    let look = r#"{ "name": "Look", "preconditions": ["at(robot, lab)"], "add": ["seen"] }"#;
    let world = world(r#""at(robot, hall)""#, look, r#""at(robot, hall)", "seen""#);
    let (options, events) = recording(backward().with_max_plan_length(Some(0)));
    let failure = run(&world, &[one_place()], &options).unwrap_err();
    assert!(!failure.diagnostics().plan_length_bound_pruned());
    assert_ne!(limit_rejections(&events.lock().unwrap()).len(), 0);

    let plain = run(&world, &[], &backward().with_max_plan_length(Some(0))).unwrap_err();
    assert!(plain.diagnostics().plan_length_bound_pruned());
}

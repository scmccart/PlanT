//! The summary's counts and order rules, on made-up outcomes (`fixtures/solve-rate/README.md`,
//! "The summary").

use planter_planner::PlanningFailureKind::{
    IterationLimitReached, NodeLimitReached, SearchExhausted, StrategyCannotHandleModel,
};

use crate::compare::Outcomes;
use crate::summary::{
    Acceptance, ComparedConfiguration, Comparison, Counts, Failures, ModelSummary, ProblemSummary,
    broken_acceptance, summarise,
};
use crate::support::{
    at_start, can, cannot, failed, failed_in, invalid_in, measurement, scratch, solved, solved_in,
    sound, world,
};

#[test]
fn a_worlds_counts() {
    let goals = [
        can(&["a"], 3), // solved at the least cost
        can(&["b"], 3), // solved above it
        can(&["c"], 3), // solvable, reported as exhausted
        can(&["d"], 3), // solvable, at a bound
        cannot(&["e"]), // exhausted
        cannot(&["f"]), // at a bound
        at_start(&["g"]),
        can(&["h"], 3), // an invalid plan
    ];
    let outcomes = vec![
        solved_in(3, 10, 100),
        solved_in(4, 20, 200),
        failed_in(SearchExhausted, 30, 300),
        failed_in(IterationLimitReached, 40, 400),
        failed_in(SearchExhausted, 50, 500),
        failed_in(NodeLimitReached, 60, 600),
        None,
        invalid_in(70, 700),
    ];
    let measured = measurement(&["default"], vec![world("t", "p", "plain", &goals)]);
    let summary = summarise(&measured, &vec![vec![outcomes]]);
    let counts = Counts {
        measured: 8,
        solvable: 5,
        solved: 2,
        solved_at_least_cost: 1,
        solvable_exhausted: 1,
        impossible: 2,
        impossible_reported_as_failure: 2,
        impossible_exhausted: 1,
        invalid_plans: 1,
        failures: Failures {
            search_exhausted: 2,
            iteration_limit_reached: 1,
            node_limit_reached: 1,
            ..Failures::default()
        },
        nodes_expanded: 280,
        nodes_created: 2800,
    };
    let only = &summary.configurations[0];
    assert_eq!(only.worlds.len(), 1);
    assert_eq!(only.worlds[0].counts, counts);
    assert_eq!(only.types.len(), 1);
    assert_eq!(only.types[0].counts, counts);
    assert_eq!(only.totals, counts);
    assert_eq!(only.problems, []);
    assert!(
        summary.comparisons.is_empty(),
        "one configuration compares nothing"
    );
    assert_eq!(summary.bounds, measured.bounds);
}

#[test]
fn every_failure_kind_is_written_under_its_name() {
    let value = serde_json::to_value(Failures::default()).expect("serializes");
    let expected = serde_json::json!({
        "searchExhausted": 0, "iterationLimitReached": 0, "nodeLimitReached": 0,
        "timeoutReached": 0, "ungroundPlanStep": 0, "strategyCannotHandleModel": 0,
        "groundStepLimitReached": 0,
    });
    assert_eq!(value, expected);
}

#[test]
fn the_acceptance_figures_count_the_audits_plain_worlds_and_must_be_complete() {
    let goals = [can(&["a"], 1), cannot(&["b"])];
    let measured = measurement(
        &["default", "other"],
        vec![
            world("t", "smith", "plain", &goals),
            world("t", "smith", "zeta", &goals),
            world("t", "keys", "plain", &goals),
            world("t", "tactics-m", "plain", &goals),
        ],
    );
    let all: Outcomes = vec![solved(1), failed(SearchExhausted)];
    let none: Outcomes = vec![failed(NodeLimitReached), failed(NodeLimitReached)];
    // The worlds that are not counted fail, and so does the other configuration.
    let fine = vec![all.clone(), none.clone(), all.clone(), none.clone()];
    let summary = summarise(&measured, &vec![fine, vec![none.clone(); 4]]);
    assert_eq!(
        summary.configurations[0].acceptance,
        Acceptance {
            solvable: 2,
            solved: 2,
            impossible: 2,
            impossible_exhausted: 2,
        }
    );
    assert_eq!(broken_acceptance(&summary), None);

    let short = vec![all.clone(), all.clone(), none, all.clone()];
    let summary = summarise(&measured, &vec![short, vec![all; 4]]);
    let failure = broken_acceptance(&summary).expect("keys fell short");
    assert!(
        failure.contains("solves 1 of 2 solvable goals and reports 1 of 2 impossible"),
        "{failure}"
    );
}

#[test]
fn types_and_totals_count_plain_models_only() {
    let goals = [can(&["a"], 1), cannot(&["b"])];
    let measured = measurement(
        &["default"],
        vec![
            world("t", "p", "plain", &goals),
            world("t", "p", "zeta", &goals),
            world("t", "q", "plain", &goals),
            world("u", "r", "plain", &goals),
        ],
    );
    let calls: Outcomes = vec![solved_in(1, 5, 7), failed_in(SearchExhausted, 2, 3)];
    let summary = summarise(&measured, &vec![vec![calls; 4]]);
    let only = &summary.configurations[0];
    assert_eq!(only.worlds.len(), 4);
    let types: Vec<_> = only
        .types
        .iter()
        .map(|t| {
            let c = &t.counts;
            (t.kind.as_str(), c.measured, c.solved, c.nodes_created)
        })
        .collect();
    assert_eq!(types, [("t", 4, 2, 20), ("u", 2, 1, 10)]);
    assert_eq!(only.totals.measured, 6);
    assert_eq!(only.totals.solved, 3);
    assert_eq!(only.totals.nodes_expanded, 21);
    assert_eq!(only.totals.failures.search_exhausted, 3);
}

#[test]
fn a_refused_world_is_reported_apart_and_left_out_of_its_type_and_the_totals() {
    let goals = [can(&["a"], 1), cannot(&["b"])];
    let measured = measurement(
        &["default", "other"],
        vec![
            world("t", "smith", "plain", &goals),
            world("t", "smith", "zeta", &goals),
            world("u", "keys", "plain", &goals),
        ],
    );
    let good: Outcomes = vec![solved(1), failed(SearchExhausted)];
    let refusal: Outcomes = vec![failed_in(StrategyCannotHandleModel, 0, 0); 2];
    let summary = summarise(
        &measured,
        &vec![vec![good.clone(); 3], vec![refusal, good.clone(), good]],
    );
    assert_eq!(summary.configurations[0].totals.measured, 4);

    let some = &summary.configurations[1];
    let worlds: Vec<_> = some
        .worlds
        .iter()
        .map(|w| {
            let refusals = w.counts.failures.strategy_cannot_handle_model;
            (w.refused, w.counts.measured, refusals)
        })
        .collect();
    assert_eq!(worlds, [(true, 2, 2), (false, 2, 0), (false, 2, 0)]);
    let types: Vec<_> = some
        .types
        .iter()
        .map(|t| (t.kind.as_str(), t.counts.measured, t.counts.solvable))
        .collect();
    assert_eq!(types, [("t", 0, 0), ("u", 2, 1)]);
    assert_eq!(some.totals.measured, 2);
    assert_eq!(some.totals.failures.strategy_cannot_handle_model, 0);
    let models: Vec<bool> = some.problems[0].models.iter().map(|m| m.refused).collect();
    assert_eq!(models, [true, false]);
    // The acceptance figures leave no world out, so a refusal can never pass for an answer.
    assert_eq!(some.acceptance.solvable, 2);
    assert_eq!(some.acceptance.solved, 1);
    let totals = summary.comparisons.last().expect("two are compared");
    assert_eq!(totals.solved_by_every, 1);
}

fn model(model: &str, solved: u64, exhausted: u64, at_bound: u64) -> ModelSummary {
    ModelSummary {
        model: model.to_string(),
        refused: false,
        solved,
        impossible_exhausted: exhausted,
        impossible_at_bound: at_bound,
    }
}

#[test]
fn a_problem_counts_shared_goals_only_plain_first_then_by_name() {
    // `a-model` writes the pool in another order and `z-model` leaves a goal out.
    let plain = world(
        "t",
        "p",
        "plain",
        &[
            can(&["a"], 1),
            can(&["b"], 1),
            cannot(&["c"]),
            can(&["a", "b"], 2),
            cannot(&["a", "c"]),
            at_start(&["b", "c"]),
        ],
    );
    let other = world(
        "t",
        "p",
        "a-model",
        &[
            cannot(&["c"]),
            can(&["b"], 1),
            can(&["a"], 1),
            cannot(&["c", "a"]),
            at_start(&["c", "b"]),
            can(&["b", "a"], 2),
        ],
    );
    let fewer = world(
        "t",
        "p",
        "z-model",
        &[can(&["a"], 1), cannot(&["c"]), cannot(&["a", "c"])],
    );
    let measured = measurement(&["default"], vec![other, plain, fewer]);
    let observed = vec![vec![
        vec![
            failed(SearchExhausted),
            solved(1),
            solved(1),
            failed(NodeLimitReached),
            None,
            solved(2),
        ],
        vec![
            solved(1),
            solved(1),
            failed(IterationLimitReached),
            solved(2),
            failed(SearchExhausted),
            None,
        ],
        vec![
            solved(1),
            failed(SearchExhausted),
            failed(IterationLimitReached),
        ],
    ]];
    let summary = summarise(&measured, &observed);
    let expected = ProblemSummary {
        problem: "p".to_string(),
        kind: "t".to_string(),
        shared_goals: 3, // a, c, and a with c
        solvable_shared: 1,
        models: vec![
            model("plain", 1, 1, 1),
            model("a-model", 1, 1, 1),
            model("z-model", 1, 1, 1),
        ],
    };
    assert_eq!(summary.configurations[0].problems, [expected]);
}

#[test]
fn the_real_courier_problem_counts_the_goals_all_four_models_share() {
    let measured = sound(&scratch(&[
        "courier.plain",
        "courier.go-anywhere",
        "courier.host-moves",
        "courier.travel-folded-in",
    ]));
    let nothing: Vec<Outcomes> = measured
        .worlds
        .iter()
        .map(|w| {
            w.goals
                .iter()
                .map(|goal| {
                    (goal.answer != crate::fixture::Answer::HoldsAtStart)
                        .then(|| failed(IterationLimitReached))
                        .flatten()
                })
                .collect()
        })
        .collect();
    let summary = summarise(&measured, &vec![nothing]);
    let only = &summary.configurations[0];
    let courier = &only.problems[0];
    // `host-moves` has seven pool goals of the ten, so 7 + 21 + 35 measured goals are shared.
    assert_eq!(courier.shared_goals, 63);
    assert_eq!(courier.solvable_shared, 22);
    let models: Vec<_> = courier.models.iter().map(|m| m.model.as_str()).collect();
    assert_eq!(
        models,
        ["plain", "go-anywhere", "host-moves", "travel-folded-in"]
    );
    assert_eq!(only.totals.measured, 175);
}

#[test]
fn order_is_by_name_not_by_the_order_worlds_are_given_in() {
    let goals = [can(&["a"], 1)];
    let measured = measurement(
        &["default"],
        vec![
            world("b-type", "a", "other", &goals),
            world("a-type", "z", "plain", &goals),
            world("b-type", "a", "plain", &goals),
            world("a-type", "z", "other", &goals),
        ],
    );
    let summary = summarise(&measured, &vec![vec![vec![solved(1)]; 4]]);
    let only = &summary.configurations[0];
    let worlds: Vec<_> = only
        .worlds
        .iter()
        .map(|w| (w.kind.as_str(), w.world.as_str()))
        .collect();
    assert_eq!(
        worlds,
        [
            ("a-type", "z.other"),
            ("a-type", "z.plain"),
            ("b-type", "a.other"),
            ("b-type", "a.plain")
        ]
    );
    let types: Vec<_> = only.types.iter().map(|t| t.kind.as_str()).collect();
    assert_eq!(types, ["a-type", "b-type"]);
    let problems: Vec<_> = only
        .problems
        .iter()
        .map(|p| {
            let models: Vec<_> = p.models.iter().map(|m| m.model.as_str()).collect();
            (p.kind.as_str(), p.problem.as_str(), models)
        })
        .collect();
    assert_eq!(
        problems,
        [
            ("a-type", "z", vec!["plain", "other"]),
            ("b-type", "a", vec!["plain", "other"])
        ]
    );
}

#[test]
fn comparisons_count_the_goals_every_configuration_solved() {
    let goals = [
        can(&["a"], 1),
        can(&["b"], 1),
        can(&["c"], 1),
        cannot(&["d"]),
    ];
    let measured = measurement(
        &["default", "other"],
        vec![
            world("t", "p", "plain", &goals),
            world("t", "p", "zeta", &goals),
            world("u", "q", "plain", &goals),
        ],
    );
    let first: Outcomes = vec![
        solved_in(1, 1, 2),
        solved_in(1, 4, 8),
        failed_in(SearchExhausted, 16, 32),
        solved(1),
    ];
    let second: Outcomes = vec![
        solved_in(1, 100, 200),
        failed_in(SearchExhausted, 400, 800),
        solved_in(1, 1600, 3200),
        solved(1),
    ];
    let summary = summarise(&measured, &vec![vec![first; 3], vec![second; 3]]);
    let entry = |kind: Option<&str>, times: u64| Comparison {
        kind: kind.map(str::to_string),
        solvable: 3 * times,
        solved_by_every: times,
        configurations: [("default", 1), ("other", 100)]
            .map(|(name, scale)| ComparedConfiguration {
                configuration: name.to_string(),
                nodes_expanded: scale * times,
                nodes_created: 2 * scale * times,
            })
            .into(),
    };
    assert_eq!(
        summary.comparisons,
        [entry(Some("t"), 1), entry(Some("u"), 1), entry(None, 2)]
    );
}

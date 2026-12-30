//! What fails a run, on made-up outcomes (`fixtures/solve-rate/README.md`, "What a run checks").

use planter_planner::PlanningFailureKind::{
    IterationLimitReached, NodeLimitReached, SearchExhausted,
};

use crate::compare::compare as compare_under;
use crate::fixture::{GoalNames, Options, ReferenceGoal, Strategy};
use crate::planning::{Guarantees, Observation, guarantees};
use crate::support::{at_start, can, cannot, failed, invalid_in, names, solved};

/// Compares under a configuration that promises nothing.
fn compare(
    goals: &[ReferenceGoal],
    baseline: Option<&[GoalNames]>,
    outcomes: &[Option<Observation>],
) -> Vec<String> {
    let nothing = Guarantees {
        cheapest: false,
        exhaustion_is_proof: false,
    };
    compare_under(nothing, goals, baseline, outcomes)
}

fn promised(strategy: Strategy, max_plan_length: Option<u64>) -> Guarantees {
    guarantees(Options {
        strategy: Some(strategy),
        max_plan_length,
        ..Options::default()
    })
}

#[test]
fn a_costlier_plan_fails_only_a_strategy_that_promises_the_cheapest() {
    let run = |strategy, limit| {
        compare_under(
            promised(strategy, limit),
            &[can(&["a"], 6)],
            Some(&[names(&["a"])]),
            &[solved(8)],
        )
    };
    assert_eq!(
        run(Strategy::Forward, None),
        [
            r#"plan for ["a"] costs 8, above the least cost 6: the strategy promises the cheapest plan"#
        ]
    );
    assert_eq!(run(Strategy::Forward, Some(4)), [""; 0]);
    assert_eq!(run(Strategy::ForwardFast, None), [""; 0]);
    assert_eq!(run(Strategy::Backward, None), [""; 0]);
}

#[test]
fn a_solvable_goal_reported_as_exhausted_fails_every_strategy() {
    for strategy in [Strategy::Forward, Strategy::ForwardFast, Strategy::Backward] {
        let run = |limit, kind| {
            compare_under(
                promised(strategy, limit),
                &[can(&["a"], 6), cannot(&["b"])],
                Some(&[]),
                &[failed(kind), failed(SearchExhausted)],
            )
        };
        assert_eq!(
            run(None, SearchExhausted),
            [
                r#"the solvable goal ["a"] is reported as exhausted: the strategy promises that exhaustion is proof"#
            ]
        );
        assert_eq!(run(None, IterationLimitReached), [""; 0]);
        // Within a length limit the goal can have no plan, which the reference does not say.
        assert_eq!(run(Some(2), SearchExhausted), [""; 0]);
    }
}

#[test]
fn the_baselines_goals_solved_passes() {
    let goals = [
        can(&["a"], 3),
        cannot(&["b"]),
        at_start(&["c"]),
        can(&["d"], 1),
    ];
    let outcomes = [
        solved(3),
        failed(SearchExhausted),
        None,
        failed(SearchExhausted),
    ];
    assert_eq!(compare(&goals, Some(&[names(&["a"])]), &outcomes), [""; 0]);
}

#[test]
fn a_lost_goal_fails_naming_the_goal_and_the_failure_kind() {
    let found = compare(
        &[can(&["a", "b"], 3)],
        Some(&[names(&["a", "b"])]),
        &[failed(IterationLimitReached)],
    );
    assert_eq!(found, [r#"lost ["a", "b"]: iterationLimitReached"#]);
}

#[test]
fn a_gained_goal_fails_naming_the_goal() {
    let found = compare(&[can(&["a"], 3)], Some(&[]), &[solved(3)]);
    assert_eq!(found, [r#"gained ["a"]"#]);
}

#[test]
fn every_goal_gained_and_lost_is_listed() {
    let goals = [can(&["a"], 1), can(&["b"], 1), can(&["c"], 1)];
    let outcomes = [failed(NodeLimitReached), solved(1), solved(1)];
    assert_eq!(
        compare(&goals, Some(&[names(&["a"])]), &outcomes),
        [
            r#"lost ["a"]: nodeLimitReached"#,
            r#"gained ["b"]"#,
            r#"gained ["c"]"#
        ]
    );
}

#[test]
fn an_invalid_plan_fails_whether_or_not_the_baseline_lists_the_goal() {
    let goals = [can(&["a"], 1)];
    let detail = r#"invalid plan for ["a"]: preconditionsNotMet"#;
    assert_eq!(compare(&goals, Some(&[]), &[invalid_in(1, 2)]), [detail]);
    assert_eq!(
        compare(&goals, Some(&[names(&["a"])]), &[invalid_in(1, 2)]),
        [r#"lost ["a"]: invalid plan: preconditionsNotMet"#, detail]
    );
}

#[test]
fn a_plan_for_an_impossible_goal_fails() {
    let found = compare(&[cannot(&["a"])], Some(&[names(&["a"])]), &[solved(1)]);
    assert_eq!(
        found,
        [r#"plan for the impossible goal ["a"]: the reference is contradicted"#]
    );
}

#[test]
fn a_plan_below_the_least_cost_fails() {
    let found = compare(&[can(&["a"], 3)], Some(&[names(&["a"])]), &[solved(2)]);
    assert_eq!(
        found,
        [r#"plan for ["a"] costs 2, below the least cost 3: the reference is contradicted"#]
    );
}

#[test]
fn a_costlier_plan_passes() {
    let found = compare(&[can(&["a"], 3)], Some(&[names(&["a"])]), &[solved(9)]);
    assert!(found.is_empty(), "{found:?}");
}

#[test]
fn with_no_baseline_only_wrong_plans_fail() {
    let goals = [can(&["a"], 1), cannot(&["b"])];
    assert_eq!(compare(&goals, None, &[solved(1), solved(1)]).len(), 1);
}

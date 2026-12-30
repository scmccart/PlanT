//! What a run checks (`fixtures/solve-rate/README.md`, "What a run checks"), as a pure function
//! of the reference, the baseline, and the observed outcomes.

use std::collections::HashSet;

use planter_planner::PlanningFailureKind;

use crate::fixture::{Answer, GoalNames, ReferenceGoal, goal_text};
use crate::planning::{Guarantees, Observation, Outcome};

/// The outcomes of one world under one configuration: one for each reference goal, in the same
/// order, and `None` for a goal that holds at the start, which is not planned.
pub type Outcomes = Vec<Option<Observation>>;

/// Whether the configuration's strategy refused the world: it could not plan with its model.
pub fn is_refused(outcomes: &[Option<Observation>]) -> bool {
    let refusal = Outcome::Failed(PlanningFailureKind::StrategyCannotHandleModel);
    outcomes
        .iter()
        .flatten()
        .any(|call| call.outcome == refusal)
}

/// What a refusal of a world is when nothing in the world is a reason for one.
pub const REFUSED_WITHOUT_NUMBERS: &str =
    "the strategy refuses the world, which holds neither a comparison nor a sum";

/// A failure kind under its name in `corpus/FORMAT.md`.
pub fn kind_name(kind: PlanningFailureKind) -> &'static str {
    match kind {
        PlanningFailureKind::SearchExhausted => "searchExhausted",
        PlanningFailureKind::LimitBroken => "limitBroken",
        PlanningFailureKind::IterationLimitReached => "iterationLimitReached",
        PlanningFailureKind::NodeLimitReached => "nodeLimitReached",
        PlanningFailureKind::TimeoutReached => "timeoutReached",
        PlanningFailureKind::Cancelled => "cancelled",
        PlanningFailureKind::UngroundPlanStep => "ungroundPlanStep",
        PlanningFailureKind::StrategyCannotHandleModel => "strategyCannotHandleModel",
        PlanningFailureKind::GroundStepLimitReached => "groundStepLimitReached",
    }
}

/// What the limits of a `with-limits` model cost beside the `plain` one under one configuration,
/// each as a sentence naming the goal: a goal only the plain model solves, or proves impossible.
/// True limits cost neither, so any entry fails the run. Each model is its measured goals and
/// their outcomes, in the same order.
pub fn limit_costs(
    plain: (&[ReferenceGoal], &[Option<Observation>]),
    limited: (&[ReferenceGoal], &[Option<Observation>]),
) -> Vec<String> {
    let kept: HashSet<&GoalNames> = limited
        .0
        .iter()
        .zip(limited.1)
        .filter(|(entry, observation)| achieved(entry, observation.as_ref()).is_some())
        .map(|(entry, _)| &entry.goal)
        .collect();
    plain
        .0
        .iter()
        .zip(plain.1)
        .filter(|(entry, _)| !kept.contains(&entry.goal))
        .filter_map(|(entry, observation)| {
            let reached = achieved(entry, observation.as_ref())?;
            let goal = goal_text(&entry.goal);
            Some(format!("the limits cost {goal}: the plain model {reached}"))
        })
        .collect()
}

/// What a call got right about its goal, or `None` when it settled nothing.
fn achieved(entry: &ReferenceGoal, observation: Option<&Observation>) -> Option<&'static str> {
    match (entry.answer, observation?.outcome) {
        (Answer::Solvable { .. }, Outcome::Solved { .. }) => Some("solves it"),
        (Answer::Impossible, Outcome::Failed(PlanningFailureKind::SearchExhausted)) => {
            Some("proves it impossible")
        }
        _ => None,
    }
}

/// Why an outcome is not a solved goal.
fn describe(observation: Option<&Observation>) -> String {
    match observation.map(|observation| observation.outcome) {
        None => "holds at the start, so it is not planned".to_string(),
        Some(Outcome::Solved { .. }) => "solved".to_string(),
        Some(Outcome::InvalidPlan { detail }) => format!("invalid plan: {detail}"),
        Some(Outcome::Failed(kind)) => kind_name(kind).to_string(),
    }
}

/// Every way one world's outcomes under one configuration fail the run, each as a sentence naming
/// the goal by its pool names. A goal is solved when a valid plan was returned for it. A plan that
/// costs more than the least cost fails the run only when the configuration promises the cheapest
/// plan, and a solvable goal reported as exhausted only when it promises that exhaustion is proof.
/// With no baseline the solved set is not compared; the missing file is a fault of its own.
pub fn compare(
    guarantees: Guarantees,
    goals: &[ReferenceGoal],
    baseline: Option<&[GoalNames]>,
    outcomes: &[Option<Observation>],
) -> Vec<String> {
    let listed: Option<HashSet<&GoalNames>> = baseline.map(|goals| goals.iter().collect());
    let mut lost = Vec::new();
    let mut gained = Vec::new();
    let mut wrong = Vec::new();
    for (entry, observation) in goals.iter().zip(outcomes) {
        let goal = goal_text(&entry.goal);
        let outcome = observation.map(|observation| observation.outcome);
        let solved = matches!(outcome, Some(Outcome::Solved { .. }));
        if let Some(listed) = &listed {
            let recorded = listed.contains(&entry.goal);
            if recorded && !solved {
                lost.push(format!("lost {goal}: {}", describe(observation.as_ref())));
            }
            if !recorded && solved {
                gained.push(format!("gained {goal}"));
            }
        }
        match outcome {
            Some(Outcome::InvalidPlan { detail }) => {
                wrong.push(format!("invalid plan for {goal}: {detail}"));
            }
            Some(Outcome::Solved { cost }) => match entry.answer {
                Answer::Impossible => wrong.push(format!(
                    "plan for the impossible goal {goal}: the reference is contradicted"
                )),
                // Costs in the fixture are whole numbers small enough to be exact as doubles.
                #[allow(clippy::cast_precision_loss)]
                Answer::Solvable { least_cost } if cost < least_cost as f64 => {
                    wrong.push(format!(
                        "plan for {goal} costs {cost}, below the least cost {least_cost}: the \
                         reference is contradicted"
                    ));
                }
                #[allow(clippy::cast_precision_loss)]
                Answer::Solvable { least_cost }
                    if guarantees.cheapest && cost > least_cost as f64 =>
                {
                    wrong.push(format!(
                        "plan for {goal} costs {cost}, above the least cost {least_cost}: the \
                         strategy promises the cheapest plan"
                    ));
                }
                _ => {}
            },
            Some(Outcome::Failed(PlanningFailureKind::SearchExhausted))
                if guarantees.exhaustion_is_proof
                    && matches!(entry.answer, Answer::Solvable { .. }) =>
            {
                wrong.push(format!(
                    "the solvable goal {goal} is reported as exhausted: the strategy promises \
                     that exhaustion is proof"
                ));
            }
            _ => {}
        }
    }
    lost.into_iter().chain(gained).chain(wrong).collect()
}

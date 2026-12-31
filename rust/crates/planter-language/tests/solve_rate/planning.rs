//! The planning calls of one world under one configuration. A task and its observations are plain
//! data, so they cross a thread boundary; the world's text is loaded again on the far side.

use std::collections::HashMap;

use planter_language::load;
use planter_planner::{
    BackwardSettings, Goal, PlannerOptions, PlanningFailureKind, PlanningStrategy, plan,
};
use planter_unification::Fact;

use crate::fixture::{Bounds, GoalNames, Options, Strategy};

/// What one planning call did.
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Outcome {
    Solved { cost: f64 },
    InvalidPlan { detail: &'static str },
    Failed(PlanningFailureKind),
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Observation {
    pub outcome: Outcome,
    pub nodes_expanded: u64,
    pub nodes_created: u64,
}

/// The goals to plan in one world, and what every call runs with: the two bounds and the
/// configuration's options, and nothing else.
#[derive(Clone, Debug)]
pub struct Task {
    pub text: String,
    pub goals: Vec<GoalNames>,
    pub bounds: Bounds,
    pub options: Options,
}

/// The search a configuration's calls run: the one it names, or the library's default.
fn planning_strategy(options: Options) -> PlanningStrategy {
    match options.strategy {
        None => PlannerOptions::default().strategy().clone(),
        Some(Strategy::Forward) => PlanningStrategy::Forward,
        Some(Strategy::ForwardFast) => PlanningStrategy::ForwardFast,
        Some(Strategy::Backward) => {
            let mut settings = BackwardSettings::default();
            if let Some(flag) = options.branch_over_tied_conditions {
                settings = settings.with_branch_over_tied_conditions(flag);
            }
            settings.into()
        }
    }
}

/// What a configuration promises about the goals the reference calls solvable.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Guarantees {
    /// Every plan costs the least cost.
    pub cheapest: bool,
    /// `SearchExhausted` is proof that no plan exists.
    pub exhaustion_is_proof: bool,
}

/// The guarantees of the strategy of `options` (`docs/designs/planner.md`, "Planning Strategies").
/// A limit on the plan's length takes both away, because the reference has none.
pub fn guarantees(options: Options) -> Guarantees {
    let unlimited = options.max_plan_length.is_none();
    Guarantees {
        cheapest: unlimited && matches!(planning_strategy(options), PlanningStrategy::Forward),
        exhaustion_is_proof: unlimited,
    }
}

fn planner_options(bounds: Bounds, options: Options) -> PlannerOptions {
    let mut found = PlannerOptions::default()
        .with_strategy(planning_strategy(options))
        .with_max_iterations(Some(bounds.max_iterations))
        .with_max_nodes_created(Some(bounds.max_nodes_created));
    if let Some(length) = options.max_plan_length {
        let length = usize::try_from(length).unwrap_or(usize::MAX);
        found = found.with_max_plan_length(Some(length));
    }
    found
}

/// Plans every goal of `task`, in order.
///
/// # Panics
///
/// The task comes from a fixture that has been read, so a world that does not load or an unknown
/// pool name is a defect in the runner.
pub fn plan_task(task: &Task) -> Vec<Observation> {
    let document = load(&task.text).expect("runner bug: a world that was read loads");
    let (state, schemas) = (document.state(), document.schemas());
    let options = planner_options(task.bounds, task.options);
    let pool: HashMap<&str, &Fact> = document
        .goals()
        .iter()
        .filter_map(|named| Some((named.name()?, named.goal().conditions().first()?)))
        .collect();
    task.goals
        .iter()
        .map(|names| {
            let goal = Goal::of(names.iter().map(|name| pool[name.as_str()].clone()));
            let (outcome, diagnostics) = match plan(state, schemas, &goal, &options) {
                Ok(success) => {
                    let outcome = match success.plan().validate(state) {
                        planter_planner::PlanValidity::Valid => Outcome::Solved {
                            cost: success.plan().total_cost().value(),
                        },
                        planter_planner::PlanValidity::PreconditionsNotMet { .. } => {
                            Outcome::InvalidPlan {
                                detail: "preconditionsNotMet",
                            }
                        }
                        planter_planner::PlanValidity::GoalNotSatisfied { .. } => {
                            Outcome::InvalidPlan {
                                detail: "goalNotSatisfied",
                            }
                        }
                    };
                    (outcome, success.diagnostics().clone())
                }
                Err(failure) => (
                    Outcome::Failed(failure.kind()),
                    failure.diagnostics().clone(),
                ),
            };
            Observation {
                outcome,
                nodes_expanded: diagnostics.nodes_expanded(),
                nodes_created: diagnostics.nodes_created(),
            }
        })
        .collect()
}

//! The planning calls of one world under one configuration. A task and its observations are plain
//! data, so they cross a thread boundary; the world's text is loaded again on the far side.

use std::collections::HashMap;

use plant_language::load;
use plant_planner::{BackwardSettings, Goal, PlannerOptions, PlanningFailureKind, plan};
use plant_unification::Fact;

use crate::fixture::{Bounds, GoalNames, Options};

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

fn planner_options(bounds: Bounds, options: Options) -> PlannerOptions {
    let mut settings = BackwardSettings::default();
    if let Some(flag) = options.branch_over_tied_conditions {
        settings = settings.with_branch_over_tied_conditions(flag);
    }
    let mut found = PlannerOptions::default()
        .with_strategy(settings)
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
                        plant_planner::PlanValidity::Valid => Outcome::Solved {
                            cost: success.plan().total_cost().value(),
                        },
                        plant_planner::PlanValidity::PreconditionsNotMet { .. } => {
                            Outcome::InvalidPlan {
                                detail: "preconditionsNotMet",
                            }
                        }
                        plant_planner::PlanValidity::GoalNotSatisfied { .. } => {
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

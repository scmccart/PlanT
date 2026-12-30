//! The summary (`fixtures/solve-rate/README.md`, "The summary"), as a pure function of what was
//! measured and what was observed. All three ports write the same JSON value, so the order rules
//! and the zero counts matter. No time is written.

use std::collections::{BTreeMap, BTreeSet, HashSet};

use planter_planner::PlanningFailureKind;
use serde::Serialize;

use crate::compare::{Outcomes, is_refused};
use crate::fixture::{Answer, Bounds, Measurement, Options, World};
use crate::planning::{Observation, Outcome};

/// Every failure kind a corpus expectation may name. A call is never cancelled here.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Failures {
    pub search_exhausted: u64,
    pub iteration_limit_reached: u64,
    pub node_limit_reached: u64,
    pub timeout_reached: u64,
    pub unground_plan_step: u64,
    pub strategy_cannot_handle_model: u64,
    pub ground_step_limit_reached: u64,
}

#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Counts {
    pub measured: u64,
    pub solvable: u64,
    pub solved: u64,
    pub solved_at_least_cost: u64,
    pub solvable_exhausted: u64,
    pub impossible: u64,
    pub impossible_reported_as_failure: u64,
    pub impossible_exhausted: u64,
    pub invalid_plans: u64,
    pub failures: Failures,
    pub nodes_expanded: u64,
    pub nodes_created: u64,
}

#[derive(Debug, Serialize)]
#[allow(clippy::struct_field_names)]
pub struct WorldSummary {
    pub world: String,
    #[serde(rename = "type")]
    pub kind: String,
    pub problem: String,
    pub model: String,
    pub refused: bool,
    #[serde(flatten)]
    pub counts: Counts,
}

#[derive(Debug, Serialize)]
pub struct TypeSummary {
    #[serde(rename = "type")]
    pub kind: String,
    #[serde(flatten)]
    pub counts: Counts,
}

#[derive(Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ModelSummary {
    pub model: String,
    pub refused: bool,
    pub solved: u64,
    pub impossible_exhausted: u64,
    pub impossible_at_bound: u64,
}

#[derive(Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ProblemSummary {
    pub problem: String,
    #[serde(rename = "type")]
    pub kind: String,
    pub shared_goals: u64,
    pub solvable_shared: u64,
    pub models: Vec<ModelSummary>,
}

#[derive(Debug, Serialize)]
pub struct ConfigurationSummary {
    pub configuration: String,
    pub options: Options,
    pub worlds: Vec<WorldSummary>,
    pub types: Vec<TypeSummary>,
    pub problems: Vec<ProblemSummary>,
    pub acceptance: Acceptance,
    pub totals: Counts,
}

/// The figures ADR-0016 and ADR-0021 were accepted on: the plain models of [`ACCEPTANCE_PROBLEMS`], summed.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Acceptance {
    pub solvable: u64,
    pub solved: u64,
    pub impossible: u64,
    pub impossible_exhausted: u64,
}

#[derive(Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ComparedConfiguration {
    pub configuration: String,
    pub nodes_expanded: u64,
    pub nodes_created: u64,
}

#[derive(Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Comparison {
    #[serde(rename = "type")]
    pub kind: Option<String>,
    pub solvable: u64,
    pub solved_by_every: u64,
    pub configurations: Vec<ComparedConfiguration>,
}

#[derive(Debug, Serialize)]
pub struct Summary {
    pub bounds: Bounds,
    pub configurations: Vec<ConfigurationSummary>,
    pub comparisons: Vec<Comparison>,
}

/// The observed outcomes, as `observed[configuration][world]` in the measurement's order.
pub type Observed = Vec<Vec<Outcomes>>;

const PLAIN: &str = "plain";

/// The configuration that sets no option.
const DEFAULT: &str = "default";

/// The six problems of the December 2026 audit, and the one with numbers.
const ACCEPTANCE_PROBLEMS: [&str; 7] = [
    "lumberjack",
    "kitchen",
    "smith",
    "blocks",
    "courier",
    "keys",
    "skirmish",
];

fn length(count: usize) -> u64 {
    u64::try_from(count).expect("a count fits in 64 bits")
}

impl Failures {
    fn count(&mut self, kind: PlanningFailureKind) {
        match kind {
            PlanningFailureKind::SearchExhausted => self.search_exhausted += 1,
            PlanningFailureKind::IterationLimitReached => self.iteration_limit_reached += 1,
            PlanningFailureKind::NodeLimitReached => self.node_limit_reached += 1,
            PlanningFailureKind::TimeoutReached => self.timeout_reached += 1,
            PlanningFailureKind::UngroundPlanStep => self.unground_plan_step += 1,
            PlanningFailureKind::Cancelled => panic!("runner bug: a call cancelled"),
            PlanningFailureKind::LimitBroken => panic!("a world states a false limit"),
            PlanningFailureKind::StrategyCannotHandleModel => {
                self.strategy_cannot_handle_model += 1;
            }
            PlanningFailureKind::GroundStepLimitReached => self.ground_step_limit_reached += 1,
        }
    }
}

fn counts_of(world: &World, outcomes: &[Option<Observation>]) -> Counts {
    let mut counts = Counts {
        measured: length(world.goals.len()),
        ..Counts::default()
    };
    for (entry, observation) in world.goals.iter().zip(outcomes) {
        match entry.answer {
            Answer::Solvable { .. } => counts.solvable += 1,
            Answer::Impossible => counts.impossible += 1,
            Answer::HoldsAtStart => continue,
        }
        let Some(observation) = observation else {
            continue;
        };
        counts.nodes_expanded += observation.nodes_expanded;
        counts.nodes_created += observation.nodes_created;
        match observation.outcome {
            Outcome::InvalidPlan { .. } => counts.invalid_plans += 1,
            Outcome::Failed(kind) => counts.failures.count(kind),
            Outcome::Solved { .. } => {}
        }
        let exhausted =
            observation.outcome == Outcome::Failed(PlanningFailureKind::SearchExhausted);
        if let Answer::Solvable { least_cost } = entry.answer {
            if let Outcome::Solved { cost } = observation.outcome {
                counts.solved += 1;
                // Whole numbers, exact as doubles (world rule 2).
                #[allow(clippy::cast_precision_loss, clippy::float_cmp)]
                let cheapest = cost == least_cost as f64;
                counts.solved_at_least_cost += u64::from(cheapest);
            }
            counts.solvable_exhausted += u64::from(exhausted);
        } else {
            let failed = matches!(observation.outcome, Outcome::Failed(_));
            counts.impossible_reported_as_failure += u64::from(failed);
            counts.impossible_exhausted += u64::from(exhausted);
        }
    }
    counts
}

fn sum<'a>(all: impl Iterator<Item = &'a Counts>) -> Counts {
    all.fold(Counts::default(), |mut total, counts| {
        total.measured += counts.measured;
        total.solvable += counts.solvable;
        total.solved += counts.solved;
        total.solved_at_least_cost += counts.solved_at_least_cost;
        total.solvable_exhausted += counts.solvable_exhausted;
        total.impossible += counts.impossible;
        total.impossible_reported_as_failure += counts.impossible_reported_as_failure;
        total.impossible_exhausted += counts.impossible_exhausted;
        total.invalid_plans += counts.invalid_plans;
        total.failures.search_exhausted += counts.failures.search_exhausted;
        total.failures.iteration_limit_reached += counts.failures.iteration_limit_reached;
        total.failures.node_limit_reached += counts.failures.node_limit_reached;
        total.failures.timeout_reached += counts.failures.timeout_reached;
        total.failures.unground_plan_step += counts.failures.unground_plan_step;
        total.failures.strategy_cannot_handle_model += counts.failures.strategy_cannot_handle_model;
        total.failures.ground_step_limit_reached += counts.failures.ground_step_limit_reached;
        total.nodes_expanded += counts.nodes_expanded;
        total.nodes_created += counts.nodes_created;
        total
    })
}

/// A goal's set of pool names: two models may write their pools in different orders.
fn set_key(goal: &[String]) -> BTreeSet<&str> {
    goal.iter().map(String::as_str).collect()
}

type Measured<'a> = (&'a World, &'a Outcomes);

/// The entry of a problem whose `models` are given with `plain` first.
fn problem_summary(models: &[Measured<'_>]) -> ProblemSummary {
    let base = models[0].0;
    let keys: Vec<HashSet<BTreeSet<&str>>> = models
        .iter()
        .map(|(world, _)| {
            world
                .goals
                .iter()
                .map(|entry| set_key(&entry.goal))
                .collect()
        })
        .collect();
    let shared: Vec<_> = base
        .goals
        .iter()
        .filter(|entry| keys.iter().all(|k| k.contains(&set_key(&entry.goal))))
        .collect();
    let shared_keys: HashSet<BTreeSet<&str>> =
        shared.iter().map(|entry| set_key(&entry.goal)).collect();
    let model_summary = |(world, outcomes): &Measured<'_>| {
        let mut summary = ModelSummary {
            model: world.model.clone(),
            refused: is_refused(outcomes),
            solved: 0,
            impossible_exhausted: 0,
            impossible_at_bound: 0,
        };
        for (entry, observation) in world.goals.iter().zip(outcomes.iter()) {
            if !shared_keys.contains(&set_key(&entry.goal)) {
                continue;
            }
            let Some(outcome) = observation.map(|observation| observation.outcome) else {
                continue;
            };
            match (entry.answer, outcome) {
                (Answer::Solvable { .. }, Outcome::Solved { .. }) => summary.solved += 1,
                (Answer::Impossible, Outcome::Failed(kind)) => match kind {
                    PlanningFailureKind::SearchExhausted => summary.impossible_exhausted += 1,
                    PlanningFailureKind::IterationLimitReached
                    | PlanningFailureKind::NodeLimitReached
                    | PlanningFailureKind::GroundStepLimitReached
                    | PlanningFailureKind::TimeoutReached => summary.impossible_at_bound += 1,
                    PlanningFailureKind::Cancelled
                    | PlanningFailureKind::LimitBroken
                    | PlanningFailureKind::StrategyCannotHandleModel
                    | PlanningFailureKind::UngroundPlanStep => {}
                },
                _ => {}
            }
        }
        summary
    };
    ProblemSummary {
        problem: base.problem.clone(),
        kind: base.kind.clone(),
        shared_goals: length(shared.len()),
        solvable_shared: length(
            shared
                .iter()
                .filter(|entry| matches!(entry.answer, Answer::Solvable { .. }))
                .count(),
        ),
        models: models.iter().map(model_summary).collect(),
    }
}

fn configuration_summary(
    measurement: &Measurement,
    index: usize,
    observed: &[Outcomes],
) -> ConfigurationSummary {
    let configuration = &measurement.configurations[index];
    let mut measured: Vec<Measured<'_>> = measurement.worlds.iter().zip(observed).collect();
    // By type and then by world name.
    measured.sort_by_key(|(world, _)| (&world.kind, &world.world));
    let worlds: Vec<WorldSummary> = measured
        .iter()
        .map(|(world, outcomes)| WorldSummary {
            world: world.world.clone(),
            kind: world.kind.clone(),
            problem: world.problem.clone(),
            model: world.model.clone(),
            refused: is_refused(outcomes),
            counts: counts_of(world, outcomes),
        })
        .collect();
    let plain = || worlds.iter().filter(|world| world.model == PLAIN);
    // The goals of a refused world were not tried, so they are not counted as missed.
    let tried = || plain().filter(|world| !world.refused);
    let kinds: BTreeSet<&str> = plain().map(|world| world.kind.as_str()).collect();
    let types = kinds
        .iter()
        .map(|&kind| TypeSummary {
            kind: kind.to_string(),
            counts: sum(tried()
                .filter(|world| world.kind == kind)
                .map(|world| &world.counts)),
        })
        .collect();

    let mut problems: BTreeMap<(&str, &str), Vec<Measured<'_>>> = BTreeMap::new();
    for entry in measured {
        let key = (entry.0.kind.as_str(), entry.0.problem.as_str());
        problems.entry(key).or_default().push(entry);
    }
    let several = problems
        .into_values()
        .filter(|models| models.len() > 1)
        .map(|mut models| {
            // `plain` first and the rest by name.
            models.sort_by_key(|(world, _)| (world.model != PLAIN, &world.model));
            problem_summary(&models)
        })
        .collect();

    let accepted = sum(plain()
        .filter(|world| ACCEPTANCE_PROBLEMS.contains(&world.problem.as_str()))
        .map(|world| &world.counts));
    let acceptance = Acceptance {
        solvable: accepted.solvable,
        solved: accepted.solved,
        impossible: accepted.impossible,
        impossible_exhausted: accepted.impossible_exhausted,
    };
    let totals = sum(tried().map(|world| &world.counts));
    ConfigurationSummary {
        configuration: configuration.name.clone(),
        options: configuration.options,
        worlds,
        types,
        problems: several,
        acceptance,
        totals,
    }
}

/// How `default` falls short of the figures ADR-0016 and ADR-0021 were accepted on: every solvable
/// goal solved, and every impossible goal reported as exhausted.
pub fn broken_acceptance(summary: &Summary) -> Option<String> {
    let default = summary
        .configurations
        .iter()
        .find(|entry| entry.configuration == DEFAULT)?;
    let found = default.acceptance;
    let holds = found.solved == found.solvable && found.impossible_exhausted == found.impossible;
    (!holds).then(|| {
        format!(
            "configuration {DEFAULT} solves {} of {} solvable goals and reports {} of {} \
             impossible goals as exhausted in the plain worlds of {}: it has to do so for all",
            found.solved,
            found.solvable,
            found.impossible_exhausted,
            found.impossible,
            ACCEPTANCE_PROBLEMS.join(", ")
        )
    })
}

/// The configurations compared on the solvable goals of plain models that every one of them
/// solved. One entry for each type and then one for the totals; empty when there is one
/// configuration.
fn comparisons(measurement: &Measurement, observed: &Observed) -> Vec<Comparison> {
    if measurement.configurations.len() < 2 {
        return Vec::new();
    }
    let plain: Vec<(usize, &World)> = measurement
        .worlds
        .iter()
        .enumerate()
        .filter(|(_, world)| world.model == PLAIN)
        .collect();
    let kinds: BTreeSet<&str> = plain.iter().map(|(_, world)| world.kind.as_str()).collect();
    kinds
        .into_iter()
        .map(Some)
        .chain([None])
        .map(|kind| {
            let mut comparison = Comparison {
                kind: kind.map(str::to_string),
                solvable: 0,
                solved_by_every: 0,
                configurations: measurement
                    .configurations
                    .iter()
                    .map(|configuration| ComparedConfiguration {
                        configuration: configuration.name.clone(),
                        nodes_expanded: 0,
                        nodes_created: 0,
                    })
                    .collect(),
            };
            let of_kind = plain
                .iter()
                .filter(|(_, world)| kind.is_none_or(|kind| world.kind == kind));
            for &(index, world) in of_kind {
                for (position, entry) in world.goals.iter().enumerate() {
                    if !matches!(entry.answer, Answer::Solvable { .. }) {
                        continue;
                    }
                    comparison.solvable += 1;
                    let calls: Option<Vec<Observation>> = observed
                        .iter()
                        .map(|configuration| {
                            configuration[index][position]
                                .filter(|call| matches!(call.outcome, Outcome::Solved { .. }))
                        })
                        .collect();
                    let Some(calls) = calls else { continue };
                    comparison.solved_by_every += 1;
                    for (sums, call) in comparison.configurations.iter_mut().zip(calls) {
                        sums.nodes_expanded += call.nodes_expanded;
                        sums.nodes_created += call.nodes_created;
                    }
                }
            }
            comparison
        })
        .collect()
}

/// The summary of one run.
pub fn summarise(measurement: &Measurement, observed: &Observed) -> Summary {
    Summary {
        bounds: measurement.bounds,
        configurations: observed
            .iter()
            .enumerate()
            .map(|(index, outcomes)| configuration_summary(measurement, index, outcomes))
            .collect(),
        comparisons: comparisons(measurement, observed),
    }
}

/// The summary file's text.
pub fn serialize(summary: &Summary) -> String {
    let text = serde_json::to_string_pretty(summary).expect("a summary serializes");
    format!("{text}\n")
}

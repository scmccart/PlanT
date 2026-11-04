//! The corpus conformance harness (`[[test]] harness = false`): `cargo test -p plant-planner
//! --test corpus`.
//!
//! Walks every scenario file under the shared root-level `corpus/`, loads it via
//! [`corpus::validate::load_scenario_file`] (Task 15), and checks its `expect`ation by mirroring
//! `dotnet/tests/PlanT.ScenarioTests/ExpectationChecker.cs` (`openspec/changes/archive/2026-08-03-rust-port/design.md`,
//! "Use Case: Corpus conformance run"). Any load failure is itself a failed trial — never a
//! skip — and every check failure names the case and the specific mismatch.

#[path = "corpus/mod.rs"]
mod corpus;

use std::collections::HashSet;
use std::path::{Path, PathBuf};

use corpus::model::{Expectation, Scenario};
use corpus::ordering::{check_all_orderings, ordering_cases};
use corpus::validate::load_scenario_file;
use libtest_mimic::{Arguments, Failed, Trial};
use plant_planner::{
    Cost, Plan, PlanningFailure, PlanningFailureKind, PlanningSuccess, SchemaSet,
    SchemaValidationError, SchemaValidationErrorKind, SchemaValidationErrors, UngroundedStep,
};
use plant_unification::GroundFact;

/// The areas the corpus's coverage plan calls for
/// (`openspec/changes/archive/2026-07-07-scenario-test-corpus/design.md`'s Corpus Coverage Plan) — mirrors
/// `dotnet/tests/PlanT.ScenarioTests/CorpusTests.cs`'s `RequiredAreas`.
const REQUIRED_AREAS: &[&str] = &["Bindings", "Domains", "Failures", "Soundness", "Validation"];

fn main() {
    let args = Arguments::from_args();

    let corpus_root = corpus_root();
    let files = collect_scenario_files(&corpus_root);

    let mut trials = Vec::with_capacity(files.len() + 2);
    trials.push(corpus_not_empty_trial(files.clone()));
    trials.push(required_areas_populated_trial(&corpus_root, files.clone()));

    for (relative, path) in files {
        trials.push(scenario_trial(relative, path));
    }

    libtest_mimic::run(&args, trials).exit();
}

/// Resolves the corpus root the same way every other test target in this crate does:
/// `{CARGO_MANIFEST_DIR}/../../../corpus`.
fn corpus_root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../corpus")
}

/// Walks `corpus_root` for `**/*.json`, pairing each file with its path relative to the root
/// (e.g. `Domains/firewood-basic.json`), sorted by ordinal (byte) ordering over that relative
/// path — matching `CorpusTests.ScenarioFiles`'s `StringComparer.Ordinal` sort.
fn collect_scenario_files(corpus_root: &Path) -> Vec<(String, PathBuf)> {
    let mut files: Vec<(String, PathBuf)> = Vec::new();
    collect_scenario_files_into(corpus_root, corpus_root, &mut files);
    files.sort_by(|(a, _), (b, _)| a.as_bytes().cmp(b.as_bytes()));
    files
}

fn collect_scenario_files_into(root: &Path, dir: &Path, out: &mut Vec<(String, PathBuf)>) {
    let Ok(entries) = std::fs::read_dir(dir) else {
        return;
    };

    for entry in entries.flatten() {
        let path = entry.path();
        if path.is_dir() {
            collect_scenario_files_into(root, &path, out);
        } else if path.extension().is_some_and(|ext| ext == "json") {
            let relative = path
                .strip_prefix(root)
                .unwrap_or(&path)
                .to_string_lossy()
                .replace('\\', "/");
            out.push((relative, path));
        }
    }
}

/// `area::case-name` — `area` is the first path component under `corpus/` (e.g. `Domains`),
/// `case-name` the file stem (e.g. `firewood-basic`). Mirrors the design's
/// `corpus::Domains::firewood-basic` naming (module-path prefix supplied by `cargo test --test
/// corpus`, which this trial name feeds).
fn trial_name(relative: &str) -> String {
    let path = Path::new(relative);
    let area = path.components().next().map_or_else(
        || "unknown-area".to_string(),
        |component| component.as_os_str().to_string_lossy().into_owned(),
    );
    let case_name = path.file_stem().map_or_else(
        || relative.to_string(),
        |stem| stem.to_string_lossy().into_owned(),
    );
    format!("{area}::{case_name}")
}

fn scenario_trial(relative: String, path: PathBuf) -> Trial {
    Trial::test(trial_name(&relative), move || {
        let scenario = load_scenario_file(&path)
            .map_err(|err| Failed::from(format!("scenario '{relative}': {err}")))?;
        check_scenario(&relative, &scenario).map_err(Failed::from)
    })
}

fn corpus_not_empty_trial(files: Vec<(String, PathBuf)>) -> Trial {
    Trial::test("meta::corpus-is-not-empty", move || {
        if files.is_empty() {
            Err(Failed::from(
                "expected at least one scenario file under the corpus root.".to_string(),
            ))
        } else {
            Ok(())
        }
    })
}

fn required_areas_populated_trial(corpus_root: &Path, files: Vec<(String, PathBuf)>) -> Trial {
    let corpus_root_display = corpus_root.display().to_string();
    Trial::test("meta::required-areas-populated", move || {
        let missing: Vec<&str> = REQUIRED_AREAS
            .iter()
            .filter(|area| {
                !files
                    .iter()
                    .any(|(relative, _)| relative.starts_with(&format!("{area}/")))
            })
            .copied()
            .collect();

        if missing.is_empty() {
            Ok(())
        } else {
            Err(Failed::from(format!(
                "expected at least one scenario file under each of {REQUIRED_AREAS:?} in '{corpus_root_display}', \
                 but found none for {missing:?}."
            )))
        }
    })
}

// ============================================================================
// Expectation checking — mirrors ExpectationChecker.cs
// ============================================================================

/// Registers `scenario`'s schemas and checks its expectation. For `SchemaRejection` the
/// registration outcome IS the expectation and the check stops there; every other expectation
/// requires registration to succeed and then runs `planner::plan`.
fn check_scenario(label: &str, scenario: &Scenario) -> Result<(), String> {
    let schema_result = SchemaSet::create(scenario.schemas.clone());

    if let Expectation::SchemaRejection { error_kinds } = &scenario.expectation {
        return check_schema_rejection(label, error_kinds, schema_result);
    }

    let schemas = schema_result.map_err(|errors| {
        format!(
            "scenario '{label}': schema registration failed unexpectedly: {}",
            describe_errors(&errors)
        )
    })?;

    let plan_result = plant_planner::plan(
        &scenario.initial_state,
        &schemas,
        &scenario.goal,
        &scenario.options,
    );

    report_nodes_expanded(label, &plan_result);

    // Captured before `plan_result` is consumed below: the "default" ordering case is this very
    // run, so the invariance check (when a `nodesExpanded` pin is present) re-plans under the
    // other ten orderings only — eleven planning runs total per pinned scenario, matching the
    // design's "The cost is eleven planning runs per pinned scenario", not twelve.
    let default_nodes_expanded = match &plan_result {
        Ok(success) => success.diagnostics().nodes_expanded(),
        Err(failure) => failure.diagnostics().nodes_expanded(),
    };

    match &scenario.expectation {
        Expectation::AlreadySatisfied => check_already_satisfied(label, plan_result),
        Expectation::Failure {
            failure_kind,
            ungrounded_schema,
            ungrounded_symbol,
            nodes_expanded,
        } => {
            check_planning_failure(
                label,
                *failure_kind,
                ungrounded_schema.as_deref(),
                ungrounded_symbol.as_deref(),
                plan_result,
            )?;
            check_optional_nodes_expanded_invariant(
                label,
                scenario,
                &schemas,
                *nodes_expanded,
                default_nodes_expanded,
            )
        }
        Expectation::Plan {
            steps,
            length,
            total_cost,
            max_total_cost,
            nodes_expanded,
        } => {
            check_plan(
                label,
                scenario,
                steps.as_deref(),
                *length,
                *total_cost,
                *max_total_cost,
                plan_result,
            )?;
            check_optional_nodes_expanded_invariant(
                label,
                scenario,
                &schemas,
                *nodes_expanded,
                default_nodes_expanded,
            )
        }
        Expectation::SchemaRejection { .. } => {
            unreachable!("SchemaRejection is handled before schema registration runs")
        }
    }
}

/// Runs [`check_nodes_expanded_invariant`] when a `nodesExpanded` pin is present, otherwise
/// succeeds trivially. Shared by the `Failure` and `Plan` expectation arms of `check_scenario`,
/// which both carry an optional pin checked the same way.
fn check_optional_nodes_expanded_invariant(
    label: &str,
    scenario: &Scenario,
    schemas: &SchemaSet,
    nodes_expanded: Option<u64>,
    default_nodes_expanded: u64,
) -> Result<(), String> {
    match nodes_expanded {
        Some(expected) => check_nodes_expanded_invariant(
            label,
            scenario,
            schemas,
            expected,
            default_nodes_expanded,
        ),
        None => Ok(()),
    }
}

/// Checks a `nodesExpanded` pin under all eleven orderings `corpus/FORMAT.md`'s "Optional
/// node-count pin" specifies (the default, canonical ascending, canonical reversed, and eight
/// seeded shuffles) — a scenario whose pinned count depends on candidate order is a scenario bug,
/// caught here rather than left to luck (design "The `nodesExpanded` expectation").
/// `default_nodes_expanded` is the count `check_scenario` already measured for the default
/// ordering, reused here instead of re-planning under it a second time.
fn check_nodes_expanded_invariant(
    label: &str,
    scenario: &Scenario,
    schemas: &SchemaSet,
    expected: u64,
    default_nodes_expanded: u64,
) -> Result<(), String> {
    let cases = ordering_cases(&scenario.initial_state, &scenario.name);
    check_all_orderings(label, expected, &cases, |case| {
        if case.ordering.is_none() {
            return default_nodes_expanded;
        }

        let options = scenario
            .options
            .clone()
            .with_candidate_ordering(case.ordering.clone());
        let result =
            plant_planner::plan(&scenario.initial_state, schemas, &scenario.goal, &options);
        match &result {
            Ok(success) => success.diagnostics().nodes_expanded(),
            Err(failure) => failure.diagnostics().nodes_expanded(),
        }
    })
}

/// Task 1's baseline-measurement hook (epic 14 plan): prints `nodesExpanded` for `label` when the
/// `PLANT_REPORT_NODES_EXPANDED` environment variable is set to anything at all, and is silent
/// otherwise so an ordinary `cargo test` run is unchanged. Covers both outcomes a scenario with a
/// planner call can produce — `PlanningSuccess` and `PlanningFailure` both carry
/// `diagnostics().nodes_expanded()` — so a scenario whose expectation is `SchemaRejection` (no
/// planner call at all) is the only kind never reported; `check_scenario` returns before this is
/// ever reached for that case.
fn report_nodes_expanded(label: &str, plan_result: &Result<PlanningSuccess, PlanningFailure>) {
    if std::env::var_os("PLANT_REPORT_NODES_EXPANDED").is_none() {
        return;
    }

    let nodes_expanded = match plan_result {
        Ok(success) => success.diagnostics().nodes_expanded(),
        Err(failure) => failure.diagnostics().nodes_expanded(),
    };
    println!("nodesExpanded: {label} = {nodes_expanded}");
}

fn check_schema_rejection(
    label: &str,
    expected_kinds: &[SchemaValidationErrorKind],
    schema_result: Result<SchemaSet, SchemaValidationErrors>,
) -> Result<(), String> {
    let Err(errors) = schema_result else {
        return Err(format!(
            "scenario '{label}': expected schema registration to fail with {expected_kinds:?} but \
             it succeeded."
        ));
    };

    let actual_kinds: HashSet<SchemaValidationErrorKind> =
        errors.iter().map(SchemaValidationError::kind).collect();
    let missing: Vec<SchemaValidationErrorKind> = expected_kinds
        .iter()
        .filter(|kind| !actual_kinds.contains(kind))
        .copied()
        .collect();

    if !missing.is_empty() {
        return Err(format!(
            "scenario '{label}': expected schema rejection to include {missing:?} but the errors \
             were {}.",
            describe_errors(&errors)
        ));
    }

    Ok(())
}

fn check_already_satisfied(
    label: &str,
    plan_result: Result<PlanningSuccess, PlanningFailure>,
) -> Result<(), String> {
    let success = plan_result.map_err(|failure| {
        format!(
            "scenario '{label}': expected the goal already satisfied (empty plan) but planning \
             failed with '{:?}'.",
            failure.kind()
        )
    })?;

    let plan = success.plan();
    if !plan.is_empty() {
        return Err(format!(
            "scenario '{label}': expected the empty plan (goal already satisfied) but planner \
             returned [{plan}] (cost {}).",
            plan.total_cost().value()
        ));
    }

    let nodes_expanded = success.diagnostics().nodes_expanded();
    if nodes_expanded != 0 {
        return Err(format!(
            "scenario '{label}': expected zero nodes expanded (goal already satisfied) but \
             planner reported {nodes_expanded}."
        ));
    }

    Ok(())
}

fn check_planning_failure(
    label: &str,
    expected: PlanningFailureKind,
    expected_ungrounded_schema: Option<&str>,
    expected_ungrounded_symbol: Option<&str>,
    plan_result: Result<PlanningSuccess, PlanningFailure>,
) -> Result<(), String> {
    let failure = match plan_result {
        Ok(success) => {
            return Err(format!(
                "scenario '{label}': expected planning failure '{expected:?}' but planner \
                 returned a plan: [{}].",
                success.plan()
            ));
        }
        Err(failure) => failure,
    };

    if failure.kind() != expected {
        return Err(format!(
            "scenario '{label}': expected planning failure '{expected:?}' but got '{:?}'.",
            failure.kind()
        ));
    }

    if let Some(expected_schema) = expected_ungrounded_schema {
        let actual = failure.ungrounded().map(UngroundedStep::schema_name);
        if actual != Some(expected_schema) {
            return Err(format!(
                "scenario '{label}': expected ungroundedSchema '{expected_schema}' but got \
                 {actual:?}."
            ));
        }
    }

    if let Some(expected_symbol) = expected_ungrounded_symbol {
        let actual = failure.ungrounded().map(UngroundedStep::offending_symbol);
        if actual != Some(expected_symbol) {
            return Err(format!(
                "scenario '{label}': expected ungroundedSymbol '{expected_symbol}' but got \
                 {actual:?}."
            ));
        }
    }

    Ok(())
}

#[allow(clippy::too_many_arguments)]
fn check_plan(
    label: &str,
    scenario: &Scenario,
    expected_steps: Option<&[GroundFact]>,
    expected_length: Option<usize>,
    expected_total_cost: Option<Cost>,
    expected_max_total_cost: Option<Cost>,
    plan_result: Result<PlanningSuccess, PlanningFailure>,
) -> Result<(), String> {
    let success = plan_result.map_err(|failure| {
        format!(
            "scenario '{label}': expected a plan but planning failed with '{:?}'.",
            failure.kind()
        )
    })?;
    let plan = success.plan();

    if let Some(expected_steps) = expected_steps {
        let actual = plan.steps();
        let matches = actual.len() == expected_steps.len()
            && actual.iter().zip(expected_steps).all(|(step, expected)| {
                step.schema_name() == expected.functor() && step.arguments() == expected.args()
            });

        if !matches {
            return Err(format!(
                "scenario '{label}': expected plan [{}] but planner returned [{plan}].",
                format_ground_facts(expected_steps)
            ));
        }
    }

    if let Some(expected_length) = expected_length {
        if plan.steps().len() != expected_length {
            return Err(format!(
                "scenario '{label}': expected a plan of length {expected_length} but planner \
                 returned {} steps: [{plan}].",
                plan.steps().len()
            ));
        }
    }

    if let Some(expected_cost) = expected_total_cost {
        if plan.total_cost() != expected_cost {
            return Err(format!(
                "scenario '{label}': expected total cost {} but planner returned {} for plan \
                 [{plan}].",
                expected_cost.value(),
                plan.total_cost().value()
            ));
        }
    }

    if let Some(max_cost) = expected_max_total_cost {
        if plan.total_cost() > max_cost {
            return Err(format!(
                "scenario '{label}': expected total cost <= {} but planner returned {} for plan \
                 [{plan}].",
                max_cost.value(),
                plan.total_cost().value()
            ));
        }
    }

    check_plan_soundness(label, scenario, plan)
}

/// Every `plan` expectation is checked for soundness regardless of which property fields were
/// specified above — a property-based expectation must not be able to pass with an unsound plan
/// (`corpus/FORMAT.md`, "Expectation kinds").
fn check_plan_soundness(label: &str, scenario: &Scenario, plan: &Plan) -> Result<(), String> {
    let simulation = plan.simulate(&scenario.initial_state).map_err(|failure| {
        format!(
            "scenario '{label}': plan [{plan}] failed to simulate at step {} ('{}'); missing \
             [{}].",
            failure.failed_step_index(),
            failure.failed_step(),
            format_ground_facts(failure.missing_preconditions())
        )
    })?;

    if scenario
        .goal
        .is_satisfied_by(simulation.final_state())
        .is_none()
    {
        return Err(format!(
            "scenario '{label}': plan [{plan}] simulated successfully but did not satisfy the \
             goal [{}] in the final state.",
            scenario
                .goal
                .conditions()
                .iter()
                .map(ToString::to_string)
                .collect::<Vec<_>>()
                .join(", ")
        ));
    }

    Ok(())
}

fn describe_errors(errors: &SchemaValidationErrors) -> String {
    errors
        .iter()
        .map(|error| error.message().to_string())
        .collect::<Vec<_>>()
        .join("; ")
}

fn format_ground_facts(facts: &[GroundFact]) -> String {
    facts
        .iter()
        .map(ToString::to_string)
        .collect::<Vec<_>>()
        .join(", ")
}

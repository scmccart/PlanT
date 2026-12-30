//! The corpus conformance harness (`[[test]] harness = false`): `cargo test -p planter-planner
//! --test corpus`.
//!
//! Walks every scenario file under the shared root-level `corpus/`, loads it via
//! [`corpus::validate::load_scenario_file`] (Task 15), and checks its `expect`ation by mirroring
//! `dotnet/tests/Planter.ScenarioTests/ExpectationChecker.cs` (`openspec/changes/archive/2026-08-03-rust-port/design.md`,
//! "Use Case: Corpus conformance run"). Any load failure is itself a failed trial — never a
//! skip — and every check failure names the case and the specific mismatch.

#[path = "corpus/mod.rs"]
mod corpus;

use std::collections::HashSet;
use std::path::{Path, PathBuf};

use corpus::backward::with_settings;
use corpus::files::{collect_scenario_files, corpus_root};
use corpus::model::{Expectation, Refusal, Scenario};
use corpus::ordering::{check_all_orderings, ordering_cases};
use corpus::validate::load_scenario_file;
use libtest_mimic::{Arguments, Failed, Trial};
use planter_fact_store::State;
use planter_planner::{
    Cost, Limit, LimitBreach, OperatorSchema, Plan, PlannerOptions, PlanningFailure,
    PlanningFailureKind, PlanningStrategy, PlanningSuccess, RefusalReason, SchemaSet,
    SchemaValidationError, SchemaValidationErrorKind, SchemaValidationErrors, StrategyRefusal,
    UngroundedStep,
};
use planter_unification::{Fact, GroundFact, Term};

/// The areas the corpus's coverage plan calls for
/// (`openspec/changes/archive/2026-07-07-scenario-test-corpus/design.md`'s Corpus Coverage Plan) — mirrors
/// `dotnet/tests/Planter.ScenarioTests/CorpusTests.cs`'s `RequiredAreas`.
const REQUIRED_AREAS: &[&str] = &[
    "Bindings",
    "Domains",
    "Failures",
    "Forward",
    "Limits",
    "Numbers",
    "Soundness",
    "Validation",
];

fn main() {
    let args = Arguments::from_args();

    let corpus_root = corpus_root();
    let files = collect_scenario_files(&corpus_root);

    let mut trials = Vec::with_capacity(files.len() + 2);
    trials.push(corpus_not_empty_trial(files.clone()));
    trials.push(required_areas_populated_trial(&corpus_root, files.clone()));
    trials.extend(node_limit_check_trials());

    for (relative, path) in files {
        trials.push(scenario_trial(relative, path));
    }

    libtest_mimic::run(&args, trials).exit();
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
// The runner's own `nodeLimitReached` check (specs/scenario-corpus, "The format expresses the
// created-node limit"). The corpus binary has no `#[test]` functions, so these are trials; they
// feed `check_scenario` synthetic scenarios and assert on whether the runner accepts them.
// ============================================================================

/// The `Fill` world (`corpus/FORMAT.md` and the created-node-limit design): no facts, one schema
/// adding `done`, `p(a)` and `p(b)`, goal `done` plus `n` conditions `p(?v1)` to `p(?vn)`, so one
/// expansion has `3^n` children.
fn fill_scenario_json(n: usize, options: &str, expect: &str) -> String {
    let options = [r#""strategy": "backward""#, options]
        .into_iter()
        .filter(|option| !option.is_empty())
        .collect::<Vec<_>>()
        .join(", ");
    let mut goal = vec!["\"done\"".to_string()];
    goal.extend((1..=n).map(|index| format!("\"p(?v{index})\"")));
    format!(
        r#"{{
          "name": "fill",
          "facts": [],
          "schemas": [ {{ "name": "Fill", "add": ["done", "p(a)", "p(b)"], "cost": 1 }} ],
          "goal": [{}],
          "options": {{ {options} }},
          "expect": {expect}
        }}"#,
        goal.join(", ")
    )
}

fn check_json(json: &str) -> Result<(), String> {
    let scenario = corpus::validate::load_scenario_str("fill.json", "fill", json)
        .map_err(|error| format!("the scenario did not load: {error}"))?;
    check_scenario("fill", &scenario)
}

fn node_limit_check_trials() -> Vec<Trial> {
    const NODE_LIMIT: &str = r#"{ "kind": "failure", "failureKind": "nodeLimitReached" }"#;
    const ITERATION_LIMIT: &str =
        r#"{ "kind": "failure", "failureKind": "iterationLimitReached" }"#;

    vec![
        Trial::test(
            "meta::node-limit-check-accepts-the-limit-the-scenario-set",
            || {
                // 243 children and a limit of 5: the planner stops at 5 created, which is the limit.
                check_json(&fill_scenario_json(
                    5,
                    r#""maxNodesCreated": 243"#,
                    NODE_LIMIT,
                ))
                .map_err(Failed::from)
            },
        ),
        Trial::test(
            "meta::node-limit-check-accepts-the-library-default-when-none-is-set",
            || {
                // No `maxNodesCreated`: the runner must require 200,000 created, which is what the
                // planner creates (3^12 = 531,441 children).
                check_json(&fill_scenario_json(12, "", NODE_LIMIT)).map_err(Failed::from)
            },
        ),
        Trial::test(
            "meta::node-limit-check-rejects-a-scenario-when-the-planner-returns-the-iteration-cap",
            || {
                // `maxIterations` 0 trips the iteration cap before the root is expanded.
                let json = fill_scenario_json(2, r#""maxIterations": 0"#, NODE_LIMIT);
                match check_json(&json) {
                    Err(message)
                        if message.contains("NodeLimitReached")
                            && message.contains("IterationLimitReached") =>
                    {
                        Ok(())
                    }
                    other => Err(Failed::from(format!(
                        "expected the runner to name both kinds in a rejection, got {other:?}"
                    ))),
                }
            },
        ),
        Trial::test(
            "meta::node-limit-check-rejects-a-scenario-that-expects-the-iteration-cap-when-the-limit-trips",
            || {
                let json = fill_scenario_json(2, r#""maxNodesCreated": 5"#, ITERATION_LIMIT);
                match check_json(&json) {
                    Err(message)
                        if message.contains("IterationLimitReached")
                            && message.contains("NodeLimitReached") =>
                    {
                        Ok(())
                    }
                    other => Err(Failed::from(format!(
                        "expected the runner to name both kinds in a rejection, got {other:?}"
                    ))),
                }
            },
        ),
        Trial::test(
            "meta::node-limit-check-rejects-a-scenario-when-the-planner-returns-a-plan",
            || {
                // 244 nodes are exactly enough, so the planner returns the plan.
                let json = fill_scenario_json(5, r#""maxNodesCreated": 244"#, NODE_LIMIT);
                match check_json(&json) {
                    Err(message) if message.contains("returned a plan") => Ok(()),
                    other => Err(Failed::from(format!(
                        "expected the runner to reject a plan, got {other:?}"
                    ))),
                }
            },
        ),
        Trial::test(
            "meta::node-limit-check-accepts-the-plan-with-exactly-enough-nodes",
            || {
                let expect =
                    r#"{ "kind": "plan", "steps": ["Fill"], "totalCost": 1, "nodesExpanded": 2 }"#;
                // The pin is checked under eleven candidate orderings; the world has no facts, so
                // all eleven agree.
                check_json(&fill_scenario_json(5, r#""maxNodesCreated": 244"#, expect))
                    .map_err(Failed::from)
            },
        ),
    ]
}

// ============================================================================
// Expectation checking — mirrors ExpectationChecker.cs
// ============================================================================

/// Registers `scenario`'s schemas and checks its expectation. For `SchemaRejection` the
/// registration outcome IS the expectation and the check stops there; every other expectation
/// requires registration to succeed and then runs `planner::plan`.
fn check_scenario(label: &str, scenario: &Scenario) -> Result<(), String> {
    let schema_result = scenario.register();

    if let Expectation::SchemaRejection { error_kinds } = &scenario.expectation {
        return check_schema_rejection(label, error_kinds, schema_result);
    }

    let schemas = schema_result.map_err(|errors| {
        format!(
            "scenario '{label}': schema registration failed unexpectedly: {}",
            describe_errors(&errors)
        )
    })?;

    let plan_result = planter_planner::plan(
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
            refusal,
            broken_limit,
            broken_at_step,
            nodes_expanded,
        } => {
            check_limit(
                label,
                &scenario.limits,
                *broken_limit,
                *broken_at_step,
                &plan_result,
            )?;
            check_planning_failure(
                label,
                *failure_kind,
                ungrounded_schema.as_deref(),
                ungrounded_symbol.as_deref(),
                refusal.as_ref(),
                &scenario.options,
                scenario
                    .schemas
                    .iter()
                    .flat_map(OperatorSchema::add_list)
                    .any(|effect| effect.as_fact().is_none()),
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
            compare_with_forward(label, scenario, &schemas, &plan_result)?;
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

/// Plans a `backward` scenario that found a plan once more with `forward`, whose plan must cost no
/// more (`corpus/FORMAT.md`, "Every backward plan is planned forward too").
fn compare_with_forward(
    label: &str,
    scenario: &Scenario,
    schemas: &SchemaSet,
    backward: &Result<PlanningSuccess, PlanningFailure>,
) -> Result<(), String> {
    let (PlanningStrategy::Backward(_), Ok(backward)) = (scenario.options.strategy(), backward)
    else {
        return Ok(());
    };
    let options = scenario
        .options
        .clone()
        .with_strategy(PlanningStrategy::Forward);
    let forward = planter_planner::plan(&scenario.initial_state, schemas, &scenario.goal, &options);
    match forward {
        Ok(forward) => {
            let (cost, limit) = (forward.plan().total_cost(), backward.plan().total_cost());
            if cost.value() > limit.value() {
                return Err(format!(
                    "scenario '{label}': the plan of 'forward' costs {}, and that of 'backward' \
                     costs {}: [{}].",
                    cost.value(),
                    limit.value(),
                    forward.plan()
                ));
            }
            Ok(())
        }
        Err(failure)
            if failure.kind() == PlanningFailureKind::StrategyCannotHandleModel
                && schemas.schemas().iter().any(has_unbound_parameter) =>
        {
            Ok(())
        }
        Err(failure) => Err(format!(
            "scenario '{label}': 'backward' returned a plan and 'forward' failed with '{:?}'.",
            failure.kind()
        )),
    }
}

fn has_unbound_parameter(schema: &OperatorSchema) -> bool {
    schema.parameters().iter().any(|parameter| {
        !schema
            .preconditions()
            .iter()
            .flat_map(Fact::args)
            .any(|term| matches!(term, Term::Variable(variable) if variable == parameter))
    })
}

/// Checks a forward scenario's `nodesExpanded` pin from the facts as written, which
/// `check_scenario` has already planned, and from the same facts in reverse order.
fn check_nodes_expanded_from_both_fact_orders(
    label: &str,
    scenario: &Scenario,
    schemas: &SchemaSet,
    expected: u64,
    as_written: u64,
) -> Result<(), String> {
    let reversed = State::from_facts(scenario.facts.iter().rev().cloned());
    let result = planter_planner::plan(&reversed, schemas, &scenario.goal, &scenario.options);
    let reversed = match &result {
        Ok(success) => success.diagnostics().nodes_expanded(),
        Err(failure) => failure.diagnostics().nodes_expanded(),
    };
    for (run, actual) in [
        ("the facts as written", as_written),
        ("the facts reversed", reversed),
    ] {
        if actual != expected {
            return Err(format!(
                "scenario '{label}': expected nodesExpanded {expected} but got {actual} from \
                 {run}."
            ));
        }
    }
    Ok(())
}

/// Runs the invariance check of the scenario's strategy when a `nodesExpanded` pin is present,
/// otherwise succeeds trivially. Shared by the `Failure` and `Plan` expectation arms of `check_scenario`,
/// which both carry an optional pin checked the same way.
fn check_optional_nodes_expanded_invariant(
    label: &str,
    scenario: &Scenario,
    schemas: &SchemaSet,
    nodes_expanded: Option<u64>,
    default_nodes_expanded: u64,
) -> Result<(), String> {
    let forward = !matches!(scenario.options.strategy(), PlanningStrategy::Backward(_));
    match nodes_expanded {
        Some(expected) if forward => check_nodes_expanded_from_both_fact_orders(
            label,
            scenario,
            schemas,
            expected,
            default_nodes_expanded,
        ),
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

        let options = with_settings(scenario.options.clone(), |s| {
            s.with_candidate_ordering(case.ordering.clone())
        });
        let result =
            planter_planner::plan(&scenario.initial_state, schemas, &scenario.goal, &options);
        match &result {
            Ok(success) => success.diagnostics().nodes_expanded(),
            Err(failure) => failure.diagnostics().nodes_expanded(),
        }
    })
}

/// Task 1's baseline-measurement hook (epic 14 plan): prints `nodesExpanded` for `label` when the
/// `PLANTER_REPORT_NODES_EXPANDED` environment variable is set to anything at all, and is silent
/// otherwise so an ordinary `cargo test` run is unchanged. Covers both outcomes a scenario with a
/// planner call can produce — `PlanningSuccess` and `PlanningFailure` both carry
/// `diagnostics().nodes_expanded()` — so a scenario whose expectation is `SchemaRejection` (no
/// planner call at all) is the only kind never reported; `check_scenario` returns before this is
/// ever reached for that case.
fn report_nodes_expanded(label: &str, plan_result: &Result<PlanningSuccess, PlanningFailure>) {
    if std::env::var_os("PLANTER_REPORT_NODES_EXPANDED").is_none() {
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

/// Checks what a failure says about a limit (`corpus/FORMAT.md`, "Limit shape"): which one, where
/// it broke, and that nothing was searched when no search was needed. A failure that should name
/// no limit must name none.
fn check_limit(
    label: &str,
    limits: &[Limit],
    broken_limit: Option<usize>,
    broken_at_step: Option<usize>,
    plan_result: &Result<PlanningSuccess, PlanningFailure>,
) -> Result<(), String> {
    let Err(failure) = plan_result else {
        return Ok(()); // the check of the kind reports the plan
    };
    let named = failure
        .breach()
        .map(LimitBreach::limit)
        .or(failure.impossible_by());
    let expected = broken_limit.map(|position| &limits[position]);
    if named != expected {
        return Err(format!(
            "scenario '{label}': expected the failure to name the limit {expected:?} but it names \
             {named:?}."
        ));
    }
    let step = failure.breach().and_then(LimitBreach::step_index);
    if step != broken_at_step {
        return Err(format!(
            "scenario '{label}': expected the limit to break at step {broken_at_step:?} but got \
             {step:?}."
        ));
    }
    let created = failure.diagnostics().nodes_created();
    if named.is_some() && step.is_none() && created != 0 {
        return Err(format!(
            "scenario '{label}': expected no search but {created} nodes were created."
        ));
    }
    Ok(())
}

fn refusal_of(refusal: &StrategyRefusal) -> Refusal {
    let operator = refusal.operator().map(str::to_string);
    match refusal.reason() {
        RefusalReason::UnboundParameter { parameter } => Refusal::Parameter {
            operator: operator.expect("a parameter belongs to an operator"),
            parameter: parameter.to_string(),
        },
        RefusalReason::Numbers => Refusal::Numbers { operator },
        other => panic!("the corpus format has no form for the refusal {other:?}"),
    }
}

#[allow(clippy::too_many_arguments)]
fn check_planning_failure(
    label: &str,
    expected: PlanningFailureKind,
    expected_ungrounded_schema: Option<&str>,
    expected_ungrounded_symbol: Option<&str>,
    expected_refusal: Option<&Refusal>,
    options: &PlannerOptions,
    makes_steps_in_search: bool,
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

    // `corpus/FORMAT.md`, "Expectation kinds": a `nodeLimitReached` failure must have created
    // exactly as many nodes as the limit the scenario ran under, its own or the library default.
    if expected == PlanningFailureKind::NodeLimitReached {
        let created = failure.diagnostics().nodes_created();
        let node_limit_in_force = options.max_nodes_created();
        if Some(created) != node_limit_in_force {
            return Err(format!(
                "scenario '{label}': expected nodesCreated to equal the created-node limit in \
                 force ({node_limit_in_force:?}) but got {created}."
            ));
        }
    }

    // The same for the ground-step limit. No refusal comes after a node, and neither does this
    // limit when setup makes every step.
    if expected == PlanningFailureKind::GroundStepLimitReached {
        let held = failure.diagnostics().ground_steps();
        if Some(held) != options.max_ground_steps() {
            return Err(format!(
                "scenario '{label}': expected groundSteps to equal the limit in force ({:?}) but \
                 got {held}.",
                options.max_ground_steps()
            ));
        }
    }
    let counts = (
        failure.diagnostics().nodes_expanded(),
        failure.diagnostics().nodes_created(),
    );
    let before_any_node = match expected {
        PlanningFailureKind::GroundStepLimitReached => !makes_steps_in_search,
        PlanningFailureKind::StrategyCannotHandleModel => true,
        _ => false,
    };
    if before_any_node && counts != (0, 0) {
        return Err(format!(
            "scenario '{label}': expected no node before '{expected:?}' but {} were expanded and \
             {} created.",
            counts.0, counts.1
        ));
    }

    if let Some(expected) = expected_refusal {
        let actual = failure.refusal();
        if actual.map(refusal_of).as_ref() != Some(expected) {
            return Err(format!(
                "scenario '{label}': expected the refusal {expected:?} but got {actual:?}."
            ));
        }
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

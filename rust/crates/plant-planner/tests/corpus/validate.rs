//! Scenario validation: turns the raw [`crate::model`] DTOs into a validated
//! [`crate::model::Scenario`], or a [`ScenarioLoadError`] naming the file and the violated rule.
//!
//! Ports `dotnet/tests/PlanT.ScenarioTests/ScenarioLoader.cs`: every "malformed files always
//! fail" rule in `corpus/FORMAT.md` is enforced here, and nowhere silently skipped.

use std::fs;
use std::path::Path;
use std::sync::Arc;

use plant_fact_store::State;
use plant_planner::{
    ActionCost, Cost, Goal, OperatorSchema, PlannerOptions, PlanningFailureKind,
    SchemaValidationErrorKind, StepArgument, StepArguments,
};
use plant_unification::{Fact, GroundFact, Term, Variable};
use serde_json;

use super::backward::{backward, with_settings};
pub use super::error::ScenarioLoadError;
use super::model::{
    CostDto, CostFunctionDto, ExpectDto, Expectation, OptionsDto, Scenario, ScenarioDto, SchemaDto,
};
use super::terms;

/// Reads and parses the scenario at `path`. The scenario's declared `name` must equal the file's
/// name without extension (`corpus/FORMAT.md`: "`name` not matching the file's name").
///
/// # Errors
///
/// Returns [`ScenarioLoadError`] if the file could not be read, parsed, or validated.
pub fn load_scenario_file(path: &Path) -> Result<Scenario, ScenarioLoadError> {
    let display_path = path.display().to_string();
    let json = fs::read_to_string(path).map_err(|io_error| {
        ScenarioLoadError::new(
            display_path.clone(),
            format!("the file could not be read: {io_error}"),
        )
    })?;
    let expected_name = path
        .file_stem()
        .and_then(|stem| stem.to_str())
        .unwrap_or_default()
        .to_string();

    load_scenario_str(&display_path, &expected_name, &json)
}

/// Parses `json` as a scenario, requiring its declared `name` to equal `expected_name`. Exposed
/// separately from [`load_scenario_file`] so deserialization and validation are unit-testable
/// without touching disk; `path` is carried only for error messages.
///
/// # Errors
///
/// Returns [`ScenarioLoadError`] if the JSON is malformed or fails validation.
pub fn load_scenario_str(
    path: &str,
    expected_name: &str,
    json: &str,
) -> Result<Scenario, ScenarioLoadError> {
    let dto: ScenarioDto = serde_json::from_str(json)
        .map_err(|err| ScenarioLoadError::new(path, format!("malformed JSON: {err}")))?;

    build(path, expected_name, dto)
}

fn build(path: &str, expected_name: &str, dto: ScenarioDto) -> Result<Scenario, ScenarioLoadError> {
    let name = match dto.name {
        Some(name) if !name.trim().is_empty() => name,
        _ => return Err(ScenarioLoadError::new(path, "'name' is required")),
    };

    if name != expected_name {
        return Err(ScenarioLoadError::new(
            path,
            format!("declared name '{name}' does not match the file name '{expected_name}'"),
        ));
    }

    let facts = build_facts(path, &dto.facts)?;
    // The goal is built before the schemas: a `goalVariableBound` cost must name a variable that
    // occurs in it.
    let goal = build_goal(path, &dto.goal)?;
    let schemas = build_schemas(path, &dto.schemas, &goal)?;
    let options = apply_options(path, backward(), dto.options)?;
    let expectation = build_expectation(path, dto.expect)?;

    Ok(Scenario {
        name,
        description: dto.description,
        initial_state: State::from_facts(facts),
        schemas,
        goal,
        options,
        expectation,
    })
}

fn build_facts(path: &str, raw: &[Option<String>]) -> Result<Vec<GroundFact>, ScenarioLoadError> {
    raw.iter()
        .map(|text| parse_ground_fact_or_throw(path, "fact", text.as_ref()))
        .collect()
}

fn build_goal(path: &str, raw: &[Option<String>]) -> Result<Goal, ScenarioLoadError> {
    let conditions: Vec<Fact> = raw
        .iter()
        .map(|text| parse_fact_or_throw(path, "goal condition", text.as_ref()))
        .collect::<Result<_, _>>()?;
    Ok(Goal::of(conditions))
}

fn build_schemas(
    path: &str,
    raw: &[Option<SchemaDto>],
    goal: &Goal,
) -> Result<Vec<OperatorSchema>, ScenarioLoadError> {
    raw.iter()
        .map(|dto| build_schema(path, dto.as_ref(), goal))
        .collect()
}

fn build_schema(
    path: &str,
    dto: Option<&SchemaDto>,
    goal: &Goal,
) -> Result<OperatorSchema, ScenarioLoadError> {
    let dto = dto.ok_or_else(|| ScenarioLoadError::new(path, "a schema entry is null"))?;

    let name = match &dto.name {
        Some(name) if !name.trim().is_empty() => name.clone(),
        _ => {
            return Err(ScenarioLoadError::new(
                path,
                "a schema is missing its 'name'",
            ));
        }
    };

    let parameters: Vec<Variable> = dto
        .parameters
        .iter()
        .map(|token| parse_parameter(path, &name, token.as_ref()))
        .collect::<Result<_, _>>()?;
    let preconditions = build_fact_list(path, &name, "precondition", &dto.preconditions)?;
    let add_list = build_fact_list(path, &name, "add", &dto.add)?;
    let delete_list = build_fact_list(path, &name, "delete", &dto.delete)?;
    let cost = parse_schema_cost(path, &name, dto.cost.clone(), goal)?;

    let schema = OperatorSchema::new(&name, parameters, preconditions, add_list, delete_list)
        .map_err(|err| ScenarioLoadError::new(path, format!("schema '{name}': {err}")))?;

    Ok(match cost {
        Some(cost) => schema.with_cost(cost),
        None => schema,
    })
}

fn parse_parameter(
    path: &str,
    schema_name: &str,
    token: Option<&String>,
) -> Result<Variable, ScenarioLoadError> {
    let token = token.ok_or_else(|| {
        ScenarioLoadError::new(
            path,
            format!("schema '{schema_name}': a parameter entry is null; expected a '?variable'"),
        )
    })?;

    // Parameters are bare "?name" tokens, not full term strings; wrapping in a synthetic
    // one-argument fact reuses the term parser's grammar (and its positioned errors) instead of
    // re-implementing variable lexing here. "p" (not "_") because a functor must start with a
    // letter — mirrors the C# loader's approach exactly.
    let wrapped = terms::parse_fact(&format!("p({token})")).map_err(|err| {
        ScenarioLoadError::new(
            path,
            format!("schema '{schema_name}': parameter '{token}' is not a valid variable ({err})"),
        )
    })?;

    match wrapped.args() {
        [Term::Variable(variable)] => Ok(variable.clone()),
        _ => Err(ScenarioLoadError::new(
            path,
            format!(
                "schema '{schema_name}': parameter '{token}' must be a '?variable', not a constant"
            ),
        )),
    }
}

fn build_fact_list(
    path: &str,
    schema_name: &str,
    list_kind: &str,
    raw: &[Option<String>],
) -> Result<Vec<Fact>, ScenarioLoadError> {
    raw.iter()
        .map(|text| {
            parse_fact_or_throw(
                path,
                &format!("schema '{schema_name}' {list_kind}"),
                text.as_ref(),
            )
        })
        .collect()
}

/// Parses a schema's `cost` field (`corpus/FORMAT.md`, "Schema shape"): a plain number becomes
/// [`ActionCost::Static`]; a `{ "fn": ... }` object is resolved against the fixed registry (today,
/// only `goalVariableBound`) into [`ActionCost::Computed`].
fn parse_schema_cost(
    path: &str,
    schema_name: &str,
    value: Option<CostDto>,
    goal: &Goal,
) -> Result<Option<ActionCost>, ScenarioLoadError> {
    let Some(value) = value else {
        return Ok(None);
    };

    match value {
        CostDto::Number(number) => {
            let cost = parse_optional_cost(path, &format!("schema '{schema_name}'"), Some(number))?
                .expect("Some(number) in always yields Some(cost) out");
            Ok(Some(ActionCost::Static(cost)))
        }
        CostDto::Function(function) => {
            build_cost_function(path, schema_name, &function, goal).map(Some)
        }
    }
}

/// Resolves a `cost` object against the fixed named-cost-function registry
/// (`corpus/FORMAT.md`, "The cost function registry"). The registry currently contains exactly
/// one function, `goalVariableBound`: it resolves `variable` through the substitution the planner
/// supplies and returns `bound` when that resolves to a constant, `unbound` otherwise — the
/// two-phase evaluation contract documented on `ActionCost` in
/// `rust/crates/plant-planner/src/schema.rs`.
fn build_cost_function(
    path: &str,
    schema_name: &str,
    dto: &CostFunctionDto,
    goal: &Goal,
) -> Result<ActionCost, ScenarioLoadError> {
    let context = format!("schema '{schema_name}' cost");

    let function_name = match dto.function.as_deref() {
        Some(name) if !name.trim().is_empty() => name,
        _ => {
            return Err(ScenarioLoadError::new(
                path,
                format!("{context}: 'fn' is required"),
            ));
        }
    };

    if function_name != "goalVariableBound" {
        return Err(ScenarioLoadError::new(
            path,
            format!(
                "{context}: unknown cost function '{function_name}'; the registry contains only \
                 'goalVariableBound'"
            ),
        ));
    }

    let variable_token = match dto.variable.as_deref() {
        Some(token) if !token.trim().is_empty() => token,
        _ => {
            return Err(ScenarioLoadError::new(
                path,
                format!("{context}: 'variable' is required for 'goalVariableBound'"),
            ));
        }
    };
    let variable = parse_variable_token(path, &context, variable_token)?;

    // Only goal variables survive standardize-apart unrenamed (`corpus/FORMAT.md`, "Why `variable`
    // must name a goal variable"); a token absent from the goal would silently stay unbound in
    // both evaluation phases.
    let occurs_in_goal = goal
        .conditions()
        .iter()
        .flat_map(Fact::args)
        .any(|term| matches!(term, Term::Variable(v) if *v == variable));
    if !occurs_in_goal {
        return Err(ScenarioLoadError::new(
            path,
            format!(
                "{context}: variable '{variable_token}' does not occur in any goal condition; \
                 'goalVariableBound' must name a goal variable"
            ),
        ));
    }

    let unbound = dto.unbound.ok_or_else(|| {
        ScenarioLoadError::new(
            path,
            format!("{context}: 'unbound' is required for 'goalVariableBound'"),
        )
    })?;
    let unbound = Cost::new(unbound).map_err(|err| {
        ScenarioLoadError::new(
            path,
            format!("{context}: unbound cost {unbound} is invalid ({err})"),
        )
    })?;

    let bound = dto.bound.ok_or_else(|| {
        ScenarioLoadError::new(
            path,
            format!("{context}: 'bound' is required for 'goalVariableBound'"),
        )
    })?;
    let bound = Cost::new(bound).map_err(|err| {
        ScenarioLoadError::new(
            path,
            format!("{context}: bound cost {bound} is invalid ({err})"),
        )
    })?;

    Ok(ActionCost::Computed(Arc::new(
        move |arguments: &StepArguments, _state: &State| match arguments.at(0) {
            StepArgument::Known(_) => bound,
            _ => unbound,
        },
    )))
}

/// Parses a bare `?variable` token outside a schema's `parameters` list (today, only
/// `cost.variable`). Mirrors [`parse_parameter`]'s wrap-in-a-synthetic-fact trick to reuse the
/// term parser's grammar and positioned errors.
fn parse_variable_token(
    path: &str,
    context: &str,
    token: &str,
) -> Result<Variable, ScenarioLoadError> {
    let wrapped = terms::parse_fact(&format!("p({token})")).map_err(|err| {
        ScenarioLoadError::new(
            path,
            format!("{context}: '{token}' is not a valid variable ({err})"),
        )
    })?;

    match wrapped.args() {
        [Term::Variable(variable)] => Ok(variable.clone()),
        _ => Err(ScenarioLoadError::new(
            path,
            format!("{context}: '{token}' must be a '?variable', not a constant"),
        )),
    }
}

fn parse_ground_fact_or_throw(
    path: &str,
    context: &str,
    text: Option<&String>,
) -> Result<GroundFact, ScenarioLoadError> {
    let text = text.ok_or_else(|| {
        ScenarioLoadError::new(
            path,
            format!("a {context} entry is null; expected a term string"),
        )
    })?;

    terms::parse_ground_fact(text)
        .map_err(|err| ScenarioLoadError::new(path, format!("{context} '{text}': {err}")))
}

fn parse_fact_or_throw(
    path: &str,
    context: &str,
    text: Option<&String>,
) -> Result<Fact, ScenarioLoadError> {
    let text = text.ok_or_else(|| {
        ScenarioLoadError::new(
            path,
            format!("a {context} entry is null; expected a term string"),
        )
    })?;

    terms::parse_fact(text)
        .map_err(|err| ScenarioLoadError::new(path, format!("{context} '{text}': {err}")))
}

fn parse_optional_cost(
    path: &str,
    context: &str,
    value: Option<f64>,
) -> Result<Option<Cost>, ScenarioLoadError> {
    let Some(value) = value else {
        return Ok(None);
    };

    Cost::new(value).map(Some).map_err(|err| {
        ScenarioLoadError::new(path, format!("{context}: cost {value} is invalid ({err})"))
    })
}

/// Applies the fields `dto` sets over `options`, leaving the others as they are. Exposed because a
/// search-trace fixture overrides its scenario's options with the same fields.
///
/// # Errors
///
/// Returns [`ScenarioLoadError`] if a field is out of range.
pub fn apply_options(
    path: &str,
    options: PlannerOptions,
    dto: Option<OptionsDto>,
) -> Result<PlannerOptions, ScenarioLoadError> {
    let Some(dto) = dto else {
        return Ok(options);
    };

    let options = match dto.max_iterations {
        Some(value) => options.with_max_iterations(Some(non_negative_u64(
            path,
            "options.maxIterations",
            value,
        )?)),
        None => options,
    };
    let options = match dto.max_nodes_created {
        Some(value) => options.with_max_nodes_created(Some(non_negative_u64(
            path,
            "options.maxNodesCreated",
            value,
        )?)),
        None => options,
    };
    let options = match dto.timeout_ms {
        Some(value) => options.with_timeout(Some(std::time::Duration::from_millis(
            non_negative_u64(path, "options.timeoutMs", value)?,
        ))),
        None => options,
    };
    let options = match dto.max_plan_length {
        Some(value) => options.with_max_plan_length(Some(non_negative_usize(
            path,
            "options.maxPlanLength",
            value,
        )?)),
        None => options,
    };
    let options = match dto.max_selection_revisits {
        Some(value) => {
            let limit = non_negative_u64(path, "options.maxSelectionRevisits", value)?;
            with_settings(options, |s| s.with_max_selection_revisits(Some(limit)))
        }
        None => options,
    };
    let options = match dto.branch_over_tied_conditions {
        Some(value) => with_settings(options, |s| s.with_branch_over_tied_conditions(value)),
        None => options,
    };

    Ok(options)
}

/// Converts a DTO integer field to `u64`, rejecting negative values loudly rather than clamping
/// them to `0` — a silent clamp would rewrite a malformed scenario's meaning (e.g. a negative
/// `maxIterations` would quietly become "no iterations at all") instead of failing it, violating
/// `corpus/FORMAT.md`'s "malformed files always fail".
fn non_negative_u64(path: &str, field: &str, value: i64) -> Result<u64, ScenarioLoadError> {
    u64::try_from(value)
        .map_err(|_| ScenarioLoadError::new(path, format!("{field}: {value} must be non-negative")))
}

/// As [`non_negative_u64`], but for `usize`-valued fields (`maxPlanLength`, `expect.length`).
fn non_negative_usize(path: &str, field: &str, value: i64) -> Result<usize, ScenarioLoadError> {
    usize::try_from(value)
        .map_err(|_| ScenarioLoadError::new(path, format!("{field}: {value} must be non-negative")))
}

fn build_expectation(path: &str, dto: Option<ExpectDto>) -> Result<Expectation, ScenarioLoadError> {
    let dto = match dto {
        Some(dto)
            if dto
                .kind
                .as_deref()
                .is_some_and(|kind| !kind.trim().is_empty()) =>
        {
            dto
        }
        _ => {
            return Err(ScenarioLoadError::new(
                path,
                "'expect' is required and must declare a 'kind'",
            ));
        }
    };

    match dto.kind.as_deref().unwrap_or_default() {
        "plan" => build_expect_plan(path, dto),
        "alreadySatisfied" => {
            reject_nodes_expanded(path, "alreadySatisfied", dto.nodes_expanded)?;
            Ok(Expectation::AlreadySatisfied)
        }
        "failure" => build_expect_failure(path, &dto),
        "schemaRejection" => {
            reject_nodes_expanded(path, "schemaRejection", dto.nodes_expanded)?;
            build_expect_schema_rejection(path, dto)
        }
        other => Err(ScenarioLoadError::new(
            path,
            format!("unknown expectation kind '{other}'"),
        )),
    }
}

/// `nodesExpanded` is malformed on `alreadySatisfied` (which already asserts zero nodes by
/// definition — the only value the field could legally carry there adds nothing) and on
/// `schemaRejection` (which never calls the planner at all) — `corpus/FORMAT.md`, "Optional
/// node-count pin".
fn reject_nodes_expanded(
    path: &str,
    kind: &str,
    nodes_expanded: Option<i64>,
) -> Result<(), ScenarioLoadError> {
    if nodes_expanded.is_some() {
        return Err(ScenarioLoadError::new(
            path,
            format!("'nodesExpanded' is not meaningful alongside expect.kind '{kind}'"),
        ));
    }
    Ok(())
}

fn build_expect_plan(path: &str, dto: ExpectDto) -> Result<Expectation, ScenarioLoadError> {
    let steps = match dto.steps {
        None => None,
        Some(raw) => Some(
            raw.iter()
                .map(|text| parse_ground_fact_or_throw(path, "expect.steps", text.as_ref()))
                .collect::<Result<Vec<_>, _>>()?,
        ),
    };

    let total_cost = parse_optional_cost(path, "expect.totalCost", dto.total_cost)?;
    let max_total_cost = parse_optional_cost(path, "expect.maxTotalCost", dto.max_total_cost)?;
    let length = dto
        .length
        .map(|value| non_negative_usize(path, "expect.length", value))
        .transpose()?;
    let nodes_expanded = dto
        .nodes_expanded
        .map(|value| non_negative_u64(path, "expect.nodesExpanded", value))
        .transpose()?;

    if steps.is_none() && length.is_none() && total_cost.is_none() && max_total_cost.is_none() {
        return Err(ScenarioLoadError::new(
            path,
            "expect.kind 'plan' requires at least one of 'steps', 'length', 'totalCost', or 'maxTotalCost'",
        ));
    }

    Ok(Expectation::Plan {
        steps,
        length,
        total_cost,
        max_total_cost,
        nodes_expanded,
    })
}

fn build_expect_failure(path: &str, dto: &ExpectDto) -> Result<Expectation, ScenarioLoadError> {
    let failure_kind = match dto.failure_kind.as_deref() {
        Some(kind) if !kind.trim().is_empty() => kind,
        _ => {
            return Err(ScenarioLoadError::new(
                path,
                "expect.kind 'failure' requires 'failureKind'",
            ));
        }
    };

    let failure_kind = match failure_kind {
        "searchExhausted" => PlanningFailureKind::SearchExhausted,
        "iterationLimitReached" => PlanningFailureKind::IterationLimitReached,
        "nodeLimitReached" => PlanningFailureKind::NodeLimitReached,
        "timeoutReached" => PlanningFailureKind::TimeoutReached,
        "ungroundPlanStep" => PlanningFailureKind::UngroundPlanStep,
        other => {
            return Err(ScenarioLoadError::new(
                path,
                format!("unknown failureKind '{other}'"),
            ));
        }
    };

    // `ungroundedSchema`/`ungroundedSymbol` are only meaningful alongside `ungroundPlanStep`
    // (`corpus/FORMAT.md`, "Malformed files always fail") — every other failure kind never
    // populates `UngroundedStep`, so asserting against it would be a scenario authoring mistake,
    // not a real check.
    if failure_kind != PlanningFailureKind::UngroundPlanStep
        && (dto.ungrounded_schema.is_some() || dto.ungrounded_symbol.is_some())
    {
        return Err(ScenarioLoadError::new(
            path,
            "'ungroundedSchema'/'ungroundedSymbol' are only meaningful alongside \
             failureKind 'ungroundPlanStep'",
        ));
    }

    let nodes_expanded = dto
        .nodes_expanded
        .map(|value| non_negative_u64(path, "expect.nodesExpanded", value))
        .transpose()?;

    Ok(Expectation::Failure {
        failure_kind,
        ungrounded_schema: dto.ungrounded_schema.clone(),
        ungrounded_symbol: dto.ungrounded_symbol.clone(),
        nodes_expanded,
    })
}

fn build_expect_schema_rejection(
    path: &str,
    dto: ExpectDto,
) -> Result<Expectation, ScenarioLoadError> {
    let raw_kinds = match dto.error_kinds {
        Some(kinds) if !kinds.is_empty() => kinds,
        _ => {
            return Err(ScenarioLoadError::new(
                path,
                "expect.kind 'schemaRejection' requires a non-empty 'errorKinds'",
            ));
        }
    };

    let error_kinds = raw_kinds
        .iter()
        .map(|raw| parse_error_kind(path, raw.as_ref()))
        .collect::<Result<Vec<_>, _>>()?;

    Ok(Expectation::SchemaRejection { error_kinds })
}

fn parse_error_kind(
    path: &str,
    raw: Option<&String>,
) -> Result<SchemaValidationErrorKind, ScenarioLoadError> {
    match raw.map(String::as_str) {
        Some("unboundEffectVariable") => Ok(SchemaValidationErrorKind::UnboundEffectVariable),
        Some("duplicateSchemaSignature") => Ok(SchemaValidationErrorKind::DuplicateSchemaSignature),
        Some("unusedParameter") => Ok(SchemaValidationErrorKind::UnusedParameter),
        Some("unbindableParameter") => Ok(SchemaValidationErrorKind::UnbindableParameter),
        other => Err(ScenarioLoadError::new(
            path,
            format!("unknown errorKind '{}'", other.unwrap_or("null")),
        )),
    }
}

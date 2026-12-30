//! Scenario validation: turns the raw [`crate::model`] DTOs into a validated
//! [`crate::model::Scenario`], or a [`ScenarioLoadError`] naming the file and the violated rule.
//!
//! Ports `dotnet/tests/Planter.ScenarioTests/ScenarioLoader.cs`: every "malformed files always
//! fail" rule in `corpus/FORMAT.md` is enforced here, and nowhere silently skipped.

use std::fs;
use std::path::Path;

use planter_fact_store::State;
use planter_planner::{
    ActionCost, Comparison, Cost, Goal, Limit, OperatorSchema, PlannerOptions, PlanningFailureKind,
    PlanningStrategy, SchemaValidationErrorKind,
};
use planter_unification::{Fact, GroundFact, Term, Variable};
use serde_json;

use super::backward::with_settings;
use super::costs::build_cost_function;
pub use super::error::ScenarioLoadError;
use super::error::TermParseError;
use super::model::{
    CostDto, ExpectDto, Expectation, LimitDto, OptionsDto, Refusal, Scenario, ScenarioDto,
    SchemaDto,
};
use super::terms::{self, Condition};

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
    let goal = build_goal(path, &dto.goal)?;
    let schemas = build_schemas(path, &dto.schemas)?;
    let limits = dto
        .limits
        .iter()
        .map(|limit| build_limit(path, limit.as_ref()))
        .collect::<Result<Vec<_>, _>>()?;
    let mut raw_options = dto.options;
    let strategy = raw_options
        .as_mut()
        .and_then(|options| options.strategy.take());
    let options = apply_options(path, options_of(path, strategy.as_deref())?, raw_options)?;
    let expectation = build_expectation(path, dto.expect)?;
    if let Expectation::Failure {
        broken_limit: Some(position),
        ..
    } = &expectation
        && *position >= limits.len()
    {
        return Err(ScenarioLoadError::new(
            path,
            format!(
                "expect.brokenLimit: {position} is not the position of a limit; the scenario \
                 states {}",
                limits.len()
            ),
        ));
    }
    if strategy.is_none() && !matches!(expectation, Expectation::SchemaRejection { .. }) {
        return Err(ScenarioLoadError::new(
            path,
            "'options.strategy' is required: 'forward', 'forwardFast' or 'backward'",
        ));
    }

    Ok(Scenario {
        name,
        description: dto.description,
        initial_state: State::from_facts(facts.clone()),
        facts,
        schemas,
        limits,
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
    let (conditions, comparisons) = build_conditions(path, "goal condition", raw)?;
    Goal::with_comparisons(conditions, comparisons)
        .map_err(|err| ScenarioLoadError::new(path, format!("goal: {err}")))
}

/// The terms of `raw`, and its comparisons, each in the order written.
fn build_conditions(
    path: &str,
    context: &str,
    raw: &[Option<String>],
) -> Result<(Vec<Fact>, Vec<Comparison>), ScenarioLoadError> {
    let (mut facts, mut comparisons) = (Vec::new(), Vec::new());
    for text in raw {
        match parse_or_throw(path, context, text.as_ref(), terms::parse_condition)? {
            Condition::Fact(fact) => facts.push(fact),
            Condition::Comparison(comparison) => comparisons.push(comparison),
        }
    }
    Ok((facts, comparisons))
}

fn build_schemas(
    path: &str,
    raw: &[Option<SchemaDto>],
) -> Result<Vec<OperatorSchema>, ScenarioLoadError> {
    raw.iter()
        .map(|dto| build_schema(path, dto.as_ref()))
        .collect()
}

fn build_schema(path: &str, dto: Option<&SchemaDto>) -> Result<OperatorSchema, ScenarioLoadError> {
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
        .map(|token| parse_parameter(path, &format!("schema '{name}'"), token.as_ref()))
        .collect::<Result<_, _>>()?;
    let (preconditions, comparisons) = build_conditions(
        path,
        &format!("schema '{name}' precondition"),
        &dto.preconditions,
    )?;
    let context = format!("schema '{name}' add");
    let add_list = dto
        .add
        .iter()
        .map(|text| parse_or_throw(path, &context, text.as_ref(), terms::parse_effect))
        .collect::<Result<Vec<_>, _>>()?;
    let context = format!("schema '{name}' delete");
    let delete_list = dto
        .delete
        .iter()
        .map(|text| parse_fact_or_throw(path, &context, text.as_ref()))
        .collect::<Result<Vec<_>, _>>()?;
    let cost = parse_schema_cost(path, &name, dto.cost.clone(), &parameters)?;

    let schema = OperatorSchema::new(&name, parameters, preconditions, [], delete_list)
        .map_err(|err| ScenarioLoadError::new(path, format!("schema '{name}': {err}")))?
        .with_comparisons(comparisons)
        .with_add_list(add_list);

    Ok(match cost {
        Some(cost) => schema.with_cost(cost),
        None => schema,
    })
}

/// Builds a limit without judging it: what registration rejects must load as data
/// (`corpus/FORMAT.md`, "Limit shape").
fn build_limit(path: &str, dto: Option<&LimitDto>) -> Result<Limit, ScenarioLoadError> {
    let dto = dto.ok_or_else(|| ScenarioLoadError::new(path, "a limit entry is null"))?;
    let count = dto
        .count
        .ok_or_else(|| ScenarioLoadError::new(path, "a limit is missing its 'count'"))?;
    let count = u32::try_from(count)
        .ok()
        .filter(|count| *count <= Limit::MAX_COUNT)
        .ok_or_else(|| {
            ScenarioLoadError::new(
                path,
                format!(
                    "a limit's count must be 0 to {}, not {count}",
                    Limit::MAX_COUNT
                ),
            )
        })?;
    let key = dto
        .key
        .iter()
        .map(|token| parse_parameter(path, "a limit", token.as_ref()))
        .collect::<Result<Vec<_>, _>>()?;
    let patterns = dto
        .patterns
        .iter()
        .map(|text| parse_fact_or_throw(path, "limit pattern", text.as_ref()))
        .collect::<Result<Vec<_>, _>>()?;
    Ok(Limit::new(count, key, patterns))
}

/// `owner` names what the token belongs to in an error, such as `schema 'Move'`.
fn parse_parameter(
    path: &str,
    owner: &str,
    token: Option<&String>,
) -> Result<Variable, ScenarioLoadError> {
    let token = token.ok_or_else(|| {
        ScenarioLoadError::new(
            path,
            format!("{owner}: a parameter entry is null; expected a '?variable'"),
        )
    })?;

    // Parameters are bare "?name" tokens, not full term strings; wrapping in a synthetic
    // one-argument fact reuses the term parser's grammar (and its positioned errors) instead of
    // re-implementing variable lexing here. "p" (not "_") because a functor must start with a
    // letter — mirrors the C# loader's approach exactly.
    let wrapped = terms::parse_fact(&format!("p({token})")).map_err(|err| {
        ScenarioLoadError::new(
            path,
            format!("{owner}: parameter '{token}' is not a valid variable ({err})"),
        )
    })?;

    match wrapped.args() {
        [Term::Variable(variable)] => Ok(variable.clone()),
        _ => Err(ScenarioLoadError::new(
            path,
            format!("{owner}: parameter '{token}' must be a '?variable', not a constant"),
        )),
    }
}

/// Parses a schema's `cost` field (`corpus/FORMAT.md`, "Schema shape"): a plain number becomes
/// [`ActionCost::Static`]; a `{ "fn": ... }` object is resolved against the fixed registry into
/// [`ActionCost::Computed`].
fn parse_schema_cost(
    path: &str,
    schema_name: &str,
    value: Option<CostDto>,
    parameters: &[Variable],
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
            build_cost_function(path, schema_name, &function, parameters).map(Some)
        }
    }
}

fn parse_ground_fact_or_throw(
    path: &str,
    context: &str,
    text: Option<&String>,
) -> Result<GroundFact, ScenarioLoadError> {
    parse_or_throw(path, context, text, terms::parse_ground_fact)
}

fn parse_fact_or_throw(
    path: &str,
    context: &str,
    text: Option<&String>,
) -> Result<Fact, ScenarioLoadError> {
    parse_or_throw(path, context, text, terms::parse_fact)
}

fn parse_or_throw<T>(
    path: &str,
    context: &str,
    text: Option<&String>,
    parse: impl Fn(&str) -> Result<T, TermParseError>,
) -> Result<T, ScenarioLoadError> {
    let text = text.ok_or_else(|| {
        ScenarioLoadError::new(
            path,
            format!("a {context} entry is null; expected a term string"),
        )
    })?;

    parse(text).map_err(|err| ScenarioLoadError::new(path, format!("{context} '{text}': {err}")))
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

/// Default options that name `strategy`. A scenario that names none calls no planner, or fails to
/// load once its expectation has been read, so what stands in for it is never planned with.
fn options_of(path: &str, strategy: Option<&str>) -> Result<PlannerOptions, ScenarioLoadError> {
    let strategy = match strategy {
        Some("forward") => PlanningStrategy::Forward,
        Some("forwardFast") => PlanningStrategy::ForwardFast,
        Some("backward") | None => PlanningStrategy::backward(),
        Some(other) => {
            return Err(ScenarioLoadError::new(
                path,
                format!(
                    "options.strategy: unknown strategy '{other}'; expected 'forward', \
                     'forwardFast' or 'backward'"
                ),
            ));
        }
    };
    Ok(PlannerOptions::default().with_strategy(strategy))
}

/// Fails when `dto` sets an option that the strategy of `options` does not read.
fn reject_unread_options(
    path: &str,
    options: &PlannerOptions,
    dto: &OptionsDto,
) -> Result<(), ScenarioLoadError> {
    let backward = matches!(options.strategy(), PlanningStrategy::Backward(_));
    let unread = [
        ("maxGroundSteps", dto.max_ground_steps.is_some() && backward),
        (
            "maxSelectionRevisits",
            dto.max_selection_revisits.is_some() && !backward,
        ),
        (
            "branchOverTiedConditions",
            dto.branch_over_tied_conditions.is_some() && !backward,
        ),
    ];
    match unread.iter().find(|(_, set)| *set) {
        Some((option, _)) => Err(ScenarioLoadError::new(
            path,
            format!(
                "options.{option}: the strategy '{}' does not read this option",
                options.strategy().name()
            ),
        )),
        None => Ok(()),
    }
}

/// Applies the fields `dto` sets over `options`, leaving the others as they are. Exposed because a
/// search-trace fixture overrides its scenario's options with the same fields, except `strategy`.
///
/// # Errors
///
/// Returns [`ScenarioLoadError`] if a field is out of range, if the strategy of `options` does not
/// read it, or if it names another strategy.
pub fn apply_options(
    path: &str,
    options: PlannerOptions,
    dto: Option<OptionsDto>,
) -> Result<PlannerOptions, ScenarioLoadError> {
    let Some(dto) = dto else {
        return Ok(options);
    };
    if dto.strategy.is_some() {
        return Err(ScenarioLoadError::new(
            path,
            "options.strategy: only a scenario names its strategy",
        ));
    }
    reject_unread_options(path, &options, &dto)?;

    let options = match dto.max_ground_steps {
        Some(value) => options.with_max_ground_steps(Some(non_negative_u64(
            path,
            "options.maxGroundSteps",
            value,
        )?)),
        None => options,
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

fn build_refusal(path: &str, dto: &ExpectDto) -> Result<Option<Refusal>, ScenarioLoadError> {
    let operator = dto.refused_operator.clone();
    match (operator, &dto.refused_parameter, dto.refused_goal) {
        (Some(operator), Some(parameter), None) => Ok(Some(Refusal::Parameter {
            operator,
            parameter: parameter.clone(),
        })),
        (Some(operator), None, None) => Ok(Some(Refusal::Numbers {
            operator: Some(operator),
        })),
        (None, None, Some(true)) => Ok(Some(Refusal::Numbers { operator: None })),
        (None, None, None) => Ok(None),
        _ => Err(ScenarioLoadError::new(
            path,
            "a refusal is 'refusedOperator', alone or with 'refusedParameter', or \
             'refusedGoal': true",
        )),
    }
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
        "strategyCannotHandleModel" => PlanningFailureKind::StrategyCannotHandleModel,
        "groundStepLimitReached" => PlanningFailureKind::GroundStepLimitReached,
        "limitBroken" => PlanningFailureKind::LimitBroken,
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

    let refusal = build_refusal(path, dto)?;
    if refusal.is_some() != (failure_kind == PlanningFailureKind::StrategyCannotHandleModel) {
        return Err(ScenarioLoadError::new(
            path,
            "'refusedOperator' or 'refusedGoal' is required alongside failureKind \
             'strategyCannotHandleModel', and meaningful only there",
        ));
    }

    let position = |field, value: Option<i64>| {
        value
            .map(|value| non_negative_usize(path, field, value))
            .transpose()
    };
    let broken_limit = position("expect.brokenLimit", dto.broken_limit)?;
    let broken_at_step = position("expect.brokenAtStep", dto.broken_at_step)?;
    let limit_broken = failure_kind == PlanningFailureKind::LimitBroken;
    if limit_broken && broken_limit.is_none() {
        return Err(ScenarioLoadError::new(
            path,
            "'brokenLimit' is required alongside failureKind 'limitBroken'",
        ));
    }
    if broken_limit.is_some()
        && !limit_broken
        && failure_kind != PlanningFailureKind::SearchExhausted
    {
        return Err(ScenarioLoadError::new(
            path,
            "'brokenLimit' is only meaningful alongside failureKind 'limitBroken' or \
             'searchExhausted'",
        ));
    }
    if broken_at_step.is_some() && !limit_broken {
        return Err(ScenarioLoadError::new(
            path,
            "'brokenAtStep' is only meaningful alongside failureKind 'limitBroken'",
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
        refusal,
        broken_limit,
        broken_at_step,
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
        Some("unboundNumericVariable") => Ok(SchemaValidationErrorKind::UnboundNumericVariable),
        Some("limitCountOutOfRange") => Ok(SchemaValidationErrorKind::LimitCountOutOfRange),
        Some("limitWithoutPattern") => Ok(SchemaValidationErrorKind::LimitWithoutPattern),
        Some("limitKeyNotInPattern") => Ok(SchemaValidationErrorKind::LimitKeyNotInPattern),
        Some("limitVariableShared") => Ok(SchemaValidationErrorKind::LimitVariableShared),
        other => Err(ScenarioLoadError::new(
            path,
            format!("unknown errorKind '{}'", other.unwrap_or("null")),
        )),
    }
}

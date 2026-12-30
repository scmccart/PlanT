//! The load entry point and the semantic phase.

use std::collections::HashSet;

use planter_fact_store::State;
use planter_planner::{SchemaSet, SchemaValidationErrorKind};

use crate::document::{Document, DocumentError, NamedGoal, goal_naming_violations};
use crate::error::{LoadError, LoadErrorKind, LoadErrors};
use crate::syntax::lower::{LoweredGoal, LoweredLimit, LoweredOperator, ParsedText, lower};
use crate::syntax::parse;

/// Loads `text` into a [`Document`]: a pure computation with no IO that never panics.
///
/// Loading runs in two phases (`docs/designs/language.md`, "Loading"). The syntax phase parses the
/// whole text into a [`SyntaxTree`](crate::syntax::SyntaxTree) and, if any clause records an
/// error, reports only the first one. Only if there is none does the semantic
/// phase run: it checks the goal-naming rule and that each goal gives its comparisons their
/// variables, and registers each operator schema and each limit, collecting every error. If neither phase finds an error, the facts become the document's initial
/// state, the schemas and limits are registered together into its schema set, and the goals keep
/// their written order.
///
/// # Errors
///
/// Returns [`LoadErrors`] holding the single first syntax error, or every semantic error sorted
/// by line, column, and kind name with exact duplicates removed.
///
/// # Examples
///
/// ```
/// let document = planter_language::load(
///     "axeAvailable.\n\noperator GetAxe\n    needs axeAvailable\n    adds hasAxe.\n\n?- hasAxe.\n",
/// )
/// .unwrap();
/// assert_eq!(document.state().len(), 1);
/// assert_eq!(document.schemas().schemas()[0].name(), "GetAxe");
///
/// let errors = planter_language::load("mature(?tree).").unwrap_err();
/// assert_eq!(errors.errors()[0].kind().name(), "nonGroundFact");
/// assert_eq!((errors.errors()[0].line(), errors.errors()[0].column()), (1, 8));
/// ```
pub fn load(text: &str) -> Result<Document, LoadErrors> {
    let parsed = lower(parse(text)).map_err(LoadErrors::syntax)?;
    semantic_phase(parsed)
}

fn semantic_phase(parsed: ParsedText) -> Result<Document, LoadErrors> {
    let ParsedText {
        facts,
        limits,
        operators,
        goals,
    } = parsed;

    let mut errors = goal_naming_errors(&goals);
    for limit in &limits {
        limit_errors(limit, &mut errors);
    }
    for operator in &operators {
        registration_errors(operator, &mut errors);
    }
    duplicate_signature_errors(&operators, &mut errors);

    let positions: Vec<_> = goals.iter().map(|goal| goal.position).collect();
    let mut named_goals = Vec::with_capacity(goals.len());
    for clause in goals {
        match (clause.goal, clause.name) {
            (Ok(goal), Some(name)) => named_goals.push(NamedGoal::named(name, goal)),
            (Ok(goal), None) => named_goals.push(NamedGoal::anonymous(goal)),
            (Err(unbound), _) => errors.push(LoadError::new(
                LoadErrorKind::UnboundNumericVariable,
                clause.position,
                unbound.to_string(),
            )),
        }
    }

    if !errors.is_empty() {
        errors.sort_by(|a, b| {
            a.position()
                .cmp(&b.position())
                .then_with(|| a.kind().name().cmp(b.kind().name()))
        });
        errors.dedup_by(|a, b| a.kind() == b.kind() && a.position() == b.position());
        return Err(LoadErrors::semantic(errors));
    }

    // Each schema and limit registered alone and no signature repeated, so registering them
    // together succeeds; its errors are still mapped rather than unwrapped, so loading cannot panic.
    let schemas = SchemaSet::create_with_limits(
        operators.iter().map(|operator| operator.schema.clone()),
        limits.iter().map(|limit| limit.limit.clone()),
    )
    .map_err(|failures| {
        LoadErrors::semantic(
            failures
                .iter()
                .map(|failure| {
                    let position = operators
                        .iter()
                        .find(|operator| operator.schema.name() == failure.schema_name())
                        .map_or(crate::Position::START, |operator| operator.name_position);
                    LoadError::new(
                        registration_kind(failure.kind()),
                        position,
                        failure.message(),
                    )
                })
                .collect(),
        )
    })?;

    Document::new(State::from_facts(facts), schemas, named_goals).map_err(|violation| {
        let error = goal_naming_error(&violation, &positions);
        LoadErrors::semantic(vec![error])
    })
}

/// `unnamedGoal` at each anonymous goal's `?-` and `duplicateGoalName` at each repeated name,
/// when the text has two or more goals.
fn goal_naming_errors(goals: &[LoweredGoal]) -> Vec<LoadError> {
    let positions: Vec<_> = goals.iter().map(|goal| goal.position).collect();
    goal_naming_violations(goals.iter().map(|goal| goal.name.as_deref()))
        .iter()
        .map(|violation| goal_naming_error(violation, &positions))
        .collect()
}

fn goal_naming_error(violation: &DocumentError, positions: &[crate::Position]) -> LoadError {
    let (kind, index, message) = match violation {
        DocumentError::UnnamedGoal { index } => (
            LoadErrorKind::UnnamedGoal,
            *index,
            "a text with two or more goals must name every goal".to_string(),
        ),
        DocumentError::DuplicateGoalName { index, name } => (
            LoadErrorKind::DuplicateGoalName,
            *index,
            format!("the goal name '{name}' is already used by an earlier goal"),
        ),
    };
    let position = positions
        .get(index)
        .copied()
        .unwrap_or(crate::Position::START);
    LoadError::new(kind, position, message)
}

/// Registers `operator`'s schema **alone**, so each per-schema error it reports belongs to this
/// clause unambiguously, and positions every error at the clause's name.
fn registration_errors(operator: &LoweredOperator, errors: &mut Vec<LoadError>) {
    if let Err(failures) = SchemaSet::create([operator.schema.clone()]) {
        errors.extend(failures.iter().map(|failure| {
            LoadError::new(
                registration_kind(failure.kind()),
                operator.name_position,
                failure.message(),
            )
        }));
    }
}

/// Registers `limit` alone, for the same reason, and positions every error at the word `limit`.
fn limit_errors(limit: &LoweredLimit, errors: &mut Vec<LoadError>) {
    if let Err(failures) = SchemaSet::create_with_limits([], [limit.limit.clone()]) {
        errors.extend(failures.iter().map(|failure| {
            LoadError::new(
                registration_kind(failure.kind()),
                limit.position,
                failure.message(),
            )
        }));
    }
}

/// One `duplicateSchemaSignature` at the name of each operator clause after the first with the
/// same name and parameter count. Computed here, not by registration, so each error has one
/// clause to point at.
fn duplicate_signature_errors(operators: &[LoweredOperator], errors: &mut Vec<LoadError>) {
    let mut seen = HashSet::new();
    for operator in operators {
        let name = operator.schema.name();
        let arity = operator.schema.parameters().len();
        if !seen.insert((name, arity)) {
            errors.push(LoadError::new(
                LoadErrorKind::DuplicateSchemaSignature,
                operator.name_position,
                format!(
                    "an earlier operator already has the name '{name}' and {arity} parameter{}",
                    if arity == 1 { "" } else { "s" }
                ),
            ));
        }
    }
}

fn registration_kind(kind: SchemaValidationErrorKind) -> LoadErrorKind {
    match kind {
        SchemaValidationErrorKind::UnboundEffectVariable => LoadErrorKind::UnboundEffectVariable,
        SchemaValidationErrorKind::DuplicateSchemaSignature => {
            LoadErrorKind::DuplicateSchemaSignature
        }
        SchemaValidationErrorKind::UnusedParameter => LoadErrorKind::UnusedParameter,
        SchemaValidationErrorKind::UnbindableParameter => LoadErrorKind::UnbindableParameter,
        SchemaValidationErrorKind::UnboundNumericVariable => LoadErrorKind::UnboundNumericVariable,
        SchemaValidationErrorKind::LimitKeyNotInPattern => LoadErrorKind::LimitKeyNotInPattern,
        SchemaValidationErrorKind::LimitVariableShared => LoadErrorKind::LimitVariableShared,
        // The syntax phase lets neither through. They are still mapped, so loading cannot panic.
        SchemaValidationErrorKind::LimitCountOutOfRange
        | SchemaValidationErrorKind::LimitWithoutPattern => LoadErrorKind::InvalidLimit,
    }
}

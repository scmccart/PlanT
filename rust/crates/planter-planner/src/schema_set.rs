//! Schema registration: cross-schema validation and the proof-carrying [`SchemaSet`].

use std::collections::HashMap;
use std::collections::HashSet;
use std::fmt;

use planter_unification::{Fact, Term, Variable};

use crate::limit::Limit;
use crate::numbers::{Comparison, Effect};
use crate::schema::OperatorSchema;

/// The registration-time semantic rules [`SchemaSet::create`] checks across a whole collection of
/// schemas — cross-schema invariants no single [`OperatorSchema`] can enforce on itself.
///
/// Exhaustive by design: this is a closed, ADR-governed contract (see `docs/adr/0004` and
/// `docs/adr/0005`), and the corpus matches kinds by name. Adding a new violation kind is a
/// design change, not an incremental extension.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum SchemaValidationErrorKind {
    /// A variable in the add list or delete list appears in no parameter and no precondition.
    UnboundEffectVariable,
    /// Two schemas share both name and arity (parameter count).
    DuplicateSchemaSignature,
    /// A declared parameter appears in no precondition and no effect.
    UnusedParameter,
    /// A declared parameter appears in no precondition and no add-list fact, so regression can
    /// never bind it a value.
    UnbindableParameter,
    /// A variable of a comparison or a sum appears in no precondition, so it has no value to work
    /// with. Being a parameter is not enough.
    UnboundNumericVariable,
    /// A limit's count is not from 1 to [`Limit::MAX_COUNT`].
    LimitCountOutOfRange,
    /// A limit has no pattern, so it speaks of no fact.
    LimitWithoutPattern,
    /// A key variable is missing from one of a limit's patterns, so the facts of that pattern have
    /// no key.
    LimitKeyNotInPattern,
    /// A variable outside a limit's key is in two of its patterns. The limit counts all values of
    /// it together, which is seldom what its author meant.
    LimitVariableShared,
}

/// One registration-time finding from [`SchemaSet::create`]: the offending schema, which rule it
/// broke, the offending symbol (a variable's or a signature's display form), and a human-readable
/// message that always ends with a concrete suggested fix.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SchemaValidationError {
    schema_name: String,
    kind: SchemaValidationErrorKind,
    offending_symbol: String,
    message: String,
}

impl SchemaValidationError {
    fn new(
        schema_name: impl Into<String>,
        kind: SchemaValidationErrorKind,
        offending_symbol: impl Into<String>,
        message: String,
    ) -> Self {
        Self {
            schema_name: schema_name.into(),
            kind,
            offending_symbol: offending_symbol.into(),
            message,
        }
    }

    /// The name of the schema that broke the rule, or the display form of the limit that did.
    #[must_use]
    pub fn schema_name(&self) -> &str {
        &self.schema_name
    }

    /// Which rule was broken.
    #[must_use]
    pub fn kind(&self) -> SchemaValidationErrorKind {
        self.kind
    }

    /// The offending variable's or signature's display form. For a limit's count it is the count,
    /// and for a limit without a pattern the limit.
    #[must_use]
    pub fn offending_symbol(&self) -> &str {
        &self.offending_symbol
    }

    /// A human-readable message that always ends with a concrete suggested fix.
    #[must_use]
    pub fn message(&self) -> &str {
        &self.message
    }
}

impl fmt::Display for SchemaValidationError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{}", self.message)
    }
}

impl std::error::Error for SchemaValidationError {}

/// Every [`SchemaValidationError`] produced by one [`SchemaSet::create`] call — the failure side
/// of that method's `Result`. Always non-empty: a call that finds no violations returns a
/// successful [`SchemaSet`] instead of this type.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SchemaValidationErrors(Vec<SchemaValidationError>);

impl SchemaValidationErrors {
    /// Wraps `errors` as the non-empty failure side of [`SchemaSet::create`].
    ///
    /// # Panics
    ///
    /// Panics if `errors` is empty — an internal invariant only [`SchemaSet::create`] can
    /// violate, never caller-constructible input.
    pub(crate) fn new(errors: Vec<SchemaValidationError>) -> Self {
        assert!(
            !errors.is_empty(),
            "SchemaValidationErrors must not be constructed empty"
        );
        Self(errors)
    }
}

impl fmt::Display for SchemaValidationErrors {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        let joined = self
            .0
            .iter()
            .map(SchemaValidationError::to_string)
            .collect::<Vec<_>>()
            .join("; ");
        write!(f, "{joined}")
    }
}

impl std::error::Error for SchemaValidationErrors {}

impl std::ops::Deref for SchemaValidationErrors {
    type Target = [SchemaValidationError];

    fn deref(&self) -> &[SchemaValidationError] {
        &self.0
    }
}

impl IntoIterator for SchemaValidationErrors {
    type Item = SchemaValidationError;
    type IntoIter = std::vec::IntoIter<SchemaValidationError>;

    fn into_iter(self) -> Self::IntoIter {
        self.0.into_iter()
    }
}

impl<'a> IntoIterator for &'a SchemaValidationErrors {
    type Item = &'a SchemaValidationError;
    type IntoIter = std::slice::Iter<'a, SchemaValidationError>;

    fn into_iter(self) -> Self::IntoIter {
        self.0.iter()
    }
}

/// A validated, immutable collection of [`OperatorSchema`]s and the [`Limit`]s of their world — the
/// proof-carrying-wrapper rung of
/// `docs/reference/make-illegal-states-unrepresentable.md`. [`SchemaSet::create`] is the only way
/// to obtain one, so possessing a `SchemaSet` certifies every schema in it satisfies the
/// cross-schema invariants (bindable effect variables, unique name/arity signatures, no unused
/// parameters) with no further definition checks needed at plan time. A bare [`OperatorSchema`] is
/// unvalidated authoring data; consumers that need the invariants (the planner) accept only a
/// `SchemaSet`.
///
/// Two sets are equal when their schemas and their limits are pairwise equal, in order. As for a
/// single [`OperatorSchema`], a difference in cost alone does not count.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SchemaSet {
    schemas: Vec<OperatorSchema>,
    limits: Vec<Limit>,
    // Two-level index instead of a `HashMap<(String, usize), usize>`: the outer map is keyed by
    // name alone, so `get` can query it with a borrowed `&str` (`String: Borrow<str>` is already
    // in `std`) instead of allocating an owned `(String, usize)` tuple key on every lookup. The
    // inner map's `usize` arity key is `Copy`, so the whole path from `get`'s parameters to both
    // lookups is allocation-free.
    by_name_and_arity: HashMap<String, HashMap<usize, usize>>,
}

impl SchemaSet {
    /// Walks every schema in `schemas`, collecting **every** violation of
    /// [`SchemaValidationErrorKind::UnboundEffectVariable`],
    /// [`SchemaValidationErrorKind::UnusedParameter`],
    /// [`SchemaValidationErrorKind::UnbindableParameter`],
    /// [`SchemaValidationErrorKind::UnboundNumericVariable`], and
    /// [`SchemaValidationErrorKind::DuplicateSchemaSignature`] before returning — never failing
    /// fast — so the host can report every modeling mistake from one call. An empty `schemas` is
    /// valid and produces an empty `SchemaSet`.
    ///
    /// # Errors
    ///
    /// Returns every collected [`SchemaValidationError`] as [`SchemaValidationErrors`] if any
    /// schema violates a cross-schema invariant.
    pub fn create(
        schemas: impl IntoIterator<Item = OperatorSchema>,
    ) -> Result<Self, SchemaValidationErrors> {
        Self::create_with_limits(schemas, [])
    }

    /// [`Self::create`] for a model that also states `limits`. Every planning call with the set
    /// uses them, and none checks them against the schemas (see [`Limit`]).
    ///
    /// Each limit is checked by itself, and its findings follow those of the schemas:
    /// [`SchemaValidationErrorKind::LimitCountOutOfRange`],
    /// [`SchemaValidationErrorKind::LimitWithoutPattern`],
    /// [`SchemaValidationErrorKind::LimitKeyNotInPattern`], and
    /// [`SchemaValidationErrorKind::LimitVariableShared`].
    ///
    /// # Errors
    ///
    /// Returns every collected [`SchemaValidationError`] as [`SchemaValidationErrors`] if any
    /// schema or limit breaks a rule.
    pub fn create_with_limits(
        schemas: impl IntoIterator<Item = OperatorSchema>,
        limits: impl IntoIterator<Item = Limit>,
    ) -> Result<Self, SchemaValidationErrors> {
        let schemas: Vec<OperatorSchema> = schemas.into_iter().collect();
        let limits: Vec<Limit> = limits.into_iter().collect();
        let mut errors = Vec::new();

        for schema in &schemas {
            // One mistake, one finding: the other rules on variables pass these over.
            let numeric = validate_numeric_variables(schema, &mut errors);
            validate_unbound_effect_variables(schema, &numeric, &mut errors);
            validate_unused_parameters(schema, &numeric, &mut errors);
            validate_unbindable_parameters(schema, &numeric, &mut errors);
        }

        validate_duplicate_signatures(&schemas, &mut errors);
        for limit in &limits {
            validate_limit(limit, &mut errors);
        }

        if !errors.is_empty() {
            return Err(SchemaValidationErrors::new(errors));
        }

        let mut by_name_and_arity: HashMap<String, HashMap<usize, usize>> =
            HashMap::with_capacity(schemas.len());
        for (index, schema) in schemas.iter().enumerate() {
            by_name_and_arity
                .entry(schema.name().to_string())
                .or_default()
                .insert(schema.parameters().len(), index);
        }

        Ok(Self {
            schemas,
            limits,
            by_name_and_arity,
        })
    }

    /// The limits the model states, in registration order.
    #[must_use]
    pub fn limits(&self) -> &[Limit] {
        &self.limits
    }

    /// Every registered schema, in registration order.
    #[must_use]
    pub fn schemas(&self) -> &[OperatorSchema] {
        &self.schemas
    }

    /// Looks up a schema by its registration signature. Same-name schemas with different arities
    /// are legal, Prolog-style, so both `name` and `arity` (parameter count) are required to
    /// identify one. Returns `None` when no schema was registered under that signature.
    #[must_use]
    pub fn get(&self, name: &str, arity: usize) -> Option<&OperatorSchema> {
        self.by_name_and_arity
            .get(name)?
            .get(&arity)
            .map(|&index| &self.schemas[index])
    }
}

// Finds each variable of a comparison or a sum that no precondition binds, and returns them.
fn validate_numeric_variables(
    schema: &OperatorSchema,
    errors: &mut Vec<SchemaValidationError>,
) -> HashSet<Variable> {
    let bound: HashSet<&Variable> = schema
        .preconditions()
        .iter()
        .flat_map(planter_unification::Fact::args)
        .filter_map(|term| match term {
            Term::Variable(v) => Some(v),
            Term::Constant(_) => None,
        })
        .collect();
    let mut unbound = HashSet::new();
    let numeric = schema
        .comparisons()
        .iter()
        .flat_map(Comparison::variables)
        .chain(schema.add_list().iter().flat_map(Effect::sum_variables));
    for variable in numeric {
        if !bound.contains(variable) && unbound.insert(variable.clone()) {
            errors.push(SchemaValidationError::new(
                schema.name(),
                SchemaValidationErrorKind::UnboundNumericVariable,
                variable.to_string(),
                format!(
                    "Schema '{}': '{variable}' is compared or computed with, and appears in no \
                     precondition that is a fact; add one that holds it, or correct the name.",
                    schema.name()
                ),
            ));
        }
    }
    unbound
}

// Bound-set = parameters ∪ variables appearing in preconditions. Any variable in the add list or
// delete list outside that set can never be given a value before the effect fires. Each unbound
// variable is reported once per schema even if it recurs across both effect lists.
fn validate_unbound_effect_variables(
    schema: &OperatorSchema,
    numeric: &HashSet<Variable>,
    errors: &mut Vec<SchemaValidationError>,
) {
    let mut bound: HashSet<Variable> = schema.parameters().iter().cloned().collect();
    for variable in schema
        .preconditions()
        .iter()
        .flat_map(planter_unification::Fact::args)
    {
        if let Term::Variable(v) = variable {
            bound.insert(v.clone());
        }
    }

    let mut reported: HashSet<Variable> = HashSet::new();
    let deleted = schema
        .delete_list()
        .iter()
        .flat_map(planter_unification::Fact::args)
        .filter_map(|term| match term {
            Term::Variable(v) => Some(v),
            Term::Constant(_) => None,
        });
    let effect_variables = schema
        .add_list()
        .iter()
        .flat_map(Effect::plain_variables)
        .chain(deleted);

    for variable in effect_variables {
        let known = bound.contains(variable) || numeric.contains(variable);
        if !known && reported.insert(variable.clone()) {
            errors.push(SchemaValidationError::new(
                schema.name(),
                SchemaValidationErrorKind::UnboundEffectVariable,
                variable.to_string(),
                format!(
                    "Schema '{}': effect variable '{variable}' appears in no parameter or precondition; \
                     add it to the parameters or constrain it in a precondition.",
                    schema.name()
                ),
            ));
        }
    }
}

fn added_variables(schema: &OperatorSchema) -> impl Iterator<Item = Variable> {
    schema
        .add_list()
        .iter()
        .flat_map(Effect::plain_variables)
        .cloned()
}

// A parameter that never appears in a precondition or either effect list can only ever reach a
// plan step unbound — it contributes nothing and is very likely a modeling mistake.
fn validate_unused_parameters(
    schema: &OperatorSchema,
    numeric: &HashSet<Variable>,
    errors: &mut Vec<SchemaValidationError>,
) {
    let used: HashSet<Variable> = schema
        .preconditions()
        .iter()
        .chain(schema.delete_list().iter())
        .flat_map(planter_unification::Fact::args)
        .filter_map(|term| match term {
            Term::Variable(v) => Some(v.clone()),
            Term::Constant(_) => None,
        })
        .chain(added_variables(schema))
        .collect();

    for parameter in schema.parameters() {
        if !used.contains(parameter) && !numeric.contains(parameter) {
            errors.push(SchemaValidationError::new(
                schema.name(),
                SchemaValidationErrorKind::UnusedParameter,
                parameter.to_string(),
                format!(
                    "Schema '{}': parameter '{parameter}' appears in no precondition or effect; \
                     remove the parameter or use it — it can only ever reach a plan step unbound.",
                    schema.name()
                ),
            ));
        }
    }
}

// Bindable set = variables appearing in any precondition ∪ variables appearing in any add-list
// fact. Regression binds a parameter in exactly two ways: unifying a precondition against the
// initial state, or unifying an add-list fact against an open goal condition — so a parameter
// reachable by neither can never be given a value. Delete-list variables are deliberately
// excluded: the delete list is consulted only by the clobber check, which unifies delete effects
// against protected conditions solely to *reject* a candidate move — a successful unification
// there kills the branch and commits no bindings, so it cannot bind a parameter either.
fn validate_unbindable_parameters(
    schema: &OperatorSchema,
    numeric: &HashSet<Variable>,
    errors: &mut Vec<SchemaValidationError>,
) {
    let bindable: HashSet<Variable> = schema
        .preconditions()
        .iter()
        .flat_map(planter_unification::Fact::args)
        .filter_map(|term| match term {
            Term::Variable(v) => Some(v.clone()),
            Term::Constant(_) => None,
        })
        .chain(added_variables(schema))
        .collect();

    for parameter in schema.parameters() {
        if !bindable.contains(parameter) && !numeric.contains(parameter) {
            errors.push(SchemaValidationError::new(
                schema.name(),
                SchemaValidationErrorKind::UnbindableParameter,
                parameter.to_string(),
                format!(
                    "Schema '{}': parameter '{parameter}' appears in no precondition and no add \
                     effect; nothing can bind it — add it to a precondition, move it into an add \
                     effect, or drop the parameter.",
                    schema.name()
                ),
            ));
        }
    }
}

// Uniqueness key is (name, arity): same-name schemas at different arities are legal overloads,
// Prolog-style. One error is reported per schema beyond the first seen at a given signature, so a
// pair sharing a signature yields exactly one finding.
fn validate_duplicate_signatures(
    schemas: &[OperatorSchema],
    errors: &mut Vec<SchemaValidationError>,
) {
    let mut seen: HashSet<(String, usize)> = HashSet::new();

    for schema in schemas {
        let signature = (schema.name().to_string(), schema.parameters().len());

        if !seen.insert(signature.clone()) {
            let (name, arity) = signature;
            errors.push(SchemaValidationError::new(
                schema.name(),
                SchemaValidationErrorKind::DuplicateSchemaSignature,
                format!("{name}/{arity}"),
                format!(
                    "Schema '{name}': signature '{name}/{arity}' is already registered by another \
                     schema; plan steps are identified by name/arity, so rename one or change its \
                     parameters."
                ),
            ));
        }
    }
}

fn uses(pattern: &Fact, variable: &Variable) -> bool {
    pattern
        .args()
        .iter()
        .any(|term| matches!(term, Term::Variable(v) if v == variable))
}

// A limit's findings: its count, its patterns, then each key variable and each other variable once,
// in the order the limit gives them.
fn validate_limit(limit: &Limit, errors: &mut Vec<SchemaValidationError>) {
    let mut report = |kind, symbol: String, problem: String| {
        let message = format!("Limit '{limit}': {problem}");
        errors.push(SchemaValidationError::new(
            limit.to_string(),
            kind,
            symbol,
            message,
        ));
    };

    if !(1..=Limit::MAX_COUNT).contains(&limit.count()) {
        report(
            SchemaValidationErrorKind::LimitCountOutOfRange,
            limit.count().to_string(),
            format!(
                "a limit allows from 1 to {} facts; give a count in that range.",
                Limit::MAX_COUNT
            ),
        );
    }
    if limit.patterns().is_empty() {
        report(
            SchemaValidationErrorKind::LimitWithoutPattern,
            limit.to_string(),
            "it has no pattern, so it counts no fact; add the facts it speaks of.".to_string(),
        );
        return;
    }

    for variable in limit.key() {
        if let Some(pattern) = limit.patterns().iter().find(|p| !uses(p, variable)) {
            report(
                SchemaValidationErrorKind::LimitKeyNotInPattern,
                variable.to_string(),
                format!(
                    "key variable '{variable}' is not in pattern '{pattern}', so that pattern's \
                     facts have no key; add it to the pattern or take it out of the key."
                ),
            );
        }
    }

    let mut seen: HashSet<&Variable> = limit.key().iter().collect();
    for term in limit.patterns().iter().flat_map(Fact::args) {
        let Term::Variable(variable) = term else {
            continue;
        };
        if !seen.insert(variable) {
            continue;
        }
        let users = limit.patterns().iter().filter(|p| uses(p, variable));
        if users.count() > 1 {
            report(
                SchemaValidationErrorKind::LimitVariableShared,
                variable.to_string(),
                format!(
                    "variable '{variable}' is in two patterns but not in the key, so all its \
                     values count together; write 'per {variable}' to count each value apart, or \
                     use two names."
                ),
            );
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    // --- limits ---

    fn limit(
        count: u32,
        key: &[&str],
        patterns: impl IntoIterator<Item = planter_unification::Fact>,
    ) -> Limit {
        Limit::new(count, key.iter().copied().map(var), patterns)
    }

    fn limit_findings(limit: Limit) -> Vec<(SchemaValidationErrorKind, String)> {
        SchemaSet::create_with_limits([], [limit])
            .unwrap_err()
            .iter()
            .map(|error| (error.kind(), error.offending_symbol().to_string()))
            .collect()
    }

    #[test]
    fn limits_are_read_back_in_order() {
        let first = limit(1, &[], [fact("at", [var("place")])]);
        let second = limit(2, &[], [fact("holding", [var("item")])]);
        let set =
            SchemaSet::create_with_limits([chop_log("ChopLog")], [second.clone(), first.clone()])
                .unwrap();
        assert_eq!(set.limits(), [second, first]);
        assert_eq!(SchemaSet::create([]).unwrap().limits(), []);
    }

    #[test]
    fn sets_that_differ_in_a_limit_only_are_not_equal() {
        let place = limit(1, &[], [fact("at", [var("place")])]);
        let with = |limits: Vec<Limit>| {
            SchemaSet::create_with_limits([chop_log("ChopLog")], limits).unwrap()
        };
        assert_eq!(with(vec![place.clone()]), with(vec![place.clone()]));
        assert_ne!(with(vec![place]), with(vec![]));
    }

    #[test]
    fn a_count_out_of_range_is_rejected() {
        for count in [0, Limit::MAX_COUNT + 1] {
            assert_eq!(
                limit_findings(limit(count, &[], [fact("at", [var("place")])])),
                [(
                    SchemaValidationErrorKind::LimitCountOutOfRange,
                    count.to_string()
                )]
            );
        }
        let largest = limit(Limit::MAX_COUNT, &[], [fact("at", [var("place")])]);
        assert!(SchemaSet::create_with_limits([], [largest]).is_ok());
    }

    #[test]
    fn a_limit_without_a_pattern_is_rejected() {
        assert_eq!(
            limit_findings(limit(1, &["item"], [])),
            [(
                SchemaValidationErrorKind::LimitWithoutPattern,
                "limit 1 per ?item".to_string()
            )]
        );
    }

    #[test]
    fn a_key_missing_from_a_pattern_is_rejected() {
        let patterns = [
            fact("in", [var("item"), var("room")]),
            fact("handEmpty", []),
        ];
        assert_eq!(
            limit_findings(limit(1, &["item"], patterns)),
            [(
                SchemaValidationErrorKind::LimitKeyNotInPattern,
                "?item".to_string()
            )]
        );
    }

    #[test]
    fn a_shared_variable_outside_the_key_is_rejected_with_the_remedy() {
        let patterns = [
            fact("in", [var("item"), var("room")]),
            fact("holding", [var("item")]),
        ];
        let errors =
            SchemaSet::create_with_limits([], [limit(1, &[], patterns.clone())]).unwrap_err();
        assert_eq!(errors.len(), 1);
        assert_eq!(
            errors[0].kind(),
            SchemaValidationErrorKind::LimitVariableShared
        );
        assert_eq!(errors[0].offending_symbol(), "?item");
        assert_eq!(
            errors[0].schema_name(),
            "limit 1 in(?item, ?room), holding(?item)"
        );
        assert!(errors[0].message().contains("per ?item"));
        assert!(SchemaSet::create_with_limits([], [limit(1, &["item"], patterns)]).is_ok());
    }

    #[test]
    fn findings_on_schemas_and_limits_are_reported_together() {
        let schema = OperatorSchema::new("Bad", [], [], [fact("lit", [var("stray")])], []).unwrap();
        let errors =
            SchemaSet::create_with_limits([schema], [limit(1, &["item"], [fact("handEmpty", [])])])
                .unwrap_err();
        let kinds: Vec<_> = errors.iter().map(SchemaValidationError::kind).collect();
        assert_eq!(
            kinds,
            [
                SchemaValidationErrorKind::UnboundEffectVariable,
                SchemaValidationErrorKind::LimitKeyNotInPattern
            ]
        );
    }

    fn var(name: &str) -> Variable {
        Variable::new(name).unwrap()
    }

    fn fact(functor: &str, args: impl IntoIterator<Item = Variable>) -> planter_unification::Fact {
        Fact::new(functor, args.into_iter().map(Term::Variable)).unwrap()
    }

    // The planner design's firewood domain, one-parameter form: ChopLog(?tree), pre:
    // mature(?tree), hasAxe; add: log(?tree), felled(?tree); del: mature(?tree). Valid under
    // every rule, so it doubles as the "passing schema" fixture across the validation matrix.
    fn chop_log(name: &str) -> OperatorSchema {
        let tree = var("tree");
        OperatorSchema::new(
            name,
            [tree.clone()],
            [fact("mature", [tree.clone()]), fact("hasAxe", [])],
            [fact("log", [tree.clone()]), fact("felled", [tree.clone()])],
            [fact("mature", [tree])],
        )
        .unwrap()
    }

    // Same name as ChopLog, but arity 2 — a legal overload, not a duplicate signature, since both
    // its parameters are actually used (mirrors ChopLog's own validity).
    fn chop_log_with_axe_parameter() -> OperatorSchema {
        let tree = var("tree");
        let axe = var("axe");
        OperatorSchema::new(
            "ChopLog",
            [tree.clone(), axe.clone()],
            [
                fact("mature", [tree.clone()]),
                fact("hasAxe", [axe.clone()]),
            ],
            [fact("log", [tree.clone()]), fact("felled", [tree.clone()])],
            [fact("mature", [tree])],
        )
        .unwrap()
    }

    // Effect variable '?stray' appears in neither the parameters nor the preconditions.
    fn schema_with_unbound_effect_variable() -> OperatorSchema {
        let tree = var("tree");
        let stray = var("stray");
        OperatorSchema::new(
            "Careless",
            [tree.clone()],
            [fact("mature", [tree])],
            [fact("marked", [stray])],
            [],
        )
        .unwrap()
    }

    // Parameter '?unused' is declared but never appears in a precondition or either effect list.
    fn schema_with_unused_parameter() -> OperatorSchema {
        let tree = var("tree");
        let unused = var("unused");
        OperatorSchema::new(
            "Wasteful",
            [tree.clone(), unused],
            [fact("mature", [tree.clone()])],
            [fact("felled", [tree])],
            [],
        )
        .unwrap()
    }

    #[test]
    fn create_unbound_effect_variable_passing_schema_succeeds() {
        assert!(SchemaSet::create([chop_log("ChopLog")]).is_ok());
    }

    #[test]
    fn create_unbound_effect_variable_failing_schema_returns_one_error_naming_the_stray_variable() {
        let errors = SchemaSet::create([schema_with_unbound_effect_variable()]).unwrap_err();

        assert_eq!(errors.len(), 1);
        let error = &errors[0];
        assert_eq!(
            error.kind(),
            SchemaValidationErrorKind::UnboundEffectVariable
        );
        assert_eq!(error.schema_name(), "Careless");
        assert_eq!(error.offending_symbol(), "?stray");
        assert!(
            error
                .message()
                .ends_with("add it to the parameters or constrain it in a precondition.")
        );
    }

    #[test]
    fn create_unused_parameter_passing_schema_succeeds() {
        assert!(SchemaSet::create([chop_log("ChopLog")]).is_ok());
    }

    #[test]
    fn create_unused_parameter_failing_schema_returns_one_error_naming_the_unused_parameter() {
        // A wholly unused parameter appears in no precondition, add, or delete fact, so it also
        // trips UnbindableParameter (see the dedicated `..._trips_both_kinds` test below); this
        // test isolates the UnusedParameter finding's own content within that pair.
        let errors = SchemaSet::create([schema_with_unused_parameter()]).unwrap_err();

        assert_eq!(errors.len(), 2);
        let error = errors
            .iter()
            .find(|e| e.kind() == SchemaValidationErrorKind::UnusedParameter)
            .expect("UnusedParameter error present");
        assert_eq!(error.schema_name(), "Wasteful");
        assert_eq!(error.offending_symbol(), "?unused");
        assert!(error.message().ends_with(
            "remove the parameter or use it — it can only ever reach a plan step unbound."
        ));
    }

    #[test]
    fn create_duplicate_signature_passing_schemas_different_arities_are_legal_overloads() {
        assert!(SchemaSet::create([chop_log("ChopLog"), chop_log_with_axe_parameter()]).is_ok());
    }

    #[test]
    fn create_duplicate_signature_failing_schemas_returns_one_error_naming_the_signature() {
        let errors = SchemaSet::create([chop_log("ChopLog"), chop_log("ChopLog")]).unwrap_err();

        assert_eq!(errors.len(), 1);
        let error = &errors[0];
        assert_eq!(
            error.kind(),
            SchemaValidationErrorKind::DuplicateSchemaSignature
        );
        assert_eq!(error.schema_name(), "ChopLog");
        assert_eq!(error.offending_symbol(), "ChopLog/1");
        assert!(
            error
                .message()
                .ends_with("rename one or change its parameters.")
        );
    }

    #[test]
    fn create_three_same_signature_schemas_returns_exactly_two_duplicate_errors() {
        let errors = SchemaSet::create([
            chop_log("ChopLog"),
            chop_log("ChopLog"),
            chop_log("ChopLog"),
        ])
        .unwrap_err();

        assert_eq!(errors.len(), 2);
        assert!(
            errors
                .iter()
                .all(|e| e.kind() == SchemaValidationErrorKind::DuplicateSchemaSignature)
        );
    }

    #[test]
    fn create_multiple_violations_across_schemas_returns_every_finding_in_one_result() {
        let errors = SchemaSet::create([
            schema_with_unbound_effect_variable(),
            schema_with_unused_parameter(),
            chop_log("ChopLog"),
            chop_log("ChopLog"),
        ])
        .unwrap_err();

        // schema_with_unused_parameter's '?unused' appears in no precondition, add, or delete at
        // all, so it now trips both UnusedParameter and UnbindableParameter from the same call.
        assert_eq!(errors.len(), 4);
        let kinds: Vec<_> = errors.iter().map(SchemaValidationError::kind).collect();
        assert_eq!(
            kinds,
            [
                SchemaValidationErrorKind::UnboundEffectVariable,
                SchemaValidationErrorKind::UnusedParameter,
                SchemaValidationErrorKind::UnbindableParameter,
                SchemaValidationErrorKind::DuplicateSchemaSignature,
            ]
        );
    }

    #[test]
    fn create_empty_collection_succeeds_with_an_empty_schema_set() {
        let set = SchemaSet::create(Vec::new()).unwrap();

        assert_eq!(set.schemas(), []);
    }

    #[test]
    fn create_valid_set_round_trips_through_get() {
        let chop_log = chop_log("ChopLog");

        let set = SchemaSet::create([chop_log.clone()]).unwrap();

        assert_eq!(set.get("ChopLog", 1), Some(&chop_log));
    }

    #[test]
    fn create_same_name_different_arity_both_resolve_distinctly_through_get() {
        let one_arg = chop_log("ChopLog");
        let two_args = chop_log_with_axe_parameter();

        let set = SchemaSet::create([one_arg.clone(), two_args.clone()]).unwrap();

        assert_eq!(set.get("ChopLog", 1), Some(&one_arg));
        assert_eq!(set.get("ChopLog", 2), Some(&two_args));
    }

    #[test]
    fn get_unregistered_signature_returns_none() {
        let set = SchemaSet::create([chop_log("ChopLog")]).unwrap();

        assert_eq!(set.get("ChopLog", 99), None);
        assert_eq!(set.get("Missing", 1), None);
    }

    #[test]
    fn schemas_preserves_registration_order() {
        let a = chop_log("First");
        let b = chop_log("Second");
        let c = chop_log("Third");

        let set = SchemaSet::create([a.clone(), b.clone(), c.clone()]).unwrap();

        assert_eq!(set.schemas(), [a, b, c]);
    }

    // A variable bound only by a precondition (not a parameter) is legal in effects: `?tree` in
    // `chop_log` is a parameter, but this checks the bound-set is parameters UNION precondition
    // variables, not parameters alone, by using a variable that is a precondition-only binder.
    #[test]
    fn variable_bound_only_by_precondition_is_legal_in_effects() {
        let tree = var("tree");
        let schema = OperatorSchema::new(
            "PreconditionBound",
            [],
            [fact("mature", [tree.clone()])],
            [fact("felled", [tree])],
            [],
        )
        .unwrap();

        assert!(SchemaSet::create([schema]).is_ok());
    }

    // A parameter used only in effects (never in a precondition) still counts as used — the C#
    // "used" definition spans preconditions and both effect lists, not preconditions alone.
    #[test]
    fn parameter_used_only_in_effects_is_not_reported_as_unused() {
        let tree = var("tree");
        let schema = OperatorSchema::new(
            "EffectOnlyParameter",
            [tree.clone()],
            [],
            [fact("felled", [tree])],
            [],
        )
        .unwrap();

        assert!(SchemaSet::create([schema]).is_ok());
    }

    // ADR-0005 / design's Clean(?spot, ?dirt) scenario: ?dirt is used only in the delete list, so
    // it registers as "used" (UnusedParameter passes) but regression can never bind it a value.
    fn schema_with_delete_only_parameter() -> OperatorSchema {
        let spot = var("spot");
        let dirt = var("dirt");
        OperatorSchema::new(
            "Clean",
            [spot.clone(), dirt.clone()],
            [fact("at", [var("agent"), spot.clone()])],
            [fact("clean", [spot])],
            [fact("dirty", [dirt])],
        )
        .unwrap()
    }

    #[test]
    fn create_unbindable_parameter_delete_only_schema_is_rejected() {
        let errors = SchemaSet::create([schema_with_delete_only_parameter()]).unwrap_err();

        assert_eq!(errors.len(), 1);
        let error = &errors[0];
        assert_eq!(error.kind(), SchemaValidationErrorKind::UnbindableParameter);
        assert_eq!(error.schema_name(), "Clean");
        assert_eq!(error.offending_symbol(), "?dirt");
        assert!(error.message().contains("Clean"));
        assert!(error.message().contains("?dirt"));
        assert!(error.message().ends_with(
            "add it to a precondition, move it into an add effect, or drop the parameter."
        ));
    }

    // Move(?from, ?to): ?to appears only in the add list. The bindable set is preconditions UNION
    // add list, not preconditions alone, so this standard STRIPS pattern must still register.
    #[test]
    fn create_unbindable_parameter_add_only_parameter_still_registers() {
        let from = var("from");
        let to = var("to");
        let schema = OperatorSchema::new(
            "Move",
            [from.clone(), to.clone()],
            [fact("at", [var("agent"), from.clone()])],
            [fact("at", [var("agent"), to])],
            [fact("at", [var("agent"), from])],
        )
        .unwrap();

        assert!(SchemaSet::create([schema]).is_ok());
    }

    // A parameter bound only by a precondition (never appearing in the add list) is bindable and
    // must still register.
    #[test]
    fn create_unbindable_parameter_precondition_only_parameter_still_registers() {
        assert!(SchemaSet::create([chop_log("ChopLog")]).is_ok());
    }

    // A wholly unused parameter (no precondition, no effect at all) trips both UnusedParameter
    // and UnbindableParameter from the same call — the rules are independent and neither
    // suppresses the other.
    #[test]
    fn create_unbindable_parameter_wholly_unused_parameter_trips_both_kinds() {
        let errors = SchemaSet::create([schema_with_unused_parameter()]).unwrap_err();

        let kinds: HashSet<_> = errors.iter().map(SchemaValidationError::kind).collect();
        assert_eq!(errors.len(), 2);
        assert!(kinds.contains(&SchemaValidationErrorKind::UnusedParameter));
        assert!(kinds.contains(&SchemaValidationErrorKind::UnbindableParameter));
    }

    // A schema breaking the new rule and a different schema breaking an older rule both report
    // from one call — the collect-all-then-return pass covers the new rule too.
    #[test]
    fn create_unbindable_parameter_alongside_a_different_rule_returns_both() {
        let errors = SchemaSet::create([
            schema_with_delete_only_parameter(),
            schema_with_unbound_effect_variable(),
        ])
        .unwrap_err();

        assert_eq!(errors.len(), 2);
        let kinds: Vec<_> = errors.iter().map(SchemaValidationError::kind).collect();
        assert_eq!(
            kinds,
            [
                SchemaValidationErrorKind::UnbindableParameter,
                SchemaValidationErrorKind::UnboundEffectVariable,
            ]
        );
    }
}

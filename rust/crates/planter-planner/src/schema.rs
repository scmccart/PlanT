//! Operator schemas: lifted STRIPS action definitions, plus the cost specification they carry.

use std::fmt;
use std::sync::Arc;

use planter_fact_store::State;
use planter_unification::{Constant, Fact, Renaming, Substitution, Symbol, Term, Variable};

use crate::cost::Cost;
use crate::numbers::{Comparison, Effect};

/// The host-function signature behind [`ActionCost::Computed`], named to keep the enum's
/// definition (and every call site that mentions it) readable.
pub type CostFn = Arc<dyn Fn(&StepArguments, &State) -> Cost + Send + Sync>;

/// What a [`StepArguments`] lookup finds.
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum StepArgument<'a> {
    /// The argument's constant.
    Known(&'a Constant),
    /// The operator has this parameter, and the search has not found its value yet. Only
    /// [`PlanningStrategy::Backward`](crate::PlanningStrategy::Backward) asks for a price this
    /// early.
    NotYetKnown,
    /// The operator has no such parameter, which is most often a typing mistake in the cost
    /// function.
    NoSuchParameter,
}

impl<'a> StepArgument<'a> {
    /// The constant, or `None` when there is none, for either reason.
    #[must_use]
    pub fn known(self) -> Option<&'a Constant> {
        match self {
            Self::Known(constant) => Some(constant),
            Self::NotYetKnown | Self::NoSuchParameter => None,
        }
    }
}

/// The arguments of the step that a cost function prices: one for each parameter of the operator,
/// found by the parameter's name as the schema's author wrote it, or by position.
#[derive(Clone, Debug, PartialEq)]
pub struct StepArguments {
    arguments: Vec<(Variable, Option<Constant>)>,
}

impl StepArguments {
    /// The arguments of a step, in parameter order, each with its value if that is known. The
    /// planner builds these itself. A host needs this only to test a cost function on its own.
    #[must_use]
    pub fn new(arguments: impl IntoIterator<Item = (Variable, Option<Constant>)>) -> Self {
        Self {
            arguments: arguments.into_iter().collect(),
        }
    }

    // The renamed parameters of a standardized-apart schema keep the names their author gave them.
    fn resolve(parameters: &[Variable], bindings: &Substitution) -> Self {
        Self::new(parameters.iter().map(|parameter| {
            let value = match bindings.walk(&Term::Variable(parameter.clone())) {
                Term::Constant(constant) => Some(constant),
                Term::Variable(_) => None,
            };
            (parameter.clone(), value)
        }))
    }

    /// The argument of the parameter with this name, given without the leading `?`.
    #[must_use]
    pub fn get(&self, parameter: &str) -> StepArgument<'_> {
        self.at(self
            .arguments
            .iter()
            .position(|(variable, _)| variable.name() == parameter)
            .unwrap_or(usize::MAX))
    }

    /// The argument at this position, counting from zero.
    #[must_use]
    pub fn at(&self, position: usize) -> StepArgument<'_> {
        match self.arguments.get(position) {
            Some((_, Some(constant))) => StepArgument::Known(constant),
            Some((_, None)) => StepArgument::NotYetKnown,
            None => StepArgument::NoSuchParameter,
        }
    }

    /// How many parameters the operator has.
    #[must_use]
    pub fn len(&self) -> usize {
        self.arguments.len()
    }

    /// Whether the operator has no parameters.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.arguments.is_empty()
    }
}

/// Cost specification for an [`OperatorSchema`]: either a fixed [`Cost`], or a host function of the
/// step's arguments and the start state.
///
/// # When a cost function is called
///
/// The state is always the start state of the call. The function must give the same answer whenever
/// it is asked about the same arguments and state (see `docs/designs/planner.md`).
///
/// - A **forward** strategy asks once for each step that could be useful, before it searches, with
///   every argument known. It asks about steps the plan does not use.
/// - The **backward** strategy asks when a step enters a partial plan, and an argument may then be
///   [`StepArgument::NotYetKnown`]. The function should return the least the step could cost, for
///   the best search order. It asks again for each step of a solution, with every argument known,
///   and the plan reports that price.
///
/// [`ActionCost::Static`] is always the same value.
///
/// # Panics
///
/// The planner calls a `Computed` function synchronously and does not catch panics. A panic inside
/// the host function propagates out of the planning call. The planner's no-panic guarantee covers
/// the planner's own code, not host callbacks.
///
/// `ActionCost` deliberately has no `PartialEq` impl: a `Computed` variant wraps a `Fn` closure
/// whose equality is not structurally meaningful, and [`OperatorSchema`]'s equality excludes
/// `cost` entirely (see its documentation) — so no comparison is ever needed.
#[derive(Clone)]
pub enum ActionCost {
    /// A fixed cost, independent of arguments and state.
    Static(Cost),
    /// A host function computing cost from the step's arguments and the start state, called as
    /// documented on [`ActionCost`].
    Computed(CostFn),
}

impl ActionCost {
    /// Resolves this cost for a step with these `arguments` in a call that starts from `state`.
    ///
    /// [`ActionCost::Static`] ignores both and returns its fixed value; [`ActionCost::Computed`]
    /// invokes the host function with exactly these inputs. Performs no range checks of its own
    /// — the host function already returns a validated [`Cost`].
    #[must_use]
    pub fn evaluate(&self, arguments: &StepArguments, state: &State) -> Cost {
        match self {
            Self::Static(value) => *value,
            Self::Computed(compute) => compute(arguments, state),
        }
    }
}

impl fmt::Debug for ActionCost {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Static(value) => f.debug_tuple("Static").field(value).finish(),
            Self::Computed(_) => f.debug_tuple("Computed").field(&"<fn>").finish(),
        }
    }
}

/// Construction-contract violation for [`OperatorSchema`].
#[derive(Clone, Debug, PartialEq)]
#[non_exhaustive]
pub enum SchemaShapeError {
    /// The schema's name was empty or consisted only of whitespace.
    EmptyName {
        /// The rejected input, verbatim.
        value: String,
    },
}

impl fmt::Display for SchemaShapeError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::EmptyName { value } => write!(
                f,
                "operator schema name must not be empty or whitespace; got {value:?}"
            ),
        }
    }
}

impl std::error::Error for SchemaShapeError {}

/// One lifted STRIPS action definition: a name, its parameters, and the preconditions and
/// add/delete lists over those parameters (and any other variables), plus the cost of applying
/// it.
///
/// Construction ([`OperatorSchema::new`]) validates only local *shape* — a non-empty name; the
/// cross-schema *semantic* checks (every effect variable reachable, no duplicate signature, every
/// parameter used) are `SchemaSet`'s concern, not this type's.
#[derive(Clone)]
pub struct OperatorSchema {
    name: Symbol,
    parameters: Arc<[Variable]>,
    preconditions: Arc<[Fact]>,
    comparisons: Arc<[Comparison]>,
    add_list: Arc<[Effect]>,
    // The effects of `add_list` without a sum, as the facts that backward regression unifies. It
    // refuses a model with a sum, so there these are all of them.
    plain_adds: Arc<[Fact]>,
    delete_list: Arc<[Fact]>,
    cost: ActionCost,
}

impl OperatorSchema {
    /// Constructs a schema, validating only local shape — see the type documentation for what is
    /// and isn't checked here. `cost` defaults to [`ActionCost::Static`] of `1` when `None`.
    ///
    /// # Errors
    ///
    /// Returns [`SchemaShapeError::EmptyName`] if `name` is empty or whitespace-only.
    ///
    /// # Panics
    ///
    /// Never in practice: the default cost is built from the literal `1.0`, which
    /// [`Cost::new`] always accepts.
    pub fn new(
        name: &str,
        parameters: impl IntoIterator<Item = Variable>,
        preconditions: impl IntoIterator<Item = Fact>,
        add_list: impl IntoIterator<Item = Fact>,
        delete_list: impl IntoIterator<Item = Fact>,
    ) -> Result<Self, SchemaShapeError> {
        let name = Symbol::new(name).map_err(|_| SchemaShapeError::EmptyName {
            value: name.to_string(),
        })?;

        let plain_adds: Arc<[Fact]> = add_list.into_iter().collect();
        Ok(Self {
            name,
            parameters: parameters.into_iter().collect(),
            preconditions: preconditions.into_iter().collect(),
            comparisons: Arc::default(),
            add_list: plain_adds.iter().cloned().map(Effect::Fact).collect(),
            plain_adds,
            delete_list: delete_list.into_iter().collect(),
            cost: ActionCost::Static(Cost::new(1.0).expect("1.0 is a valid cost")),
        })
    }

    /// Returns a copy of this schema with `comparisons` beside its preconditions. A step applies
    /// only when every one of them is true. Each variable they use must occur in a precondition,
    /// which registration checks ([`crate::SchemaSet::create`]).
    ///
    /// Only the forward strategies plan with a schema that compares numbers.
    #[must_use]
    pub fn with_comparisons(mut self, comparisons: impl IntoIterator<Item = Comparison>) -> Self {
        self.comparisons = comparisons.into_iter().collect();
        self
    }

    /// Returns a copy of this schema with `add_list` in place of its current one. Unlike
    /// [`Self::new`], this can add facts with computed numbers, such as `hp(?e, ?h - 3)`. Each
    /// variable of a sum must occur in a precondition, which registration checks.
    ///
    /// Only the forward strategies plan with a schema that computes numbers.
    #[must_use]
    pub fn with_add_list(mut self, add_list: impl IntoIterator<Item = Effect>) -> Self {
        self.add_list = add_list.into_iter().collect();
        self.plain_adds = plain(&self.add_list);
        self
    }

    /// Returns a copy of this schema with `cost` in place of its current cost.
    #[must_use]
    pub fn with_cost(mut self, cost: ActionCost) -> Self {
        self.cost = cost;
        self
    }

    /// The schema's name. Combined with arity (parameter count), identifies its registration
    /// signature.
    #[must_use]
    pub fn name(&self) -> &str {
        &self.name
    }

    /// The operator's formal parameters, in declaration order.
    #[must_use]
    pub fn parameters(&self) -> &[Variable] {
        &self.parameters
    }

    /// The conditions that must hold for this operator to apply, over [`Self::parameters`] and
    /// any other variables.
    #[must_use]
    pub fn preconditions(&self) -> &[Fact] {
        &self.preconditions
    }

    /// The comparisons that must be true for this operator to apply, beside
    /// [`Self::preconditions`].
    #[must_use]
    pub fn comparisons(&self) -> &[Comparison] {
        &self.comparisons
    }

    /// The facts this operator asserts true when applied, some of them perhaps with a number that
    /// is computed when the step is made.
    #[must_use]
    pub fn add_list(&self) -> &[Effect] {
        &self.add_list
    }

    /// The effects of [`Self::add_list`] that hold no sum.
    pub(crate) fn plain_adds(&self) -> &[Fact] {
        &self.plain_adds
    }

    /// Whether an effect holds a sum.
    pub(crate) fn computes(&self) -> bool {
        self.plain_adds.len() < self.add_list.len()
    }

    /// The facts this operator asserts false when applied.
    #[must_use]
    pub fn delete_list(&self) -> &[Fact] {
        &self.delete_list
    }

    /// The cost of applying this operator; defaults to [`ActionCost::Static`] of `1` when
    /// unspecified at construction.
    #[must_use]
    pub fn cost(&self) -> &ActionCost {
        &self.cost
    }

    /// The price of this schema's step under `bindings`, which may leave an argument unknown. The
    /// arguments are resolved only when a cost function will read them.
    pub(crate) fn price(&self, bindings: &Substitution, state: &State) -> Cost {
        match &self.cost {
            ActionCost::Static(value) => *value,
            ActionCost::Computed(compute) => {
                compute(&StepArguments::resolve(&self.parameters, bindings), state)
            }
        }
    }

    /// Returns a fresh-variable copy of this schema: one [`Renaming`] instance applied across
    /// [`Self::parameters`], [`Self::preconditions`], [`Self::add_list`], and
    /// [`Self::delete_list`], so a variable shared between a precondition and an effect in this
    /// schema is renamed to the same fresh variable in the copy, while nothing is shared with
    /// this schema or with any other copy.
    ///
    /// [`Self::cost`] transfers untouched — the same [`ActionCost`] instance (for
    /// [`ActionCost::Computed`], the same `Arc`). A computed cost finds its arguments by parameter
    /// name, and a renamed parameter keeps its name.
    #[must_use]
    pub fn standardize_apart(&self) -> Self {
        let mut renaming = Renaming::fresh();
        let add_list: Arc<[Effect]> = self
            .add_list
            .iter()
            .map(|effect| effect.renamed(&mut renaming))
            .collect();
        Self {
            name: self.name.clone(),
            parameters: self.parameters.iter().map(|p| renaming.rename(p)).collect(),
            preconditions: self
                .preconditions
                .iter()
                .map(|f| renaming.apply_fact(f))
                .collect(),
            comparisons: self
                .comparisons
                .iter()
                .map(|comparison| comparison.renamed(&mut renaming))
                .collect(),
            plain_adds: plain(&add_list),
            add_list,
            delete_list: self
                .delete_list
                .iter()
                .map(|f| renaming.apply_fact(f))
                .collect(),
            cost: self.cost.clone(),
        }
    }
}

fn plain(add_list: &[Effect]) -> Arc<[Fact]> {
    add_list
        .iter()
        .filter_map(Effect::as_fact)
        .cloned()
        .collect()
}

// `Arc<[T]>`'s equality is element-wise (unlike C#'s `ImmutableArray<T>`, whose default equality
// is reference/value-of-struct — see the C# `OperatorSchema.Equals` remarks), so a plain field
// comparison already gives structural equality here. `cost` is deliberately excluded: an
// `ActionCost::Computed` wraps a `Fn` closure whose equality is not structurally meaningful, and
// two schemas are the same schema iff their STRIPS shape (name, parameters, preconditions,
// add/delete lists) matches — a `Static`/`Computed` difference, or two `Computed`s wrapping
// different closures, does not make them different schemas.
impl PartialEq for OperatorSchema {
    fn eq(&self, other: &Self) -> bool {
        self.name == other.name
            && self.parameters == other.parameters
            && self.preconditions == other.preconditions
            && self.comparisons == other.comparisons
            && self.add_list == other.add_list
            && self.delete_list == other.delete_list
    }
}

impl Eq for OperatorSchema {}

impl fmt::Debug for OperatorSchema {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.debug_struct("OperatorSchema")
            .field("name", &self.name)
            .field("parameters", &self.parameters)
            .field("preconditions", &self.preconditions)
            .field("comparisons", &self.comparisons)
            .field("add_list", &self.add_list)
            .field("delete_list", &self.delete_list)
            .field("cost", &self.cost)
            // What is left out, `plain_adds`, is the facts of `add_list` again.
            .finish_non_exhaustive()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn var(name: &str) -> Variable {
        Variable::new(name).unwrap()
    }

    fn fact(functor: &str, args: impl IntoIterator<Item = Variable>) -> Fact {
        Fact::new(
            functor,
            args.into_iter().map(planter_unification::Term::Variable),
        )
        .unwrap()
    }

    // The planner design's firewood domain: ChopLog(?tree), pre: mature(?tree), hasAxe;
    // add: log(?tree), felled(?tree); del: mature(?tree). Shares a variable (?tree) between a
    // precondition and both effect lists — exactly the coherence `standardize_apart` must
    // preserve.
    fn chop_log() -> OperatorSchema {
        let tree = var("tree");
        OperatorSchema::new(
            "ChopLog",
            [tree.clone()],
            [fact("mature", [tree.clone()]), fact("hasAxe", [])],
            [fact("log", [tree.clone()]), fact("felled", [tree.clone()])],
            [fact("mature", [tree])],
        )
        .unwrap()
    }

    // --- shape validation ---

    #[test]
    fn new_rejects_empty_name() {
        let err = OperatorSchema::new("", [], [], [], []).unwrap_err();
        assert_eq!(
            err,
            SchemaShapeError::EmptyName {
                value: String::new()
            }
        );
        assert!(err.to_string().to_lowercase().contains("name"));
    }

    #[test]
    fn new_rejects_whitespace_only_name() {
        assert!(OperatorSchema::new("   ", [], [], [], []).is_err());
    }

    #[test]
    fn new_accepts_and_round_trips_all_components() {
        let tree = var("tree");
        let preconditions = [fact("mature", [tree.clone()]), fact("hasAxe", [])];
        let add_list = [fact("log", [tree.clone()]), fact("felled", [tree.clone()])];
        let delete_list = [fact("mature", [tree.clone()])];

        let schema = OperatorSchema::new(
            "ChopLog",
            [tree.clone()],
            preconditions.clone(),
            add_list.clone(),
            delete_list.clone(),
        )
        .unwrap();

        assert_eq!(schema.name(), "ChopLog");
        assert_eq!(schema.parameters(), [tree]);
        assert_eq!(schema.preconditions(), preconditions);
        assert_eq!(schema.add_list(), add_list);
        assert_eq!(schema.delete_list(), delete_list);
    }

    // --- default cost / with_cost ---

    #[test]
    fn default_cost_is_static_one() {
        let schema = chop_log();

        match schema.cost() {
            ActionCost::Static(value) => assert_eq!(*value, Cost::new(1.0).unwrap()),
            ActionCost::Computed(_) => panic!("expected Static"),
        }
    }

    #[test]
    fn with_cost_replaces_the_default() {
        let schema = chop_log().with_cost(ActionCost::Static(Cost::new(4.0).unwrap()));

        match schema.cost() {
            ActionCost::Static(value) => assert_eq!(*value, Cost::new(4.0).unwrap()),
            ActionCost::Computed(_) => panic!("expected Static"),
        }
    }

    // --- ActionCost evaluation ---

    #[test]
    fn static_cost_evaluate_ignores_inputs_and_returns_its_value() {
        let cost = ActionCost::Static(Cost::new(4.0).unwrap());

        let evaluated = cost.evaluate(&StepArguments::new([]), &State::empty());

        assert_eq!(evaluated, Cost::new(4.0).unwrap());
    }

    #[test]
    fn computed_cost_evaluate_invokes_the_closure_with_the_given_inputs() {
        let oak3 = Constant::str("oak3").unwrap();
        let expected = oak3.clone();
        let cost = ActionCost::Computed(Arc::new(move |arguments, state| {
            assert_eq!(arguments.get("tree"), StepArgument::Known(&expected));
            assert!(state.is_empty());
            Cost::new(9.0).unwrap()
        }));

        let evaluated = cost.evaluate(
            &StepArguments::new([(var("tree"), Some(oak3))]),
            &State::empty(),
        );

        assert_eq!(evaluated, Cost::new(9.0).unwrap());
    }

    #[test]
    fn an_argument_is_found_by_name_and_by_position() {
        let oak3 = Constant::str("oak3").unwrap();
        let arguments =
            StepArguments::new([(var("tree"), Some(oak3.clone())), (var("yard"), None)]);

        assert_eq!(arguments.len(), 2);
        assert_eq!(arguments.get("tree"), StepArgument::Known(&oak3));
        assert_eq!(arguments.at(0), StepArgument::Known(&oak3));
        assert_eq!(arguments.get("yard"), StepArgument::NotYetKnown);
        assert_eq!(arguments.at(1), StepArgument::NotYetKnown);
        // A typing mistake does not look like an argument that is still to be found.
        assert_eq!(arguments.get("tre"), StepArgument::NoSuchParameter);
        assert_eq!(arguments.get("?tree"), StepArgument::NoSuchParameter);
        assert_eq!(arguments.at(2), StepArgument::NoSuchParameter);
    }

    #[test]
    fn price_resolves_renamed_parameters_by_their_authored_names() {
        let schema = chop_log().with_cost(ActionCost::Computed(Arc::new(|arguments, _| {
            Cost::new(match arguments.get("tree") {
                StepArgument::Known(_) => 2.0,
                StepArgument::NotYetKnown => 1.0,
                StepArgument::NoSuchParameter => 99.0,
            })
            .unwrap()
        })));
        let copy = schema.standardize_apart();
        let bound = planter_unification::unify_facts(
            &fact("mature", [copy.parameters()[0].clone()]),
            &Fact::new("mature", [Term::Constant(Constant::str("oak3").unwrap())]).unwrap(),
            &Substitution::EMPTY,
        )
        .unwrap();

        let price = |bindings| copy.price(bindings, &State::empty());
        assert_eq!(price(&Substitution::EMPTY), Cost::new(1.0).unwrap());
        assert_eq!(price(&bound), Cost::new(2.0).unwrap());
    }

    #[test]
    fn computed_cost_clone_shares_the_same_arc() {
        let inner: CostFn = Arc::new(|_, _| Cost::ZERO);
        let cost = ActionCost::Computed(Arc::clone(&inner));
        let cloned = cost.clone();

        let (ActionCost::Computed(a), ActionCost::Computed(b)) = (&cost, &cloned) else {
            panic!("expected Computed");
        };
        assert!(Arc::ptr_eq(a, b));
    }

    // --- equality: cost-excluded ---

    #[test]
    fn equal_schemas_built_separately_are_equal() {
        assert_eq!(chop_log(), chop_log());
    }

    #[test]
    fn schemas_differing_only_by_cost_value_are_equal() {
        let a = chop_log().with_cost(ActionCost::Static(Cost::new(4.0).unwrap()));
        let b = chop_log().with_cost(ActionCost::Static(Cost::new(99.0).unwrap()));

        assert_eq!(a, b);
    }

    #[test]
    fn schemas_differing_by_static_versus_computed_cost_are_equal() {
        let a = chop_log().with_cost(ActionCost::Static(Cost::new(4.0).unwrap()));
        let b = chop_log().with_cost(ActionCost::Computed(Arc::new(|_, _| {
            Cost::new(4.0).unwrap()
        })));

        assert_eq!(a, b);
    }

    #[test]
    fn schemas_differing_by_name_are_not_equal() {
        let tree = var("tree");
        let a = OperatorSchema::new("ChopLog", [tree.clone()], [], [], []).unwrap();
        let b = OperatorSchema::new("Fell", [tree], [], [], []).unwrap();

        assert_ne!(a, b);
    }

    #[test]
    fn schemas_differing_by_parameters_are_not_equal() {
        let a = OperatorSchema::new("ChopLog", [var("tree")], [], [], []).unwrap();
        let b = OperatorSchema::new("ChopLog", [var("log")], [], [], []).unwrap();

        assert_ne!(a, b);
    }

    #[test]
    fn schemas_differing_by_preconditions_are_not_equal() {
        let tree = var("tree");
        let a = OperatorSchema::new(
            "ChopLog",
            [tree.clone()],
            [fact("mature", [tree.clone()])],
            [],
            [],
        )
        .unwrap();
        let b = OperatorSchema::new("ChopLog", [tree.clone()], [fact("young", [tree])], [], [])
            .unwrap();

        assert_ne!(a, b);
    }

    #[test]
    fn schemas_differing_by_add_list_are_not_equal() {
        let tree = var("tree");
        let a = OperatorSchema::new(
            "ChopLog",
            [tree.clone()],
            [],
            [fact("log", [tree.clone()])],
            [],
        )
        .unwrap();
        let b = OperatorSchema::new("ChopLog", [tree.clone()], [], [fact("felled", [tree])], [])
            .unwrap();

        assert_ne!(a, b);
    }

    #[test]
    fn schemas_differing_by_delete_list_are_not_equal() {
        let tree = var("tree");
        let a = OperatorSchema::new(
            "ChopLog",
            [tree.clone()],
            [],
            [],
            [fact("mature", [tree.clone()])],
        )
        .unwrap();
        let b = OperatorSchema::new("ChopLog", [tree.clone()], [], [], [fact("young", [tree])])
            .unwrap();

        assert_ne!(a, b);
    }

    // --- standardize_apart coherence ---

    #[test]
    fn standardize_apart_renames_shared_variable_to_the_same_fresh_variable_throughout() {
        let schema = chop_log();

        let copy = schema.standardize_apart();

        let precondition_tree = variable_arg(&copy.preconditions()[0]);
        let add_tree = variable_arg(&copy.plain_adds()[0]);
        let felled_tree = variable_arg(&copy.plain_adds()[1]);
        let delete_tree = variable_arg(&copy.delete_list()[0]);
        let parameter_tree = &copy.parameters()[0];

        assert_eq!(precondition_tree, *parameter_tree);
        assert_eq!(add_tree, *parameter_tree);
        assert_eq!(felled_tree, *parameter_tree);
        assert_eq!(delete_tree, *parameter_tree);
    }

    #[test]
    fn standardize_apart_returns_variables_distinct_from_the_original() {
        let schema = chop_log();
        let original_tree = schema.parameters()[0].clone();

        let copy = schema.standardize_apart();

        assert_ne!(original_tree, copy.parameters()[0]);
        assert_eq!(original_tree.generation(), 0);
        assert_ne!(copy.parameters()[0].generation(), 0);
    }

    #[test]
    fn standardize_apart_two_copies_share_no_variables() {
        let schema = chop_log();

        let copy_a = schema.standardize_apart();
        let copy_b = schema.standardize_apart();

        assert_ne!(copy_a.parameters()[0], copy_b.parameters()[0]);
    }

    #[test]
    fn standardize_apart_leaves_the_original_schema_unchanged() {
        let schema = chop_log();
        let original_parameters = schema.parameters().to_vec();
        let original_preconditions = schema.preconditions().to_vec();
        let original_add_list = schema.add_list().to_vec();
        let original_delete_list = schema.delete_list().to_vec();

        let _ = schema.standardize_apart();

        assert_eq!(schema.parameters(), original_parameters);
        assert_eq!(schema.preconditions(), original_preconditions);
        assert_eq!(schema.add_list(), original_add_list);
        assert_eq!(schema.delete_list(), original_delete_list);
        assert_eq!(schema.parameters()[0].generation(), 0);
    }

    #[test]
    fn standardize_apart_transfers_the_same_computed_cost_arc_untouched() {
        let inner: CostFn = Arc::new(|_, _| Cost::ZERO);
        let schema = chop_log().with_cost(ActionCost::Computed(Arc::clone(&inner)));

        let copy = schema.standardize_apart();

        let ActionCost::Computed(copied) = copy.cost() else {
            panic!("expected Computed");
        };
        assert!(Arc::ptr_eq(&inner, copied));
    }

    #[test]
    fn standardize_apart_applied_twice_replaces_generation_rather_than_stacking() {
        let schema = chop_log();

        let once = schema.standardize_apart();
        let twice = once.standardize_apart();

        let name = twice.parameters()[0].to_string();
        assert!(
            regex_like_generation_suffix(&name),
            "expected `?tree#<digits>`, got {name}"
        );
    }

    fn variable_arg(f: &Fact) -> Variable {
        match &f.args()[0] {
            planter_unification::Term::Variable(v) => v.clone(),
            planter_unification::Term::Constant(_) => panic!("expected a variable argument"),
        }
    }

    fn regex_like_generation_suffix(s: &str) -> bool {
        let Some(rest) = s.strip_prefix("?tree#") else {
            return false;
        };
        !rest.is_empty() && rest.chars().all(|c| c.is_ascii_digit())
    }
}

//! The document: the value a text loads to and the writer writes from.

use std::collections::HashSet;
use std::fmt;
use std::sync::Arc;

use planter_fact_store::State;
use planter_planner::{ActionCost, Goal, SchemaSet};
use planter_unification::Symbol;

/// A goal with an optional name, as a document lists it.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct NamedGoal {
    name: Option<Symbol>,
    goal: Goal,
}

impl NamedGoal {
    /// An unnamed goal. A document may hold one only when it holds no other goal.
    #[must_use]
    pub fn anonymous(goal: Goal) -> Self {
        Self { name: None, goal }
    }

    /// A goal named `name`.
    #[must_use]
    pub fn named(name: Symbol, goal: Goal) -> Self {
        Self {
            name: Some(name),
            goal,
        }
    }

    /// The goal's name, or `None` for an anonymous goal.
    #[must_use]
    pub fn name(&self) -> Option<&str> {
        self.name.as_deref()
    }

    /// The goal itself.
    #[must_use]
    pub fn goal(&self) -> &Goal {
        &self.goal
    }
}

/// Why [`Document::new`] rejected a list of goals: the goal-naming rule says that with two or more
/// goals, every goal is named and the names are distinct.
#[derive(Clone, Debug, PartialEq, Eq)]
#[non_exhaustive]
pub enum DocumentError {
    /// The goal at `index` is anonymous, and the document holds two or more goals.
    UnnamedGoal {
        /// The goal's 0-based index in the document's goal list.
        index: usize,
    },
    /// The goal at `index` repeats the name of an earlier goal.
    DuplicateGoalName {
        /// The goal's 0-based index in the document's goal list.
        index: usize,
        /// The repeated name.
        name: String,
    },
}

impl fmt::Display for DocumentError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::UnnamedGoal { index } => write!(
                f,
                "goal {index} is unnamed, but a document with two or more goals must name every goal"
            ),
            Self::DuplicateGoalName { index, name } => write!(
                f,
                "goal {index} repeats the name '{name}' of an earlier goal; goal names must be distinct"
            ),
        }
    }
}

impl std::error::Error for DocumentError {}

/// Every goal-naming violation in `names` (each goal's name, in document order), in that order.
/// One list serves both the document constructor and the loader's semantic phase, so the two can
/// never disagree about the rule.
pub(crate) fn goal_naming_violations<'a>(
    names: impl ExactSizeIterator<Item = Option<&'a str>>,
) -> Vec<DocumentError> {
    if names.len() < 2 {
        return Vec::new();
    }
    let mut seen = HashSet::new();
    let mut violations = Vec::new();
    for (index, name) in names.enumerate() {
        match name {
            None => violations.push(DocumentError::UnnamedGoal { index }),
            Some(name) => {
                if !seen.insert(name) {
                    violations.push(DocumentError::DuplicateGoalName {
                        index,
                        name: name.to_string(),
                    });
                }
            }
        }
    }
    violations
}

/// A planning domain and problem: the initial state, the operator schemas, and the goals.
///
/// An immutable value with structural equality: two documents are equal when their states are
/// equal, their limits are pairwise equal in order, their operator schemas are pairwise equal in order **with equal costs**, and their goals
/// are pairwise equal in order with equal names. [`planter_planner::OperatorSchema`]'s own equality
/// compares name, parameters, preconditions, and add and delete lists but not cost, so the
/// document compares costs itself: two static costs are equal when their values are equal (so a
/// cost of `-0` equals a cost of `0`), and a host-computed cost is equal only to the same function
/// (the same `Arc` allocation), never to a static cost.
///
/// Construction enforces the goal-naming rule, so a document that breaks it cannot exist. A
/// document comes from [`crate::load`] or from [`Document::new`]; either way
/// [`write`](fn@crate::write) accepts it.
#[derive(Clone, Debug)]
pub struct Document {
    state: State,
    schemas: SchemaSet,
    goals: Arc<[NamedGoal]>,
}

impl Document {
    /// Builds a document from its initial state, its schema set, and its goals in order.
    ///
    /// # Errors
    ///
    /// Returns the first goal-naming violation, in goal order, if there are two or more goals and
    /// one is unnamed or repeats an earlier goal's name.
    pub fn new(
        state: State,
        schemas: SchemaSet,
        goals: impl IntoIterator<Item = NamedGoal>,
    ) -> Result<Self, DocumentError> {
        let goals: Arc<[NamedGoal]> = goals.into_iter().collect();
        if let Some(violation) = goal_naming_violations(goals.iter().map(NamedGoal::name))
            .into_iter()
            .next()
        {
            return Err(violation);
        }
        Ok(Self {
            state,
            schemas,
            goals,
        })
    }

    /// The initial state: the text's facts.
    #[must_use]
    pub fn state(&self) -> &State {
        &self.state
    }

    /// The validated operator schemas and limits, each in clause order.
    #[must_use]
    pub fn schemas(&self) -> &SchemaSet {
        &self.schemas
    }

    /// The goals, in clause order.
    #[must_use]
    pub fn goals(&self) -> &[NamedGoal] {
        &self.goals
    }
}

impl PartialEq for Document {
    fn eq(&self, other: &Self) -> bool {
        let mine = self.schemas.schemas();
        let theirs = other.schemas.schemas();
        self.state == other.state
            && self.schemas.limits() == other.schemas.limits()
            && mine.len() == theirs.len()
            && mine
                .iter()
                .zip(theirs)
                .all(|(a, b)| a == b && same_cost(a.cost(), b.cost()))
            && self.goals == other.goals
    }
}

impl Eq for Document {}

/// Two static costs are equal when their values are; a host-computed cost equals only the same
/// function.
fn same_cost(a: &ActionCost, b: &ActionCost) -> bool {
    match (a, b) {
        (ActionCost::Static(x), ActionCost::Static(y)) => x == y,
        (ActionCost::Computed(f), ActionCost::Computed(g)) => Arc::ptr_eq(f, g),
        _ => false,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use planter_planner::OperatorSchema;
    use planter_unification::{Fact, GroundFact};

    fn goal(functor: &str) -> Goal {
        Goal::of([Fact::new(functor, []).unwrap()])
    }

    fn named(name: &str, functor: &str) -> NamedGoal {
        NamedGoal::named(Symbol::new(name).unwrap(), goal(functor))
    }

    fn empty_schemas() -> SchemaSet {
        SchemaSet::create([]).unwrap()
    }

    #[test]
    fn one_anonymous_goal_is_allowed() {
        let document = Document::new(
            State::empty(),
            empty_schemas(),
            [NamedGoal::anonymous(goal("hasFirewood"))],
        )
        .unwrap();
        assert_eq!(document.goals().len(), 1);
        assert_eq!(document.goals()[0].name(), None);
    }

    #[test]
    fn an_anonymous_goal_among_several_is_rejected() {
        let error = Document::new(
            State::empty(),
            empty_schemas(),
            [
                named("warm", "hasFirewood"),
                NamedGoal::anonymous(goal("hasAxe")),
            ],
        )
        .unwrap_err();
        assert_eq!(error, DocumentError::UnnamedGoal { index: 1 });
    }

    #[test]
    fn a_repeated_goal_name_is_rejected() {
        let error = Document::new(
            State::empty(),
            empty_schemas(),
            [named("warm", "hasFirewood"), named("warm", "hasAxe")],
        )
        .unwrap_err();
        assert_eq!(
            error,
            DocumentError::DuplicateGoalName {
                index: 1,
                name: "warm".to_string()
            }
        );
    }

    #[test]
    fn documents_compare_structurally() {
        let build = |fact: &str| {
            Document::new(
                State::from_facts([GroundFact::new(fact, []).unwrap()]),
                SchemaSet::create([OperatorSchema::new(
                    "Wait",
                    [],
                    [],
                    [Fact::new("rested", []).unwrap()],
                    [],
                )
                .unwrap()])
                .unwrap(),
                [named("warm", "hasFirewood")],
            )
            .unwrap()
        };
        assert_eq!(build("axeAvailable"), build("axeAvailable"));
        assert_ne!(build("axeAvailable"), build("ready"));
    }

    #[test]
    fn a_lost_or_reordered_limit_makes_documents_unequal() {
        let build = |counts: &[u32]| {
            let limits = counts.iter().map(|count| {
                planter_planner::Limit::new(*count, [], [Fact::new("holding", []).unwrap()])
            });
            let schemas = SchemaSet::create_with_limits([], limits).unwrap();
            Document::new(State::empty(), schemas, []).unwrap()
        };
        assert_eq!(build(&[1, 2]), build(&[1, 2]));
        assert_ne!(build(&[1, 2]), build(&[1]));
        assert_ne!(build(&[1, 2]), build(&[2, 1]));
    }

    fn rest(cost: ActionCost) -> Document {
        let schema = OperatorSchema::new("Rest", [], [], [Fact::new("rested", []).unwrap()], [])
            .unwrap()
            .with_cost(cost);
        Document::new(State::empty(), SchemaSet::create([schema]).unwrap(), []).unwrap()
    }

    fn static_cost(value: f64) -> ActionCost {
        ActionCost::Static(planter_planner::Cost::new(value).unwrap())
    }

    #[test]
    fn two_documents_differing_only_in_one_static_cost_are_unequal() {
        assert_eq!(rest(static_cost(2.0)), rest(static_cost(2.0)));
        assert_ne!(rest(static_cost(2.0)), rest(static_cost(3.0)));
        // The schemas alone are equal: only the cost tells the documents apart.
        assert_eq!(
            rest(static_cost(2.0)).schemas().schemas(),
            rest(static_cost(3.0)).schemas().schemas()
        );
    }

    #[test]
    fn static_costs_compare_by_value_so_negative_zero_equals_zero() {
        assert_eq!(rest(static_cost(-0.0)), rest(static_cost(0.0)));
    }

    #[test]
    fn a_host_cost_equals_only_the_same_function() {
        let three =
            || ActionCost::Computed(Arc::new(|_, _| planter_planner::Cost::new(3.0).unwrap()));
        let compute = three();
        let hosted = rest(compute.clone());
        // A clone shares the function's allocation, so it is the same function.
        assert_eq!(hosted, rest(compute));
        assert_ne!(hosted, rest(three()));
        assert_ne!(hosted, rest(static_cost(3.0)));
    }
}

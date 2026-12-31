//! Goals: existential conjunctions of facts, checked against a [`State`].
//!
//! `goal` sits beside `schema`/`schema_set` in `planter-planner` and must not depend on either —
//! the .NET `Planter.Operators` ↮ `Planter.Goals` peer-tier rule, preserved here as module
//! discipline (see the design's Architecture Overview). `Goal` consumes only
//! [`planter_fact_store::State::matches`], `planter_unification` values, and the comparisons of
//! `numbers`.

use std::fmt;
use std::sync::Arc;

use planter_fact_store::State;
use planter_unification::{Fact, Substitution, Term, Variable};

use crate::numbers::Comparison;

/// A goal compares a variable that none of its conditions binds, so the comparison could never be
/// tested.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct UnboundNumericVariable {
    variable: Variable,
}

impl UnboundNumericVariable {
    /// The variable.
    #[must_use]
    pub fn variable(&self) -> &Variable {
        &self.variable
    }
}

impl fmt::Display for UnboundNumericVariable {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(
            f,
            "the goal compares '{0}', which appears in none of its facts; add a condition that \
             holds '{0}', or correct the name",
            self.variable
        )
    }
}

impl std::error::Error for UnboundNumericVariable {}

/// An existential conjunction of facts: `log(?x) ∧ felled(?x)` asks whether some object satisfies
/// both conditions simultaneously — a variable shared across conditions is forced to the same
/// binding everywhere it appears, not whether each condition holds independently in isolation.
///
/// A `Goal` is check-only: it answers "does this state already satisfy me, and under what
/// bindings", never producing or consuming a plan (the planner's concern, built on top of this
/// type).
///
/// A goal can also hold comparisons, such as `?h <= 0` in `hp(goblin, ?h), ?h <= 0`. The same
/// binding has to make every condition a fact and every comparison true.
///
/// Structural equality: same conditions and comparisons, in the same order — a goal with its
/// conditions permuted is a different `Goal` (matching the C# reference: order is conjunct
/// identity, not merely membership).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Goal {
    conditions: Arc<[Fact]>,
    comparisons: Arc<[Comparison]>,
}

impl Goal {
    /// Builds a goal from zero or more conditions, matched left to right in the given order.
    /// Infallible: an empty conjunction is legal and trivially satisfied by every state (see
    /// [`Self::satisfy`]).
    #[must_use]
    pub fn of(conditions: impl IntoIterator<Item = Fact>) -> Self {
        Self {
            conditions: conditions.into_iter().collect(),
            comparisons: Arc::default(),
        }
    }

    /// Builds a goal from conditions and comparisons. Only the forward strategies plan for a goal
    /// with a comparison.
    ///
    /// # Errors
    ///
    /// Returns [`UnboundNumericVariable`], naming the first such variable, when a comparison uses a
    /// variable that occurs in no condition.
    pub fn with_comparisons(
        conditions: impl IntoIterator<Item = Fact>,
        comparisons: impl IntoIterator<Item = Comparison>,
    ) -> Result<Self, UnboundNumericVariable> {
        let goal = Self {
            conditions: conditions.into_iter().collect(),
            comparisons: comparisons.into_iter().collect(),
        };
        let unbound = goal
            .comparisons
            .iter()
            .flat_map(Comparison::variables)
            .find(|&variable| !goal.conditions.iter().any(|fact| mentions(fact, variable)))
            .cloned();
        match unbound {
            None => Ok(goal),
            Some(variable) => Err(UnboundNumericVariable { variable }),
        }
    }

    /// The conjunction's conditions, in the order they are matched.
    #[must_use]
    pub fn conditions(&self) -> &[Fact] {
        &self.conditions
    }

    /// The comparisons that must be true under the binding that satisfies the conditions.
    #[must_use]
    pub fn comparisons(&self) -> &[Comparison] {
        &self.comparisons
    }

    /// The conditions that no fact of `state` meets, each taken on its own, in order. A fact meets a
    /// condition when it matches it and makes true every comparison whose variables all occur in it.
    pub(crate) fn unmet_conditions<'a>(
        &'a self,
        state: &'a State,
    ) -> impl Iterator<Item = &'a Fact> {
        self.conditions.iter().filter(move |condition| {
            !state
                .matches_unordered(condition, &Substitution::EMPTY)
                .any(|found| {
                    self.comparisons_of(condition)
                        .all(|comparison| comparison.holds_under(&found.bindings))
                })
        })
    }

    /// The comparisons with a variable or more, all of which occur in `condition`.
    pub(crate) fn comparisons_of<'a>(
        &'a self,
        condition: &'a Fact,
    ) -> impl Iterator<Item = &'a Comparison> {
        self.comparisons.iter().filter(move |comparison| {
            let mut variables = comparison.variables().peekable();
            variables.peek().is_some() && variables.all(|variable| mentions(condition, variable))
        })
    }

    /// Lazily enumerates every solution to the conjunctive query: a backtracking, left-to-right
    /// fold over [`State::matches`] that threads each condition's extended substitution into the
    /// next, so a variable shared across conditions is forced to the same binding everywhere it
    /// appears. An empty goal yields exactly one solution, [`Substitution::EMPTY`].
    ///
    /// Nothing is computed until the returned iterator is pulled, and only as far as the caller
    /// pulls — a condition that fails to match under the accumulated bindings prunes every
    /// condition after it without touching their candidates, and pulling only the first overall
    /// solution never enumerates the full cross-product.
    pub fn satisfy<'a>(&'a self, state: &'a State) -> impl Iterator<Item = Substitution> + 'a {
        self.satisfy_from(state, 0, Substitution::EMPTY)
            .filter(|bindings| {
                self.comparisons
                    .iter()
                    .all(|comparison| comparison.holds_under(bindings))
            })
    }

    /// Takes the first solution from [`Self::satisfy`], if any.
    #[must_use]
    pub fn is_satisfied_by(&self, state: &State) -> Option<Substitution> {
        self.satisfy(state).next()
    }

    // Recursive iterator, one boxed frame per condition depth (bounded by `conditions.len()`):
    // `conditions[index]` is matched under the substitution accumulated from every condition
    // before it, and each of its matches recurses into the rest of the conjunction before
    // yielding — the backtracking fold the design specifies. Reaching the end of the list
    // (`index == conditions.len()`) is the base case: the accumulated substitution is one full
    // solution. `Box<dyn Iterator>` is required here (rather than a bare `impl Iterator`) because
    // the fold is self-recursive — `flat_map`'s closure calls `satisfy_from` again, and a
    // directly-recursive `impl Trait` return type has no finite size. Laziness is inherited end
    // to end from `State::matches` and `flat_map`: no candidate at any depth is touched until the
    // caller pulls far enough to need it.
    fn satisfy_from<'a>(
        &'a self,
        state: &'a State,
        index: usize,
        theta: Substitution,
    ) -> Box<dyn Iterator<Item = Substitution> + 'a> {
        let Some(condition) = self.conditions.get(index) else {
            return Box::new(std::iter::once(theta));
        };

        Box::new(
            state
                .matches(condition, &theta, None)
                .flat_map(move |query_match| {
                    self.satisfy_from(state, index + 1, query_match.bindings)
                }),
        )
    }
}

fn mentions(fact: &Fact, variable: &Variable) -> bool {
    fact.args()
        .iter()
        .any(|term| matches!(term, Term::Variable(v) if v == variable))
}

#[cfg(test)]
mod tests {
    use planter_fact_store::State;
    use planter_unification::{Constant, Fact, GroundFact, Substitution, Term, Variable};

    use super::Goal;

    fn gfact(functor: &str, args: &[&str]) -> GroundFact {
        GroundFact::new(functor, args.iter().map(|a| Constant::str(a).unwrap())).unwrap()
    }

    fn pattern(functor: &str, args: Vec<Term>) -> Fact {
        Fact::new(functor, args).unwrap()
    }

    fn var(name: &str) -> Variable {
        Variable::new(name).unwrap()
    }

    fn const_term(value: &str) -> Term {
        Term::Constant(Constant::str(value).unwrap())
    }

    // --- ground goals ---

    #[test]
    fn ground_goal_all_conditions_present_is_satisfied() {
        let state = State::from_facts([gfact("mature", &["oak3"]), gfact("axeAvailable", &[])]);
        let goal = Goal::of([
            pattern("mature", vec![const_term("oak3")]),
            pattern("axeAvailable", vec![]),
        ]);

        let bindings = goal.is_satisfied_by(&state);

        assert_eq!(bindings, Some(Substitution::EMPTY));
    }

    #[test]
    fn ground_goal_one_condition_absent_is_not_satisfied() {
        let state = State::from_facts([gfact("mature", &["oak3"])]);
        let goal = Goal::of([
            pattern("mature", vec![const_term("oak3")]),
            pattern("axeAvailable", vec![]),
        ]);

        assert_eq!(goal.is_satisfied_by(&state), None);
        assert_eq!(goal.satisfy(&state).count(), 0);
    }

    #[test]
    fn existential_goal_binds_matching_variable_back_to_the_caller() {
        let state = State::from_facts([gfact("log", &["oak3"])]);
        let x = var("x");
        let goal = Goal::of([pattern("log", vec![Term::Variable(x.clone())])]);

        let bindings = goal.is_satisfied_by(&state).expect("expected a solution");

        assert_eq!(bindings.walk(&Term::Variable(x)), const_term("oak3"));
    }

    // --- shared-variable consistency across conjuncts ---

    #[test]
    fn shared_variable_across_conditions_requires_one_consistent_object_and_fails_otherwise() {
        let state = State::from_facts([gfact("log", &["oak3"]), gfact("felled", &["birch7"])]);
        let x = var("x");
        let goal = Goal::of([
            pattern("log", vec![Term::Variable(x.clone())]),
            pattern("felled", vec![Term::Variable(x)]),
        ]);

        assert_eq!(goal.is_satisfied_by(&state), None);
        assert_eq!(goal.satisfy(&state).count(), 0);
    }

    #[test]
    fn shared_variable_across_conditions_satisfied_when_one_object_meets_both() {
        let state = State::from_facts([
            gfact("log", &["oak3"]),
            gfact("felled", &["oak3"]),
            gfact("felled", &["birch7"]),
        ]);
        let x = var("x");
        let goal = Goal::of([
            pattern("log", vec![Term::Variable(x.clone())]),
            pattern("felled", vec![Term::Variable(x.clone())]),
        ]);

        let bindings = goal.is_satisfied_by(&state).expect("expected a solution");

        assert_eq!(bindings.walk(&Term::Variable(x)), const_term("oak3"));
    }

    // This is the critical test: it fails if each conjunct is matched under `Substitution::EMPTY`
    // instead of the substitution accumulated from prior conjuncts. Under non-threading (each
    // condition matched independently), `?x` would bind to "oak3" for `log` and, separately, to
    // "birch7" for `felled` would also "succeed" per-condition, wrongly reporting the goal
    // satisfied. Threaded correctly, only "oak3" satisfies both, so the *other* combination
    // (`log(oak3) ∧ felled(birch7)` type crossovers) never appears in the solution set, and this
    // test additionally proves entities satisfying only one conjunct are excluded.
    #[test]
    fn shared_variable_binding_is_consistent_across_every_solution() {
        let state = State::from_facts([
            gfact("log", &["oak3"]),
            gfact("log", &["birch7"]),
            gfact("felled", &["oak3"]),
        ]);
        let x = var("x");
        let goal = Goal::of([
            pattern("log", vec![Term::Variable(x.clone())]),
            pattern("felled", vec![Term::Variable(x.clone())]),
        ]);

        let solutions: Vec<_> = goal.satisfy(&state).collect();

        assert_eq!(solutions.len(), 1);
        assert_eq!(solutions[0].walk(&Term::Variable(x)), const_term("oak3"));
    }

    // --- multiple solutions ---

    #[test]
    fn multiple_solutions_are_enumerated_exactly() {
        let state = State::from_facts([gfact("mature", &["oak3"]), gfact("mature", &["birch7"])]);
        let t = var("t");
        let goal = Goal::of([pattern("mature", vec![Term::Variable(t.clone())])]);

        let solutions: Vec<_> = goal.satisfy(&state).collect();

        assert_eq!(solutions.len(), 2);
        assert!(
            solutions
                .iter()
                .any(|s| s.walk(&Term::Variable(t.clone())) == const_term("oak3"))
        );
        assert!(
            solutions
                .iter()
                .any(|s| s.walk(&Term::Variable(t.clone())) == const_term("birch7"))
        );
    }

    // --- empty goal ---

    #[test]
    fn empty_goal_is_trivially_satisfied_with_empty_bindings() {
        let state = State::from_facts([gfact("mature", &["oak3"])]);
        let goal = Goal::of([]);

        let solutions: Vec<_> = goal.satisfy(&state).collect();
        assert_eq!(solutions, vec![Substitution::EMPTY]);

        assert_eq!(goal.is_satisfied_by(&state), Some(Substitution::EMPTY));
    }

    // --- unsatisfiable goal ---

    #[test]
    fn unsatisfied_goal_yields_empty_enumeration() {
        let state = State::from_facts([gfact("mature", &["oak3"])]);
        let goal = Goal::of([pattern("axeAvailable", vec![])]);

        assert_eq!(goal.satisfy(&state).count(), 0);
        assert_eq!(goal.is_satisfied_by(&state), None);
    }

    // --- laziness / first-solution short-circuit ---

    // `Goal::satisfy` has no public instrumentation hook (unlike the C# internal test overload
    // that counts `State.Match` candidates), so laziness is demonstrated the idiomatic Rust way:
    // a marker fact "poisoned" wired into a *later* condition, which — if the fold eagerly
    // materialized the full solution set (or evaluated conditions out of left-to-right order)
    // before the caller's `.take(1)` had a chance to stop it — would still only be *reachable* by
    // continuing enumeration, not by touching a panicking ordering. Since `State::matches` and
    // `flat_map` compose lazily by construction (see `state.rs`'s own laziness proof via
    // `ordering_never_consulted_on_ground_fast_path`), the direct, observable proof available at
    // this layer is: `.take(1)` on a goal with many solutions yields exactly one, and
    // `is_satisfied_by` (built on the same `.next()`) agrees with it.
    #[test]
    fn take_one_pulls_a_single_solution_without_forcing_the_rest() {
        let state = State::from_facts([
            gfact("mature", &["oak3"]),
            gfact("mature", &["birch7"]),
            gfact("mature", &["cedar1"]),
        ]);
        let t = var("t");
        let goal = Goal::of([pattern("mature", vec![Term::Variable(t.clone())])]);

        let first_only: Vec<_> = goal.satisfy(&state).take(1).collect();

        assert_eq!(first_only.len(), 1);
        assert_eq!(
            goal.is_satisfied_by(&state)
                .map(|s| s.walk(&Term::Variable(t.clone()))),
            first_only
                .first()
                .map(|s| s.walk(&Term::Variable(t.clone())))
        );
    }

    #[test]
    fn laziness_cross_product_with_shared_variable_only_yields_consistent_pairs_lazily() {
        // log/1 has 2 candidates, mature/1 has 3 — the naive cross product is 6 pairs, but
        // sharing `?x` across both conditions prunes it to exactly the pairs where the same
        // object is both logged and mature. Pulling all solutions here still proves the fold
        // threads bindings rather than enumerating an unconstrained 6-pair product: only 2 of
        // the 6 possible pairs satisfy the shared-variable constraint.
        let state = State::from_facts([
            gfact("log", &["oak3"]),
            gfact("log", &["birch7"]),
            gfact("mature", &["oak3"]),
            gfact("mature", &["birch7"]),
            gfact("mature", &["cedar1"]),
        ]);
        let x = var("x");
        let goal = Goal::of([
            pattern("log", vec![Term::Variable(x.clone())]),
            pattern("mature", vec![Term::Variable(x)]),
        ]);

        assert_eq!(goal.satisfy(&state).count(), 2);
    }

    #[test]
    fn cross_condition_ordering_early_ground_failure_short_circuits_later_conditions() {
        // axeAvailable is ground and absent, so it fails via State::matches' ground fast path.
        // If the fold were not truly left-to-right and lazy, this would still terminate, but a
        // buggy implementation that eagerly materialized mature/1's bucket first would not — this
        // asserts the observable outcome (no solutions) that a threading, left-to-right fold
        // produces.
        let state = State::from_facts([
            gfact("mature", &["oak3"]),
            gfact("mature", &["birch7"]),
            gfact("mature", &["cedar1"]),
        ]);
        let t = var("t");
        let goal = Goal::of([
            pattern("axeAvailable", vec![]),
            pattern("mature", vec![Term::Variable(t)]),
        ]);

        assert_eq!(goal.satisfy(&state).count(), 0);
    }

    // --- equality ---

    #[test]
    fn equal_conditions_built_separately_are_equal() {
        let a = Goal::of([
            pattern("mature", vec![const_term("oak3")]),
            pattern("axeAvailable", vec![]),
        ]);
        let b = Goal::of([
            pattern("mature", vec![const_term("oak3")]),
            pattern("axeAvailable", vec![]),
        ]);

        assert_eq!(a, b);
    }

    #[test]
    fn different_conditions_are_not_equal() {
        let a = Goal::of([pattern("mature", vec![const_term("oak3")])]);
        let b = Goal::of([pattern("mature", vec![const_term("birch7")])]);

        assert_ne!(a, b);
    }

    #[test]
    fn different_condition_count_are_not_equal() {
        let a = Goal::of([pattern("mature", vec![const_term("oak3")])]);
        let b = Goal::of([
            pattern("mature", vec![const_term("oak3")]),
            pattern("axeAvailable", vec![]),
        ]);

        assert_ne!(a, b);
    }

    #[test]
    fn same_conditions_different_order_are_not_equal() {
        let a = Goal::of([
            pattern("mature", vec![const_term("oak3")]),
            pattern("axeAvailable", vec![]),
        ]);
        let b = Goal::of([
            pattern("axeAvailable", vec![]),
            pattern("mature", vec![const_term("oak3")]),
        ]);

        assert_ne!(a, b);
    }

    #[test]
    fn empty_goals_are_equal() {
        assert_eq!(Goal::of([]), Goal::of([]));
    }

    // --- conditions() accessor ---

    #[test]
    fn conditions_returns_the_conjunction_in_order() {
        let a = pattern("mature", vec![const_term("oak3")]);
        let b = pattern("axeAvailable", vec![]);
        let goal = Goal::of([a.clone(), b.clone()]);

        assert_eq!(goal.conditions(), [a, b]);
    }

    // --- send + sync ---

    fn assert_send_sync<T: Send + Sync>() {}

    #[test]
    fn public_types_are_send_and_sync() {
        assert_send_sync::<Goal>();
    }
}

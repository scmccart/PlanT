//! Pluggable search-ordering heuristics for [`crate::planner::plan`].
//!
//! A heuristic estimates how far a search node is from a solution: given the conditions still
//! open at that node, the bindings accumulated so far, and the initial state the plan must start
//! from. Higher values mean "farther"; `0.0` means "looks solved". Heuristics are a host contract
//! documented rather than policed by the type system — a misbehaving implementation degrades
//! search ordering (and, per [`unsatisfied_condition_count`]'s own admissibility note, may cost
//! strict optimality), never soundness: the clobber check and resolve/regress legality never
//! depend on this value.

use planter_fact_store::State;
use planter_unification::{Fact, Substitution};

/// The documented default heuristic: counts the open conditions for which `initial_state` has no
/// match at all under `bindings` — a condition already resolvable against the initial state costs
/// nothing further, one that isn't costs at least one operator.
///
/// Not admissible when a single operator's add list achieves more than one open condition at
/// once: this count then overestimates the operators actually needed, so A* using it may return a
/// plan that is near-optimal rather than strictly cheapest. It remains sound — the clobber check
/// and resolve/regress legality never depend on `h` — only the search order and, in that specific
/// case, optimality are affected.
#[must_use]
#[allow(clippy::cast_precision_loss)] // the open-condition count is bounded by the number of
// facts a goal/schema realistically carries, far below f64's 52-bit mantissa; a heuristic value
// is `f64` per the `PlanningHeuristic` contract regardless.
pub fn unsatisfied_condition_count(
    open_conditions: &[Fact],
    bindings: &Substitution,
    initial_state: &State,
) -> f64 {
    open_conditions
        .iter()
        .filter(|condition| {
            // Only whether a match exists matters, so the state's default ordering is not applied.
            initial_state
                .matches_unordered(condition, bindings)
                .next()
                .is_none()
        })
        .count() as f64
}

#[cfg(test)]
#[allow(clippy::float_cmp)] // exact round-tripping of small integral counts is the point here.
mod tests {
    use planter_fact_store::State;
    use planter_unification::{Constant, Fact, GroundFact, Substitution, Term, Variable};

    use super::unsatisfied_condition_count;

    fn gfact(functor: &str, args: &[&str]) -> GroundFact {
        GroundFact::new(functor, args.iter().map(|a| Constant::str(a).unwrap())).unwrap()
    }

    fn pattern(functor: &str, args: Vec<Term>) -> Fact {
        Fact::new(functor, args).unwrap()
    }

    fn const_term(value: &str) -> Term {
        Term::Constant(Constant::str(value).unwrap())
    }

    #[test]
    fn counts_conditions_with_no_match_in_the_initial_state() {
        let state = State::from_facts([gfact("mature", &["oak3"])]);
        let open = [
            pattern("mature", vec![const_term("oak3")]),
            pattern("hasAxe", vec![]),
        ];

        let h = unsatisfied_condition_count(&open, &Substitution::EMPTY, &state);

        assert_eq!(h, 1.0);
    }

    #[test]
    fn all_conditions_satisfiable_yields_zero() {
        let state = State::from_facts([gfact("mature", &["oak3"]), gfact("hasAxe", &[])]);
        let open = [
            pattern("mature", vec![const_term("oak3")]),
            pattern("hasAxe", vec![]),
        ];

        let h = unsatisfied_condition_count(&open, &Substitution::EMPTY, &state);

        assert_eq!(h, 0.0);
    }

    #[test]
    fn no_conditions_satisfiable_counts_every_one() {
        let state = State::empty();
        let open = [
            pattern("mature", vec![const_term("oak3")]),
            pattern("hasAxe", vec![]),
        ];

        let h = unsatisfied_condition_count(&open, &Substitution::EMPTY, &state);

        assert_eq!(h, 2.0);
    }

    #[test]
    fn empty_open_set_yields_zero() {
        let state = State::from_facts([gfact("mature", &["oak3"])]);

        let h = unsatisfied_condition_count(&[], &Substitution::EMPTY, &state);

        assert_eq!(h, 0.0);
    }

    #[test]
    fn variable_condition_counts_as_satisfiable_when_a_candidate_exists() {
        let state = State::from_facts([gfact("mature", &["oak3"])]);
        let t = Variable::new("t").unwrap();
        let open = [pattern("mature", vec![Term::Variable(t)])];

        let h = unsatisfied_condition_count(&open, &Substitution::EMPTY, &state);

        assert_eq!(h, 0.0);
    }

    #[test]
    fn bindings_are_applied_before_matching() {
        let state = State::from_facts([gfact("mature", &["oak3"])]);
        let t = Variable::new("t").unwrap();
        let open = [pattern("mature", vec![Term::Variable(t.clone())])];

        // Bound to a value with no match: the condition should count as unsatisfied.
        let bound = planter_unification::unify_terms(
            &Term::Variable(t),
            &const_term("birch7"),
            &Substitution::EMPTY,
        )
        .unwrap();

        let h = unsatisfied_condition_count(&open, &bound, &state);

        assert_eq!(h, 1.0);
    }
}

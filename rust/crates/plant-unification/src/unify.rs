//! The most-general-unifier (MGU) computation: Robinson's algorithm minus the occurs check.
//!
//! Facts are flat (see `docs/designs/planner.md`), so the classic occurs check can never
//! trigger — a variable can never occur inside one of its own candidate bindings, because
//! [`Term`] never nests. Omitting it is a safe simplification, not a shortcut; see
//! `docs/reference/unification.md` § Practical Considerations.
//!
//! `None` is a definite, ordinary failure — "these two terms/facts do not unify" — never a
//! signal of a programming error, so neither function ever panics on caller-reachable input.

use crate::fact::Fact;
use crate::substitution::Substitution;
use crate::term::Term;

/// Unifies two terms under the incoming substitution `theta`, returning the extended
/// substitution on success or `None` on definite failure.
///
/// Both sides are walked through `theta` first, so a binding already present in `theta`
/// constrains this call exactly as if it had been made earlier in the same threaded chain
/// (`docs/reference/unification.md`'s "Extension respected" property). Binding only ever
/// targets an already-walked (unbound) variable, which is what keeps every substitution this
/// function produces cycle-free.
#[must_use]
pub fn unify_terms(a: &Term, b: &Term, theta: &Substitution) -> Option<Substitution> {
    let walked_a = theta.walk(a);
    let walked_b = theta.walk(b);

    match (&walked_a, &walked_b) {
        (Term::Variable(var_a), Term::Variable(var_b)) if var_a == var_b => {
            // Same unbound variable on both sides: already identical, no new binding needed.
            // This is what lets `?x` vs `?y` then `?y` vs `?x` terminate without a cycle.
            Some(theta.clone())
        }
        (Term::Variable(var_a), _) => Some(theta.bind(var_a.clone(), walked_b)),
        (_, Term::Variable(var_b)) => Some(theta.bind(var_b.clone(), walked_a)),
        (Term::Constant(const_a), Term::Constant(const_b)) => {
            if const_a == const_b {
                Some(theta.clone())
            } else {
                None
            }
        }
    }
}

/// Unifies two facts under the incoming substitution `theta`.
///
/// Facts must share the same functor and arity — checked before any argument is inspected —
/// then argument pairs are unified left to right, each pair under the substitution accumulated
/// so far. That threading is what makes `at(?x, ?x)` fail against `at(axe1, shed)`: the first
/// pair binds `?x ↦ axe1`, and the second pair unifies the walked `?x` (now `axe1`) against
/// `shed`.
#[must_use]
pub fn unify_facts(a: &Fact, b: &Fact, theta: &Substitution) -> Option<Substitution> {
    if a.functor() != b.functor() || a.arity() != b.arity() {
        return None;
    }

    let mut current = theta.clone();
    for (arg_a, arg_b) in a.args().iter().zip(b.args().iter()) {
        current = unify_terms(arg_a, arg_b, &current)?;
    }
    Some(current)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::term::{Constant, Variable};

    fn var(name: &str) -> Variable {
        Variable::new(name).unwrap()
    }

    fn var_term(name: &str) -> Term {
        Term::Variable(var(name))
    }

    fn const_term(value: &str) -> Term {
        Term::Constant(Constant::str(value).unwrap())
    }

    /// Unifies two terms and, on success, asserts the MGU post-condition
    /// (`theta'.apply(a) == theta'.apply(b)`) before handing the result back.
    fn unify_terms_checked(a: &Term, b: &Term, theta: &Substitution) -> Option<Substitution> {
        let result = unify_terms(a, b, theta);
        if let Some(resolved) = &result {
            assert_eq!(
                resolved.apply_term(a),
                resolved.apply_term(b),
                "MGU post-condition violated unifying {a} and {b}"
            );
        }
        result
    }

    /// Unifies two facts and, on success, asserts the MGU post-condition over both facts as a
    /// whole (`theta'.apply_fact(a) == theta'.apply_fact(b)`).
    fn unify_facts_checked(a: &Fact, b: &Fact, theta: &Substitution) -> Option<Substitution> {
        let result = unify_facts(a, b, theta);
        if let Some(resolved) = &result {
            assert_eq!(
                resolved.apply_fact(a),
                resolved.apply_fact(b),
                "MGU post-condition violated unifying {a} and {b}"
            );
        }
        result
    }

    // --- Worked examples: docs/reference/unification.md § Worked Examples, term rows ---
    // The `?x` vs `f(?x)` occurs-check row is inapplicable: a `Fact` can never appear as a
    // `Term` argument in this model (`Fact` is not a `Term`), so the situation it guards
    // against is unrepresentable.

    #[test]
    fn worked_example_identical_constants_succeed_with_no_bindings() {
        let oak3 = const_term("oak3");
        let result = unify_terms_checked(&oak3, &oak3, &Substitution::EMPTY).unwrap();
        assert_eq!(result, Substitution::EMPTY);
    }

    #[test]
    fn negative_zero_and_positive_zero_double_constants_unify_with_no_binding() {
        let negative_zero = Term::Constant(Constant::double(-0.0).unwrap());
        let positive_zero = Term::Constant(Constant::double(0.0).unwrap());
        let result =
            unify_terms_checked(&negative_zero, &positive_zero, &Substitution::EMPTY).unwrap();
        assert_eq!(result, Substitution::EMPTY);
    }

    #[test]
    fn worked_example_distinct_constants_fail() {
        let result = unify_terms_checked(
            &const_term("oak3"),
            &const_term("birch7"),
            &Substitution::EMPTY,
        );
        assert_eq!(result, None);
    }

    #[test]
    fn worked_example_variable_against_constant_binds_the_variable() {
        let tree = var_term("tree");
        let oak3 = const_term("oak3");

        let result = unify_terms_checked(&tree, &oak3, &Substitution::EMPTY).unwrap();

        assert_eq!(result, Substitution::EMPTY.bind(var("tree"), oak3));
    }

    #[test]
    fn worked_example_two_variables_bind_variable_to_variable() {
        let x = var_term("x");
        let y = var_term("y");

        let result = unify_terms_checked(&x, &y, &Substitution::EMPTY).unwrap();

        assert_eq!(result, Substitution::EMPTY.bind(var("x"), y));
    }

    // --- Worked examples: docs/reference/unification.md § Worked Examples, fact rows ---

    #[test]
    fn worked_example_mature_tree_unifies_with_ground_fact() {
        let a = Fact::new("mature", [var_term("tree")]).unwrap();
        let b = Fact::new("mature", [const_term("oak3")]).unwrap();

        let result = unify_facts_checked(&a, &b, &Substitution::EMPTY).unwrap();

        assert_eq!(
            result,
            Substitution::EMPTY.bind(var("tree"), const_term("oak3"))
        );
    }

    #[test]
    fn worked_example_mismatched_functors_fail() {
        let a = Fact::new("mature", [var_term("tree")]).unwrap();
        let b = Fact::new("sapling", [const_term("oak3")]).unwrap();

        assert_eq!(unify_facts_checked(&a, &b, &Substitution::EMPTY), None);
    }

    #[test]
    fn worked_example_at_x_x_against_distinct_constants_fails() {
        let a = Fact::new("at", [var_term("x"), var_term("x")]).unwrap();
        let b = Fact::new("at", [const_term("axe1"), const_term("shed")]).unwrap();

        assert_eq!(unify_facts_checked(&a, &b, &Substitution::EMPTY), None);
    }

    #[test]
    fn worked_example_holds_who_item_binds_both_variables() {
        let a = Fact::new("holds", [var_term("who"), var_term("item")]).unwrap();
        let b = Fact::new("holds", [const_term("agent"), const_term("axe1")]).unwrap();

        let result = unify_facts_checked(&a, &b, &Substitution::EMPTY).unwrap();

        assert_eq!(
            result,
            Substitution::EMPTY
                .bind(var("who"), const_term("agent"))
                .bind(var("item"), const_term("axe1"))
        );
    }

    // --- Silent-wrong-answer suite: docs/reference/unification.md § Practical Considerations ---
    // One named test per failure mode.

    #[test]
    fn substitution_threading_at_x_x_against_distinct_constants_fails() {
        // at(?x, ?x) vs at(axe1, shed): binding ?x to axe1 on the first argument must be
        // respected (not silently dropped) when the second argument pair is unified.
        let a = Fact::new("at", [var_term("x"), var_term("x")]).unwrap();
        let b = Fact::new("at", [const_term("axe1"), const_term("shed")]).unwrap();

        let result = unify_facts_checked(&a, &b, &Substitution::EMPTY);

        assert_eq!(result, None);
    }

    #[test]
    fn substitution_threading_at_x_x_against_same_constant_succeeds_with_single_binding() {
        let a = Fact::new("at", [var_term("x"), var_term("x")]).unwrap();
        let b = Fact::new("at", [const_term("axe1"), const_term("axe1")]).unwrap();

        let result = unify_facts_checked(&a, &b, &Substitution::EMPTY).unwrap();

        assert_eq!(
            result,
            Substitution::EMPTY.bind(var("x"), const_term("axe1"))
        );
    }

    #[test]
    fn over_commitment_variable_against_variable_binds_var_to_var_not_to_a_ground_constant() {
        // p(?x, ?y) vs p(?y, ?z): the MGU binds var-to-var ({?x ↦ ?y, ?y ↦ ?z}); a unifier
        // that instead committed everything to a fresh ground constant would still be a valid
        // unifier, but not the most general one, and would silently forbid plans that only the
        // more general form permits.
        let a = Fact::new("p", [var_term("x"), var_term("y")]).unwrap();
        let b = Fact::new("p", [var_term("y"), var_term("z")]).unwrap();

        let result = unify_facts_checked(&a, &b, &Substitution::EMPTY).unwrap();

        assert_eq!(
            result,
            Substitution::EMPTY
                .bind(var("x"), var_term("y"))
                .bind(var("y"), var_term("z"))
        );
        assert_eq!(result.get(&var("x")), Some(&var_term("y")));
        assert!(matches!(result.get(&var("x")), Some(Term::Variable(_))));
    }

    #[test]
    fn chains_are_walked_to_their_end_before_comparison() {
        // {?x ↦ ?y, ?y ↦ oak3}: unifying ?x against oak3 must walk through ?y to reach oak3,
        // not compare ?x's one-hop binding (?y) against oak3 directly.
        let x = var("x");
        let y = var("y");
        let oak3 = const_term("oak3");
        let incoming = Substitution::EMPTY
            .bind(x.clone(), var_term("y"))
            .bind(y, oak3.clone());

        let result = unify_terms_checked(&Term::Variable(x), &oak3, &incoming).unwrap();

        assert_eq!(result, incoming);
    }

    #[test]
    fn chains_are_walked_to_their_end_and_a_mismatch_at_the_end_still_fails() {
        let x = var("x");
        let y = var("y");
        let incoming = Substitution::EMPTY
            .bind(x.clone(), var_term("y"))
            .bind(y, const_term("oak3"));

        let result = unify_terms_checked(&Term::Variable(x), &const_term("birch7"), &incoming);

        assert_eq!(result, None);
    }

    #[test]
    fn extension_respected_incoming_binding_is_not_overridden_or_ignored() {
        // mature(?tree) vs mature(birch7) under {?tree ↦ oak3}: the walked ?tree is oak3, which
        // does not match birch7 — the incoming binding must not be silently overridden or
        // ignored to force a match.
        let tree = var("tree");
        let incoming = Substitution::EMPTY.bind(tree.clone(), const_term("oak3"));
        let a = Fact::new("mature", [Term::Variable(tree)]).unwrap();
        let b = Fact::new("mature", [const_term("birch7")]).unwrap();

        let result = unify_facts_checked(&a, &b, &incoming);

        assert_eq!(result, None);
        assert_eq!(incoming.len(), 1);
    }

    #[test]
    fn extension_respected_unification_extends_incoming_substitution_without_mutating_it() {
        let tree = var("tree");
        let incoming = Substitution::EMPTY.bind(tree.clone(), const_term("oak3"));
        let a = Fact::new("holds", [var_term("who"), Term::Variable(tree.clone())]).unwrap();
        let b = Fact::new("holds", [const_term("agent"), const_term("oak3")]).unwrap();

        let result = unify_facts_checked(&a, &b, &incoming).unwrap();

        assert_eq!(
            result,
            Substitution::EMPTY
                .bind(tree, const_term("oak3"))
                .bind(var("who"), const_term("agent"))
        );
        // The caller's substitution is untouched: it still has exactly its original binding.
        assert_eq!(incoming.len(), 1);
        assert_eq!(incoming.get(&var("who")), None);
    }

    #[test]
    fn var_var_cycle_terminates_when_unified_in_both_orders() {
        // ?x vs ?y, then ?y vs ?x under the result: must terminate and must not introduce a
        // cycle (?x ↦ ?y ↦ ?x) that would make `walk` loop forever.
        let x = var("x");
        let y = var("y");

        let after_first = unify_terms_checked(
            &Term::Variable(x.clone()),
            &Term::Variable(y.clone()),
            &Substitution::EMPTY,
        )
        .unwrap();
        let after_second = unify_terms_checked(
            &Term::Variable(y.clone()),
            &Term::Variable(x.clone()),
            &after_first,
        )
        .unwrap();

        assert_eq!(after_first, after_second);
        assert_eq!(after_second.len(), 1);
        // Walkable: both sides dereference to the same term, no infinite chain.
        assert_eq!(
            after_second.walk(&Term::Variable(x)),
            after_second.walk(&Term::Variable(y))
        );
    }

    // --- Additional failure cases mirroring the .NET reference suite ---

    #[test]
    fn facts_with_different_arity_fail() {
        let a = Fact::new("at", [const_term("agent")]).unwrap();
        let b = Fact::new("at", [const_term("agent"), const_term("camp")]).unwrap();

        assert_eq!(unify_facts_checked(&a, &b, &Substitution::EMPTY), None);
    }

    #[test]
    fn cross_type_constants_never_unify() {
        assert_eq!(
            unify_terms_checked(
                &Term::Constant(Constant::from(1_i64)),
                &Term::Constant(Constant::double(1.0).unwrap()),
                &Substitution::EMPTY
            ),
            None
        );
        assert_eq!(
            unify_terms_checked(
                &Term::Constant(Constant::from(1_i64)),
                &Term::Constant(Constant::str("1").unwrap()),
                &Substitution::EMPTY
            ),
            None
        );
        assert_eq!(
            unify_terms_checked(
                &Term::Constant(Constant::double(1.0).unwrap()),
                &Term::Constant(Constant::str("1").unwrap()),
                &Substitution::EMPTY
            ),
            None
        );
    }

    #[test]
    fn identical_ground_facts_succeed_with_no_new_bindings() {
        let a = Fact::new("mature", [const_term("oak3")]).unwrap();
        let b = Fact::new("mature", [const_term("oak3")]).unwrap();

        let result = unify_facts_checked(&a, &b, &Substitution::EMPTY).unwrap();

        assert_eq!(result, Substitution::EMPTY);
    }
}

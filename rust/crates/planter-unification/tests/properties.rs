//! Property-based tests over the unifier's public API: mgu idempotence, apply-mgu-equalizes,
//! unify symmetry up to renaming, most-generality (completeness + minimality) probes, and
//! `shares_chain_with`'s no-new-binding invariant.
//!
//! These are integration tests (outside `src/`) because `Substitution::bind` is `pub(crate)`:
//! substitutions here are built exclusively through `unify_terms`/`unify_facts`, exactly as any
//! other crate consumer must.
//!
//! Each property is exercised over at least two generation strategies: a ground-heavy strategy
//! (mostly constants, few variables) and a variable-heavy/adversarial strategy (mostly variables,
//! drawn from a small alphabet that deliberately produces shared variables across both sides of
//! a pair).

use std::collections::HashSet;

use planter_unification::{Constant, Fact, Substitution, Term, Variable, unify_facts, unify_terms};
use proptest::prelude::*;

// --- small alphabets -------------------------------------------------------------------------
// Small alphabets (2-4 functors/constants/variable names) maximize collisions: the whole point
// of a "shared-variable" or "same-functor" adversarial case is that the generator is likely to
// produce one without the test having to force it.

fn small_functor() -> impl Strategy<Value = &'static str> {
    prop::sample::select(vec!["f", "g", "h"])
}

fn small_constant() -> impl Strategy<Value = Constant> {
    prop_oneof![
        Just(Constant::str("a").unwrap()),
        Just(Constant::str("b").unwrap()),
        Just(Constant::from(1_i64)),
        Just(Constant::from(2_i64)),
    ]
}

fn small_variable() -> impl Strategy<Value = Variable> {
    prop::sample::select(vec!["x", "y", "z"]).prop_map(|name| Variable::new(name).unwrap())
}

/// Ground-heavy term: mostly constants, occasionally a variable from the small alphabet.
fn ground_heavy_term() -> BoxedStrategy<Term> {
    prop_oneof![
        8 => small_constant().prop_map(Term::Constant),
        2 => small_variable().prop_map(Term::Variable),
    ]
    .boxed()
}

/// Variable-heavy/adversarial term: mostly variables (so both sides of a pair are likely to
/// reuse the same variable name from the 3-symbol alphabet), occasionally a constant.
fn variable_heavy_term() -> BoxedStrategy<Term> {
    prop_oneof![
        2 => small_constant().prop_map(Term::Constant),
        8 => small_variable().prop_map(Term::Variable),
    ]
    .boxed()
}

/// A pair of facts sharing a functor and arity (drawn from the same small pools), with argument
/// terms drawn independently from `term_strategy`. Sharing functor/arity keeps the hit rate for
/// successful unification high enough that the properties below get exercised on real MGUs, not
/// just on immediate arity/functor mismatches.
fn fact_pair_strategy(term_strategy: BoxedStrategy<Term>) -> impl Strategy<Value = (Fact, Fact)> {
    (
        small_functor(),
        1..=3_usize,
        prop::collection::vec(term_strategy.clone(), 3),
        prop::collection::vec(term_strategy, 3),
    )
        .prop_map(|(functor, arity, args_a, args_b)| {
            let a = Fact::new(functor, args_a.into_iter().take(arity)).unwrap();
            let b = Fact::new(functor, args_b.into_iter().take(arity)).unwrap();
            (a, b)
        })
}

fn vars_in(fact: &Fact) -> HashSet<Variable> {
    fact.args()
        .iter()
        .filter_map(|arg| match arg {
            Term::Variable(v) => Some(v.clone()),
            Term::Constant(_) => None,
        })
        .collect()
}

// --- Property 1: MGU idempotence — sigma(sigma(t)) == sigma(t) --------------------------------

fn idempotence_holds(a: &Fact, b: &Fact) {
    if let Some(sigma) = unify_facts(a, b, &planter_unification::Substitution::EMPTY) {
        for term in a.args().iter().chain(b.args().iter()) {
            let once = sigma.apply_term(term);
            let twice = sigma.apply_term(&once);
            assert_eq!(twice, once, "sigma(sigma(t)) != sigma(t) for t = {term}");
        }
    }
}

proptest! {
    #[test]
    fn mgu_idempotent_ground_heavy(pair in fact_pair_strategy(ground_heavy_term())) {
        idempotence_holds(&pair.0, &pair.1);
    }

    #[test]
    fn mgu_idempotent_variable_heavy(pair in fact_pair_strategy(variable_heavy_term())) {
        idempotence_holds(&pair.0, &pair.1);
    }
}

// --- Property 2: apply-mgu-equalizes — sigma(a) == sigma(b) ------------------------------------

fn apply_mgu_equalizes_holds(a: &Fact, b: &Fact) {
    if let Some(sigma) = unify_facts(a, b, &planter_unification::Substitution::EMPTY) {
        assert_eq!(
            sigma.apply_fact(a),
            sigma.apply_fact(b),
            "successful unification of {a} and {b} did not equalize under its own MGU"
        );
    }
}

proptest! {
    #[test]
    fn apply_mgu_equalizes_ground_heavy(pair in fact_pair_strategy(ground_heavy_term())) {
        apply_mgu_equalizes_holds(&pair.0, &pair.1);
    }

    #[test]
    fn apply_mgu_equalizes_variable_heavy(pair in fact_pair_strategy(variable_heavy_term())) {
        apply_mgu_equalizes_holds(&pair.0, &pair.1);
    }
}

// --- Property 3: unify symmetry up to renaming -------------------------------------------------

fn symmetry_holds(a: &Fact, b: &Fact) {
    let empty = planter_unification::Substitution::EMPTY;
    let forward = unify_facts(a, b, &empty);
    let backward = unify_facts(b, a, &empty);

    // unify(a, b) succeeds iff unify(b, a) succeeds.
    assert_eq!(
        forward.is_some(),
        backward.is_some(),
        "unify({a}, {b}) and unify({b}, {a}) disagreed on success"
    );

    if let (Some(sigma_ab), Some(sigma_ba)) = (forward, backward) {
        // Each direction's MGU equalizes its own pair (already covered by Property 2, restated
        // here as the setup for the stronger check below).
        let resolved_ab = sigma_ab.apply_fact(a);
        assert_eq!(resolved_ab, sigma_ab.apply_fact(b));
        let resolved_ba = sigma_ba.apply_fact(a);
        assert_eq!(resolved_ba, sigma_ba.apply_fact(b));

        // The two resolved instantiations must themselves unify with each other: forward and
        // backward unification produce results that are renamings of one another, not
        // independently-committed answers.
        assert!(
            unify_facts(&resolved_ab, &resolved_ba, &empty).is_some(),
            "resolved instantiations {resolved_ab} (forward) and {resolved_ba} (backward) do \
             not unify with each other"
        );
    }
}

proptest! {
    #[test]
    fn unify_symmetric_up_to_renaming_ground_heavy(pair in fact_pair_strategy(ground_heavy_term())) {
        symmetry_holds(&pair.0, &pair.1);
    }

    #[test]
    fn unify_symmetric_up_to_renaming_variable_heavy(pair in fact_pair_strategy(variable_heavy_term())) {
        symmetry_holds(&pair.0, &pair.1);
    }
}

// --- Property 4: most-generality probes ---------------------------------------------------------
//
// Build a ground witness by construction: pick a ground instance (a vector of constants), then
// lift it into two *linear* patterns (each variable appears at most once per side) by replacing
// some argument positions with variables. Because each side is linear, grounding either side's
// variables back to the corresponding slot of the shared ground instance is always consistent —
// so the ground instance is, by construction, a common instance of both patterns. Robinson's
// algorithm is complete, so unification of the two patterns must succeed (the completeness
// probe); the returned MGU must bind no variable absent from both patterns (the no-extraneous-
// bindings probe); and — the actual most-generality law — the MGU's instantiation of each
// pattern must still be general enough to *subsume* the ground witness (the subsumption probe).
// A unifier that over-commits (e.g. binding two distinct unbound variables to a shared fresh
// ground constant instead of to each other) satisfies the first two probes but fails this one:
// its instantiation contains a constant the witness doesn't share at that position, so it no
// longer unifies with the witness.

/// `shared`: when true (the variable-heavy/adversarial strategy), a variable slot uses a name
/// from a pool shared between the two sides (`s{i}`), so the same position in `a` and `b` is
/// deliberately likely to reuse the identical variable. When false (the ground-heavy strategy),
/// each side gets its own disjoint variable pool (`a{i}` / `b{i}`).
fn ground_instance_and_lifted_patterns(
    shared: bool,
    var_weight: u32,
) -> impl Strategy<Value = (Fact, Fact, Fact)> {
    let const_weight = 10 - var_weight;
    (
        small_functor(),
        prop::collection::vec(small_constant(), 0..=3),
    )
        .prop_flat_map(move |(functor, grounds)| {
            let n = grounds.len();
            let use_var = prop::collection::vec(
                prop_oneof![var_weight => Just(true), const_weight => Just(false)],
                n,
            );
            (Just(functor), Just(grounds), use_var.clone(), use_var)
        })
        .prop_map(move |(functor, grounds, use_var_a, use_var_b)| {
            let lift = |use_var: &[bool], prefix: &str| -> Vec<Term> {
                grounds
                    .iter()
                    .enumerate()
                    .map(|(i, g)| {
                        if use_var[i] {
                            let name = if shared {
                                format!("s{i}")
                            } else {
                                format!("{prefix}{i}")
                            };
                            Term::Variable(Variable::new(&name).unwrap())
                        } else {
                            Term::Constant(g.clone())
                        }
                    })
                    .collect()
            };
            let a = Fact::new(functor, lift(&use_var_a, "a")).unwrap();
            let b = Fact::new(functor, lift(&use_var_b, "b")).unwrap();
            let witness = Fact::new(functor, grounds.iter().cloned().map(Term::Constant)).unwrap();
            (a, b, witness)
        })
}

fn most_generality_holds(a: &Fact, b: &Fact, witness: &Fact) {
    let empty = planter_unification::Substitution::EMPTY;
    let result = unify_facts(a, b, &empty);

    // Completeness probe: a common ground instance exists by construction, so unification must
    // succeed.
    let sigma = result.unwrap_or_else(|| {
        panic!("unify({a}, {b}) failed despite a common ground instance existing by construction")
    });

    // No-extraneous-bindings probe: the MGU binds no variable that appears in neither term.
    let allowed: HashSet<Variable> = vars_in(a).union(&vars_in(b)).cloned().collect();
    for (variable, _) in sigma.iter() {
        assert!(
            allowed.contains(&variable),
            "mgu of {a} and {b} bound {variable}, which occurs in neither term"
        );
    }

    // Subsumption probe — the actual most-generality law: sigma's instantiation of each pattern
    // must still unify with the ground witness that motivated it. A most-general unifier commits
    // to nothing beyond what a and b force, so sigma(a) (equivalently sigma(b), already proven
    // equal by Property 2) is at least as general as the witness and unifies with it. An
    // over-committing unifier (e.g. binding two distinct unbound variables to one shared fresh
    // ground constant rather than to each other) would instantiate a shared-variable position to
    // that fresh constant, which the witness's real constant at that position does not match —
    // so this assertion catches it even though completeness and no-extraneous-bindings both
    // still pass.
    let resolved_a = sigma.apply_fact(a);
    let resolved_b = sigma.apply_fact(b);
    assert!(
        unify_facts(&resolved_a, witness, &empty).is_some(),
        "mgu's instantiation {resolved_a} of {a} does not subsume witness {witness} — the \
         unifier over-committed"
    );
    assert!(
        unify_facts(&resolved_b, witness, &empty).is_some(),
        "mgu's instantiation {resolved_b} of {b} does not subsume witness {witness} — the \
         unifier over-committed"
    );
}

proptest! {
    #[test]
    fn most_generality_ground_heavy(triple in ground_instance_and_lifted_patterns(false, 2)) {
        most_generality_holds(&triple.0, &triple.1, &triple.2);
    }

    #[test]
    fn most_generality_variable_heavy_adversarial_shared(triple in ground_instance_and_lifted_patterns(true, 8)) {
        most_generality_holds(&triple.0, &triple.1, &triple.2);
    }
}

// --- Property 5: `shares_chain_with` matches the no-new-binding count exactly -------------------
//
// `probe_clobber` (`planter-planner`) tests "did unifying these two facts add a new binding to θ"
// with `unified.shares_chain_with(&theta)` instead of the more obviously-correct but O(n)-and-
// allocating `unified.len() == theta.len()`. The two are supposed to always agree — see
// `Substitution::shares_chain_with`'s doc comment for the argument from `unify_terms`'s match
// arms — but that argument lives only in comments; nothing in the crate enforces it. This
// property is exactly that enforcement, run against random facts and a random θ built the same
// way any real caller builds one.

/// Builds a random θ by folding a short sequence of variable-heavy term pairs through
/// `unify_terms`, starting from `Substitution::EMPTY` — the only way to construct a
/// `Substitution` from outside the crate (`bind` is `pub(crate)`), exactly as every other
/// property in this file builds one. A pair that fails to unify under the substitution built so
/// far is simply skipped (θ carries forward unchanged), so the strategy always yields a valid θ:
/// anywhere from `EMPTY` (the empty sequence, or every pair failing) up to a short chain — and
/// because the pairs are drawn from `variable_heavy_term`'s alphabet, both var-var bindings
/// (`?x ↦ ?y`) and var-constant bindings (`?x ↦ a`) are common, so the resulting θ exercises both
/// kinds of chain link `unify_terms`'s no-new-binding arms and binding arms can produce.
fn theta_strategy() -> impl Strategy<Value = Substitution> {
    prop::collection::vec((variable_heavy_term(), variable_heavy_term()), 0..=4).prop_map(|pairs| {
        pairs
            .into_iter()
            .fold(Substitution::EMPTY, |theta, (a, b)| {
                unify_terms(&a, &b, &theta).unwrap_or(theta)
            })
    })
}

fn shares_chain_with_matches_binding_count_holds(a: &Fact, b: &Fact, theta: &Substitution) {
    if let Some(unified) = unify_facts(a, b, theta) {
        assert_eq!(
            unified.shares_chain_with(theta),
            unified.len() == theta.len(),
            "shares_chain_with and the len()-based no-new-binding count disagreed unifying \
             {a} against {b} under theta = {theta}"
        );
    }
}

proptest! {
    #[test]
    fn shares_chain_with_matches_binding_count_ground_heavy(
        pair in fact_pair_strategy(ground_heavy_term()),
        theta in theta_strategy(),
    ) {
        shares_chain_with_matches_binding_count_holds(&pair.0, &pair.1, &theta);
    }

    #[test]
    fn shares_chain_with_matches_binding_count_variable_heavy(
        pair in fact_pair_strategy(variable_heavy_term()),
        theta in theta_strategy(),
    ) {
        shares_chain_with_matches_binding_count_holds(&pair.0, &pair.1, &theta);
    }

    // The empty θ specifically, called out as its own case (not just theta_strategy's 0..=4
    // sometimes landing on EMPTY): every `Constrain`-outcome unification from `Substitution::EMPTY`
    // is, by definition, the very first binding on either side, so this is the base case the
    // inductive argument in `shares_chain_with`'s doc comment starts from.
    #[test]
    fn shares_chain_with_matches_binding_count_under_empty_theta(
        pair in fact_pair_strategy(variable_heavy_term()),
    ) {
        shares_chain_with_matches_binding_count_holds(&pair.0, &pair.1, &Substitution::EMPTY);
    }
}

// --- harness-proof: single term-level sanity check, exercised directly (no proptest) ----------

#[test]
fn unify_terms_is_reexported_and_usable_from_integration_tests() {
    let x = Term::Variable(Variable::new("x").unwrap());
    let a = Term::Constant(Constant::str("a").unwrap());
    let result = unify_terms(&x, &a, &planter_unification::Substitution::EMPTY).unwrap();
    assert_eq!(result.apply_term(&x), a);
}

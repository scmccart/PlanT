//! The soundness proof in the audit report leans on four properties of the unifier and of
//! `Substitution`. This checks each against brute-force enumeration of ground substitutions
//! (4 variables x 3 constants = 81 groundings), with repeated variables and threaded bindings.
//!
//! For flat facts f1, f2 and a substitution T built by earlier unifications, with G(T) the set of
//! ground substitutions consistent with T:
//!   U1 (sound + complete): unify(f1,f2,T) = Some(T2)  <=>  some g in G(T) has f1.g == f2.g
//!   U2 (most general):     G(T2) == { g in G(T) : f1.g == f2.g }
//!   U3 (identity test):    T2.shares_chain_with(T)  <=>  every g in G(T) has f1.g == f2.g
//!                          <=>  (T2 == T)   [the planner's free-match test]
//!   U4 (apply):            T2.apply_fact(f1) == T2.apply_fact(f2)
#![allow(missing_docs, clippy::all, clippy::pedantic)]

mod audit_common;

use audit_common::Rng;
use plant_unification::{Constant, Fact, Substitution, Term, Variable, unify_facts};

const VARS: [&str; 4] = ["x", "y", "z", "u"];
const CONSTS: [&str; 3] = ["a", "b", "c"];

fn term(rng: &mut Rng) -> Term {
    if rng.chance(0.65) {
        Term::Variable(Variable::new(VARS[rng.range(0, 3)]).unwrap())
    } else {
        // only a and b appear in facts; c exists only in groundings, so an unbound variable can
        // always be told apart from any constant in sight
        Term::Constant(Constant::str(CONSTS[rng.range(0, 1)]).unwrap())
    }
}

fn fact(rng: &mut Rng, arity: usize) -> Fact {
    Fact::new("p", (0..arity).map(|_| term(rng))).unwrap()
}

type Ground = [usize; 4];

fn ground_term(t: &Term, g: &Ground) -> String {
    match t {
        Term::Constant(Constant::Str(s)) => s.to_string(),
        Term::Constant(_) => unreachable!(),
        Term::Variable(v) => CONSTS[g[VARS.iter().position(|n| *n == v.name()).unwrap()]].to_string(),
    }
}

fn ground_fact(f: &Fact, g: &Ground) -> Vec<String> {
    f.args().iter().map(|t| ground_term(t, g)).collect()
}

fn all_groundings() -> Vec<Ground> {
    let mut out = Vec::new();
    for i in 0..81 {
        out.push([i % 3, (i / 3) % 3, (i / 9) % 3, (i / 27) % 3]);
    }
    out
}

/// G(T): groundings under which every binding of T holds.
fn consistent(theta: &Substitution, all: &[Ground]) -> Vec<Ground> {
    let bindings: Vec<(Variable, Term)> = theta.iter().collect();
    all.iter()
        .filter(|g| bindings.iter().all(|(v, t)| ground_term(&Term::Variable(v.clone()), g) == ground_term(t, g)))
        .copied()
        .collect()
}

#[test]
fn unifier_properties_hold_against_brute_force() {
    let all = all_groundings();
    let cases = audit_common::env_u64("AUDIT_N", 60_000);
    let mut rng = Rng::new(0xC0FFEE);
    let (mut unified, mut failed, mut identical, mut threaded) = (0u64, 0u64, 0u64, 0u64);
    for case in 0..cases {
        // a substitution threaded through 0..3 earlier unifications, as on a search branch
        let mut theta = Substitution::EMPTY;
        for _ in 0..rng.range(0, 3) {
            let arity = rng.range(1, 3);
            if let Some(next) = unify_facts(&fact(&mut rng, arity), &fact(&mut rng, arity), &theta) {
                theta = next;
            }
        }
        if !theta.is_empty() {
            threaded += 1;
        }
        let arity = rng.range(1, 3);
        let (f1, f2) = (fact(&mut rng, arity), fact(&mut rng, arity));
        let g_theta = consistent(&theta, &all);
        assert!(!g_theta.is_empty(), "case {case}: a substitution built by unification has no ground instance");
        let unifiers: Vec<Ground> = g_theta.iter().filter(|g| ground_fact(&f1, g) == ground_fact(&f2, g)).copied().collect();
        match unify_facts(&f1, &f2, &theta) {
            None => {
                failed += 1;
                assert!(unifiers.is_empty(), "U1 complete: case {case}: {f1} / {f2} under {theta:?} has a ground unifier but unify failed");
            }
            Some(theta2) => {
                unified += 1;
                assert!(!unifiers.is_empty(), "U1 sound: case {case}: {f1} / {f2} unified with no ground unifier");
                assert_eq!(consistent(&theta2, &all), unifiers, "U2: case {case}: {f1} / {f2} under {theta:?}");
                assert_eq!(theta2.apply_fact(&f1), theta2.apply_fact(&f2), "U4: case {case}");
                let always_equal = unifiers.len() == g_theta.len();
                assert_eq!(theta2.shares_chain_with(&theta), always_equal, "U3 (shares_chain_with): case {case}: {f1} / {f2} under {theta:?}");
                assert_eq!(theta2 == theta, always_equal, "U3 (walked equality): case {case}: {f1} / {f2} under {theta:?}");
                assert_eq!(theta.apply_fact(&f1) == theta.apply_fact(&f2), always_equal, "U3 (walked facts): case {case}");
                identical += u64::from(always_equal);
            }
        }
    }
    println!("unifier brute-force check: {cases} cases ({threaded} under a non-empty substitution): unified {unified} (of which already identical {identical}), failed {failed}");
}

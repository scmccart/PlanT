//! Measures `Substitution`'s `PartialEq` over two shapes:
//!
//! - a long binding chain — the case the pre-fix implementation degraded on (rebuilding the
//!   distinct-variable set per comparison, then re-walking every already-resolved chain from
//!   scratch for each variable);
//! - a short substitution (about five bindings) — the shape the planner normally handles, and
//!   the case most likely to regress from an `eq` that now allocates two `HashMap`s per
//!   comparison.
//!
//! Measurement only — see `openspec/changes/archive/2026-09-15-post-port-hardening/design.md`'s Non-Goals: no
//! budgets, no regression gates, no baseline files.
#![allow(missing_docs)] // criterion_group!/criterion_main! expand to undocumented items.

use criterion::{Criterion, black_box, criterion_group, criterion_main};
use planter_unification::{Constant, Substitution, Term, Variable, unify_terms};

// A single chain `?v0 ↦ ?v1 ↦ ... ↦ ?v(n-1) ↦ tail`, built through the crate's public entry
// point (`unify_terms`) rather than the crate-private `bind`, since a `benches/` target compiles
// as an external crate and cannot see `pub(crate)` items.
//
// Binding proceeds oldest-first: `?v0 ↦ ?v1` is unified before `?v1 ↦ ?v2`, and so on, so each
// call's right-hand-side variable is still unbound at the moment it is stored — the same
// already-walked-variable invariant `Substitution::bind`'s caller (the unifier) relies on.
// Because `unify_terms` walks both sides through the substitution built so far, binding in the
// other order (newest-first) would walk each right-hand side straight through to `tail` before
// storing it, collapsing the chain to single-hop bindings instead of building one. `?v(n-1) ↦
// tail` is bound last, so it sits at the head of the persistent structure; resolving `?v0` still
// requires walking the full chain to reach `tail`.
fn build_chain(len: usize) -> Substitution {
    let tail = Term::Constant(Constant::str("tail").unwrap());
    let mut bound = Vec::with_capacity(len);
    for i in 0..len {
        let name = format!("v{i}");
        bound.push(Variable::new(&name).unwrap());
    }

    let mut substitution = Substitution::EMPTY;
    for index in 0..len {
        let lhs = Term::Variable(bound[index].clone());
        let rhs = if index + 1 == len {
            tail.clone()
        } else {
            Term::Variable(bound[index + 1].clone())
        };
        substitution = unify_terms(&lhs, &rhs, &substitution).expect("unbound variable unifies");
    }
    substitution
}

fn bench_substitution_eq_long_chain(c: &mut Criterion) {
    const CHAIN_LEN: usize = 2_000;
    let a = build_chain(CHAIN_LEN);
    let b = build_chain(CHAIN_LEN);

    c.bench_function(
        "Substitution::eq over a 2000-long binding chain",
        |bencher| {
            bencher.iter(|| black_box(&a) == black_box(&b));
        },
    );
}

fn bench_substitution_eq_short_chain(c: &mut Criterion) {
    const CHAIN_LEN: usize = 5;
    let a = build_chain(CHAIN_LEN);
    let b = build_chain(CHAIN_LEN);

    c.bench_function(
        "Substitution::eq over a 5-binding substitution (planner-typical size)",
        |bencher| {
            bencher.iter(|| black_box(&a) == black_box(&b));
        },
    );
}

criterion_group! {
    name = benches;
    config = Criterion::default().sample_size(10).measurement_time(std::time::Duration::from_secs(1));
    targets = bench_substitution_eq_long_chain, bench_substitution_eq_short_chain
}
criterion_main!(benches);

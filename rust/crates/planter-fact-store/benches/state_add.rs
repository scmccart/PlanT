//! Measures `State::add`, `State::from_facts`, and `State::apply` — the cases the
//! fold-per-fact bucket-copy defect (Task 10) hurts, plus the common cases that must not
//! regress. Measurement only — see `openspec/changes/archive/2026-09-15-post-port-hardening/design.md`'s
//! Non-Goals: no budgets, no regression gates, no baseline files.
#![allow(missing_docs)] // criterion_group!/criterion_main! expand to undocumented items.

use std::sync::atomic::{AtomicUsize, Ordering};

use criterion::{BatchSize, BenchmarkId, Criterion, black_box, criterion_group, criterion_main};
use planter_fact_store::State;
use planter_unification::{Constant, GroundFact};

fn gfact(functor: &str, args: &[String]) -> GroundFact {
    GroundFact::new(functor, args.iter().map(|a| Constant::str(a).unwrap())).unwrap()
}

// A state with one 5,000-fact bucket (the one under test) plus 50 other, smaller buckets —
// comparable in shape to a non-trivial planning domain's state, with one predicate dominant.
fn build_state(bucket_size: usize, other_buckets: usize) -> State {
    let mut facts = Vec::with_capacity(bucket_size + other_buckets);
    for i in 0..bucket_size {
        facts.push(gfact("large", &[format!("f{i}")]));
    }
    for b in 0..other_buckets {
        facts.push(gfact(&format!("other{b}"), &["x".to_string()]));
    }
    State::from_facts(facts)
}

fn bench_add_into_large_bucket(c: &mut Criterion) {
    let state = build_state(5_000, 50);
    let counter = AtomicUsize::new(0);

    c.bench_function(
        "State::add a new fact into a 5,000-fact bucket (50 other buckets)",
        |b| {
            b.iter_batched(
                || {
                    let n = counter.fetch_add(1, Ordering::Relaxed);
                    (state.clone(), gfact("large", &[format!("new{n}")]))
                },
                |(s, fact)| black_box(s.add(black_box(fact))),
                BatchSize::SmallInput,
            );
        },
    );
}

// One bucket of `n` distinct facts, built from scratch each iteration — the quadratic case the
// fold-per-fact loop hits (Task 10). Sizes span 1,000 to 16,000 as the task requires.
fn bench_from_facts_one_bucket(c: &mut Criterion) {
    let mut group = c.benchmark_group("State::from_facts into one bucket");
    for &size in &[1_000usize, 2_000, 4_000, 8_000, 16_000] {
        let facts: Vec<GroundFact> = (0..size)
            .map(|i| gfact("large", &[format!("f{i}")]))
            .collect();
        group.bench_with_input(BenchmarkId::from_parameter(size), &facts, |b, facts| {
            b.iter_batched(
                || facts.clone(),
                |facts| black_box(State::from_facts(facts)),
                BatchSize::SmallInput,
            );
        });
    }
    group.finish();
}

// The common case: a small realistic state — a few dozen facts spread across several
// predicates, comparable to a typical planning domain's initial state.
fn bench_from_facts_small_realistic(c: &mut Criterion) {
    let mut facts = Vec::new();
    for b in 0..8 {
        for i in 0..6 {
            facts.push(gfact(&format!("pred{b}"), &[format!("arg{i}")]));
        }
    }

    c.bench_function(
        "State::from_facts, 48 facts across 8 buckets (common case)",
        |b| {
            b.iter_batched(
                || facts.clone(),
                |facts| black_box(State::from_facts(facts)),
                BatchSize::SmallInput,
            );
        },
    );
}

// `apply` with a handful of effects — the typical shape of a single plan step's delete/add
// lists, against a modestly sized state.
fn bench_apply_handful_of_effects(c: &mut Criterion) {
    let state = build_state(200, 20);
    let counter = AtomicUsize::new(0);

    c.bench_function(
        "State::apply, 2 deletes + 2 adds against a 200-fact bucket",
        |b| {
            b.iter_batched(
                || {
                    let n = counter.fetch_add(1, Ordering::Relaxed);
                    let deletes = vec![
                        gfact("large", &["f0".to_string()]),
                        gfact("large", &["f1".to_string()]),
                    ];
                    let adds = vec![
                        gfact("large", &[format!("newA{n}")]),
                        gfact("large", &[format!("newB{n}")]),
                    ];
                    (state.clone(), deletes, adds)
                },
                |(s, deletes, adds)| black_box(s.apply(black_box(deletes), black_box(adds))),
                BatchSize::SmallInput,
            );
        },
    );
}

// A fully no-op `apply` against the 5,000-fact bucket: the delete is absent, the add is
// already present. Must not clone the outer map or any bucket (Task 10 review fix).
fn bench_apply_full_noop(c: &mut Criterion) {
    let state = build_state(5_000, 50);

    c.bench_function(
        "State::apply, absent delete + present add against a 5,000-fact bucket (full no-op)",
        |b| {
            b.iter_batched(
                || state.clone(),
                |s| {
                    black_box(s.apply(
                        [gfact("large", &["not-there".to_string()])],
                        [gfact("large", &["f0".to_string()])],
                    ))
                },
                BatchSize::SmallInput,
            );
        },
    );
}

// `apply` whose only add re-asserts a fact already present in the 5,000-fact bucket. Must not
// clone that bucket (Task 10 review fix): membership has to be checked before `Arc::make_mut`.
fn bench_apply_add_already_present_fact(c: &mut Criterion) {
    let state = build_state(5_000, 50);

    c.bench_function(
        "State::apply, adding an already-present fact into a 5,000-fact bucket",
        |b| {
            b.iter_batched(
                || state.clone(),
                |s| black_box(s.apply([], [gfact("large", &["f0".to_string()])])),
                BatchSize::SmallInput,
            );
        },
    );
}

// Many deletes from the same large bucket, in one `apply` call. If a per-delete `Arc` clone of
// the whole bucket survives past the outer-map lazy-clone fix (Task 10 review follow-up), cost
// scales with delete_count * bucket_size rather than roughly one bucket clone plus
// delete_count cheap removes.
fn bench_apply_many_deletes_from_one_bucket(c: &mut Criterion) {
    let mut group = c.benchmark_group("State::apply, many deletes from a 5,000-fact bucket");
    let state = build_state(5_000, 50);

    for &delete_count in &[10usize, 50] {
        group.bench_with_input(
            BenchmarkId::from_parameter(delete_count),
            &delete_count,
            |b, &delete_count| {
                let deletes: Vec<GroundFact> = (0..delete_count)
                    .map(|i| gfact("large", &[format!("f{i}")]))
                    .collect();
                b.iter_batched(
                    || (state.clone(), deletes.clone()),
                    |(s, deletes)| black_box(s.apply(black_box(deletes), [])),
                    BatchSize::SmallInput,
                );
            },
        );
    }
    group.finish();
}

criterion_group!(
    benches,
    bench_add_into_large_bucket,
    bench_from_facts_one_bucket,
    bench_from_facts_small_realistic,
    bench_apply_handful_of_effects,
    bench_apply_full_noop,
    bench_apply_add_already_present_fact,
    bench_apply_many_deletes_from_one_bucket
);
criterion_main!(benches);

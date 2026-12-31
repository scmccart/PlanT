//! Measures `SchemaSet::get`, the planner's hot-path schema lookup, over a realistically-sized
//! `SchemaSet`. Measurement only — see `openspec/changes/archive/2026-09-15-post-port-hardening/design.md`'s
//! Non-Goals: no budgets, no regression gates, no baseline files.
#![allow(missing_docs)] // criterion_group!/criterion_main! expand to undocumented items.

use criterion::{Criterion, black_box, criterion_group, criterion_main};
use planter_planner::{OperatorSchema, SchemaSet};
use planter_unification::{Fact, Term, Variable};

// A domain-sized schema set: 50 distinct operator names, each registered at two arities (a
// Prolog-style overload), for 100 schemas total — comparable to a non-trivial planning domain.
fn build_schema_set() -> SchemaSet {
    let mut schemas = Vec::new();
    for i in 0..50 {
        let name = format!("Operator{i}");
        let a = Variable::new("a").unwrap();
        let b = Variable::new("b").unwrap();

        schemas.push(
            OperatorSchema::new(
                &name,
                [a.clone()],
                [Fact::new("pre", [Term::Variable(a.clone())]).unwrap()],
                [Fact::new("add", [Term::Variable(a.clone())]).unwrap()],
                [],
            )
            .unwrap(),
        );
        schemas.push(
            OperatorSchema::new(
                &name,
                [a.clone(), b.clone()],
                [Fact::new(
                    "pre",
                    [Term::Variable(a.clone()), Term::Variable(b.clone())],
                )
                .unwrap()],
                [Fact::new("add", [Term::Variable(a), Term::Variable(b)]).unwrap()],
                [],
            )
            .unwrap(),
        );
    }

    SchemaSet::create(schemas).unwrap()
}

fn bench_schema_set_get(c: &mut Criterion) {
    let set = build_schema_set();

    c.bench_function("SchemaSet::get hit (existing name/arity)", |b| {
        b.iter(|| black_box(set.get(black_box("Operator25"), black_box(2))));
    });

    c.bench_function("SchemaSet::get miss (unregistered name)", |b| {
        b.iter(|| black_box(set.get(black_box("NoSuchOperator"), black_box(1))));
    });
}

criterion_group!(benches, bench_schema_set_get);
criterion_main!(benches);

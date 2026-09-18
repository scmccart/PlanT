//! Epic 14 Task 1's multi-condition-goal workload (`docs/plans/14-regression-completeness-step-reuse-plan.md`,
//! `docs/designs/14-regression-completeness-step-reuse-design.md`): `plan_domain.rs`'s goal is a
//! single condition (`[hasFirewood]`), so it cannot exercise discharge enumeration or the
//! tied-condition selection scan the epic's regress-move change adds. This bench plans the same
//! woodcutter domain toward the design's own two-condition goal `[hasFirewood, felled(tree7)]`
//! over the 20-tree forest — the design's motivating case, and the twin of the .NET
//! `MultiConditionBenchmarks` class.
//!
//! Under the CURRENT (pre-epic) planner this goal is unsolvable: a single regress move discharges
//! only the one condition it was selected for, so no instance ever reaches an empty open set, and
//! the design's spike measured this exact case exhausting in 3 nodes. That is the expected outcome
//! for a benchmark of today's code (see the plan's Task 1 notes: "today returns `SearchExhausted`
//! — that's fine and expected. Do not 'fix' it."), so — unlike `plan_domain.rs`'s `.expect(...)` —
//! this bench does not assert success; it only exercises the call end to end and lets criterion
//! time whichever `Result` variant comes back. Once the epic's discharge rule lands this bench
//! starts measuring a real plan instead, with no code change required.
#![allow(missing_docs)] // criterion_group!/criterion_main! expand to undocumented items.

use criterion::{Criterion, black_box, criterion_group, criterion_main};
use plant_fact_store::State;
use plant_planner::{ActionCost, Cost, Goal, OperatorSchema, PlannerOptions, SchemaSet, plan};
use plant_unification::{Constant, Fact, GroundFact, Term, Variable};

fn var(name: &str) -> Variable {
    Variable::new(name).unwrap()
}

fn vfact(functor: &str, variables: &[&str]) -> Fact {
    Fact::new(functor, variables.iter().map(|v| Term::Variable(var(v)))).unwrap()
}

fn gfact(functor: &str, args: &[&str]) -> GroundFact {
    GroundFact::new(functor, args.iter().map(|a| Constant::str(a).unwrap())).unwrap()
}

fn static_cost(value: f64) -> ActionCost {
    ActionCost::Static(Cost::new(value).unwrap())
}

// The same schemas and costs as `plan_domain.rs`'s `woodcutter_schemas` (and the corpus-loader
// example in `dotnet/tests/PlanT.ScenarioTests/ScenarioLoaderTests.cs`).
fn woodcutter_schemas() -> SchemaSet {
    let get_axe = OperatorSchema::new(
        "GetAxe",
        [],
        [vfact("axeAvailable", &[])],
        [vfact("hasAxe", &[])],
        [],
    )
    .unwrap()
    .with_cost(static_cost(2.0));
    let chop_log = OperatorSchema::new(
        "ChopLog",
        [var("tree")],
        [vfact("mature", &["tree"]), vfact("hasAxe", &[])],
        [vfact("log", &["tree"]), vfact("felled", &["tree"])],
        [vfact("mature", &["tree"])],
    )
    .unwrap()
    .with_cost(static_cost(4.0));
    let make_firewood = OperatorSchema::new(
        "MakeFirewood",
        [var("log")],
        [vfact("log", &["log"])],
        [vfact("hasFirewood", &[])],
        [],
    )
    .unwrap()
    .with_cost(static_cost(1.0));

    SchemaSet::create([get_axe, chop_log, make_firewood]).unwrap()
}

fn forest_state(tree_count: usize) -> State {
    let trees: Vec<String> = (0..tree_count).map(|i| format!("tree{i}")).collect();
    State::from_facts(
        trees
            .iter()
            .map(|tree| gfact("mature", &[tree]))
            .chain([gfact("axeAvailable", &[])]),
    )
}

fn bench_multi_condition(c: &mut Criterion) {
    let schemas = woodcutter_schemas();
    let options = PlannerOptions::default().with_max_iterations(Some(10_000));

    // The design's motivating case: two open conditions, one operator instance (`ChopLog(tree7)`)
    // achieves both. Today's planner cannot discharge more than the selected condition per
    // regress move, so this returns `SearchExhausted` — see the module doc.
    let goal = Goal::of([
        vfact("hasFirewood", &[]),
        gfact("felled", &["tree7"]).into(),
    ]);

    let forest = forest_state(20);
    c.bench_function("plan woodcutter forest, multi-condition goal", |b| {
        b.iter(|| black_box(plan(black_box(&forest), &schemas, &goal, &options)));
    });
}

criterion_group!(benches, bench_multi_condition);
criterion_main!(benches);

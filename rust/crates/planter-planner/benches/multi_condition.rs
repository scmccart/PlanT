//! Epic 14 Task 1's multi-condition-goal workload (`openspec/changes/archive/2026-09-21-regression-completeness-step-reuse/tasks.md`,
//! `openspec/changes/archive/2026-09-21-regression-completeness-step-reuse/design.md`): `plan_domain.rs`'s goal is a
//! single condition (`[hasFirewood]`), so it cannot exercise discharge enumeration or the
//! tied-condition selection scan the epic's regress-move and selection changes add. This bench
//! plans the same woodcutter domain toward the design's own two-condition goal
//! `[hasFirewood, felled(tree7)]` over the 20-tree forest — the design's motivating case, and the
//! twin of the .NET `MultiConditionBenchmarks` class.
//!
//! Since Epic 14 Task 2 (the discharge rule) and Task 3 (consumer-first selection) landed, this
//! goal is reachable: `ChopLog(tree7)` discharges both `felled(tree7)` and the `log(?log)`
//! precondition `MakeFirewood` needs, so the planner returns
//! `GetAxe, ChopLog(tree7), MakeFirewood(tree7)` at cost 7 (the design's "What the spike
//! measured" table, case B). This bench does not assert which side of the `Result` comes back —
//! unlike `plan_domain.rs`'s `.expect(...)` — because it exists to let criterion time the call end
//! to end regardless of outcome, and because a benchmark of a bounded search should not itself be
//! a correctness assertion; `planner.rs`'s unit tests and the corpus already cover that.
#![allow(missing_docs)] // criterion_group!/criterion_main! expand to undocumented items.

use criterion::{Criterion, black_box, criterion_group, criterion_main};
use planter_fact_store::State;
use planter_planner::{
    ActionCost, Cost, Goal, OperatorSchema, PlannerOptions, PlanningStrategy, SchemaSet, plan,
};
use planter_unification::{Constant, Fact, GroundFact, Term, Variable};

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
// example in `dotnet/tests/Planter.ScenarioTests/ScenarioLoaderTests.cs`).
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
    let options = PlannerOptions::default()
        .with_strategy(PlanningStrategy::backward())
        .with_max_iterations(Some(10_000));

    // The design's motivating case: two open conditions, one operator instance (`ChopLog(tree7)`)
    // achieves both. Since Epic 14 Task 2/3 landed, a regress move discharges every open
    // condition the instance's add list achieves and the consumer-first selection rule picks
    // `hasFirewood` before `felled(tree7)` regardless of goal order, so this now returns a real
    // plan (`GetAxe, ChopLog(tree7), MakeFirewood(tree7)` at cost 7) instead of exhausting.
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

//! Measures an ordinary, successful `plan` call end to end over the planner design's woodcutter
//! domain (GetAxe/ChopLog/MakeFirewood), once as the worked trace and once widened to 20 trees so
//! every candidate lookup fans out further. Measurement only — see
//! `openspec/changes/archive/2026-09-15-post-port-hardening/design.md`'s Non-Goals: no budgets, no regression gates,
//! no baseline files.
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

// The same schemas and costs as the corpus-loader example in
// `dotnet/tests/Planter.ScenarioTests/ScenarioLoaderTests.cs`.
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

fn bench_plan_domain(c: &mut Criterion) {
    let schemas = woodcutter_schemas();
    let options = PlannerOptions::default()
        .with_strategy(PlanningStrategy::backward())
        .with_max_iterations(Some(10_000));
    let goal = Goal::of([vfact("hasFirewood", &[])]);

    let worked_trace = State::from_facts([
        gfact("mature", &["oak3"]),
        gfact("mature", &["birch7"]),
        gfact("axeAvailable", &[]),
    ]);
    c.bench_function("plan woodcutter worked trace", |b| {
        b.iter(|| {
            black_box(plan(black_box(&worked_trace), &schemas, &goal, &options))
                .expect("the worked trace has a plan")
        });
    });

    let forest = forest_state(20);
    c.bench_function("plan woodcutter forest (20 trees)", |b| {
        b.iter(|| {
            black_box(plan(black_box(&forest), &schemas, &goal, &options))
                .expect("the forest has a plan")
        });
    });

    // The same problem with a timeout too long to trip. A timeout makes the planner read the clock
    // at every bound check, and the checks run before each candidate, so this measures what those
    // reads cost.
    let timed = options
        .clone()
        .with_timeout(Some(std::time::Duration::from_secs(3600)));
    c.bench_function("plan woodcutter forest (20 trees), long timeout", |b| {
        b.iter(|| {
            black_box(plan(black_box(&forest), &schemas, &goal, &timed))
                .expect("the forest has a plan")
        });
    });
}

criterion_group!(benches, bench_plan_domain);
criterion_main!(benches);

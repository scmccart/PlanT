//! The `domain-language` spec's "Loaded document plans": a text describing the firewood domain,
//! loaded and handed to the planner, plans exactly as the same domain built through the API.

use planter_fact_store::{CandidateOrdering, State};
use planter_language::load;
use planter_planner::{
    ActionCost, BackwardSettings, Cost, Goal, OperatorSchema, PlanValidity, PlannerOptions,
    PlanningStrategy, SchemaSet, plan,
};
use planter_unification::{Constant, Fact, GroundFact, Term, Variable};

/// The firewood domain in the language (the text of the `firewood` conformance case).
const FIREWOOD: &str = "axeAvailable.
mature(birch7).
mature(oak3).

operator GetAxe cost 2
    needs axeAvailable
    adds hasAxe.

operator ChopLog(?tree) cost 4
    needs mature(?tree), hasAxe
    adds log(?tree), felled(?tree)
    drops mature(?tree).

operator MakeFirewood(?log)
    needs log(?log)
    adds hasFirewood.

?- hasFirewood.
";

fn var(name: &str) -> Variable {
    Variable::new(name).unwrap()
}

fn fact(functor: &str, args: impl IntoIterator<Item = Term>) -> Fact {
    Fact::new(functor, args).unwrap()
}

fn static_cost(value: f64) -> ActionCost {
    ActionCost::Static(Cost::new(value).unwrap())
}

/// The same domain, built through the API.
fn api_domain() -> (State, SchemaSet, Goal) {
    let state = State::from_facts([
        GroundFact::new("axeAvailable", []).unwrap(),
        GroundFact::new("mature", [Constant::str("birch7").unwrap()]).unwrap(),
        GroundFact::new("mature", [Constant::str("oak3").unwrap()]).unwrap(),
    ]);
    let tree = || Term::Variable(var("tree"));
    let log = || Term::Variable(var("log"));
    let schemas = SchemaSet::create([
        OperatorSchema::new(
            "GetAxe",
            [],
            [fact("axeAvailable", [])],
            [fact("hasAxe", [])],
            [],
        )
        .unwrap()
        .with_cost(static_cost(2.0)),
        OperatorSchema::new(
            "ChopLog",
            [var("tree")],
            [fact("mature", [tree()]), fact("hasAxe", [])],
            [fact("log", [tree()]), fact("felled", [tree()])],
            [fact("mature", [tree()])],
        )
        .unwrap()
        .with_cost(static_cost(4.0)),
        OperatorSchema::new(
            "MakeFirewood",
            [var("log")],
            [fact("log", [log()])],
            [fact("hasFirewood", [])],
            [],
        )
        .unwrap(),
    ])
    .unwrap();
    (state, schemas, Goal::of([fact("hasFirewood", [])]))
}

#[test]
fn a_loaded_document_plans_like_the_api_built_domain() {
    let document = load(FIREWOOD).unwrap();
    let (state, schemas, goal) = api_domain();
    assert_eq!(document.state(), &state);
    assert_eq!(document.schemas().schemas(), schemas.schemas());
    assert_eq!(document.goals()[0].goal(), &goal);

    // Without a candidate ordering the planner tries matching facts in the canonical condition
    // order, so both runs would chop `birch7` anyway. Ordering candidates by their rendering
    // states that choice in the test and gives the same tree.
    let by_rendering = CandidateOrdering::new(|a, b| a.to_string().cmp(&b.to_string()));
    let options = PlannerOptions::default()
        .with_strategy(BackwardSettings::default().with_candidate_ordering(Some(by_rendering)));
    let loaded = plan(
        document.state(),
        document.schemas(),
        document.goals()[0].goal(),
        &options,
    )
    .unwrap();
    let built = plan(&state, &schemas, &goal, &options).unwrap();

    assert_eq!(loaded.plan(), built.plan());
    assert_eq!(loaded.plan().total_cost(), Cost::new(7.0).unwrap());
    assert_eq!(loaded.plan().steps().len(), 3);
}

/// The worked example of `docs/guide/tutorials/06-numbers.md`. The .NET example
/// `Planter.Examples.Skirmish` and a TypeScript test plan the same text.
const SKIRMISH: &str = "ammo(2).
at(door).
hp(goblin, 8).
path(door, yard).
sees(yard, goblin).

operator Go(?to) cost 2
    needs at(?from), path(?from, ?to)
    adds at(?to)
    drops at(?from).

operator Shoot(?e)
    needs at(?p), sees(?p, ?e), hp(?e, ?h), ammo(?a), ?h > 0, ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

operator Reload cost 2
    needs ammo(?a), ?a < 2
    adds ammo(?a + 1)
    drops ammo(?a).

goblinDown ?- hp(goblin, ?h), ?h <= 0.
";

#[test]
fn the_guides_example_of_numbers_gives_the_plan_it_shows() {
    let document = load(SKIRMISH).unwrap();
    let goal = document.goals()[0].goal();
    let call = |options: &PlannerOptions| plan(document.state(), document.schemas(), goal, options);

    let found = call(&PlannerOptions::default()).unwrap();
    assert_eq!(
        found.plan().to_string(),
        "Go(yard) → Shoot(goblin) → Reload → Shoot(goblin) → Shoot(goblin)"
    );
    assert_eq!(found.plan().total_cost(), Cost::new(7.0).unwrap());

    // With one health less, the first shot no longer fits.
    let hp = |value: i64| {
        GroundFact::new(
            "hp",
            [Constant::str("goblin").unwrap(), Constant::from(value)],
        )
        .unwrap()
    };
    let drifted = document.state().remove(&hp(8)).add(hp(7));
    assert_eq!(
        found.plan().validate(&drifted),
        PlanValidity::PreconditionsNotMet {
            first_failing_step: 1,
            missing: vec![hp(8)],
        }
    );

    let backward = PlannerOptions::default().with_strategy(PlanningStrategy::backward());
    assert_eq!(
        call(&backward).unwrap_err().refusal().unwrap().to_string(),
        "strategy 'backward', operator 'Shoot': it compares or computes numbers"
    );
}

//! Times the planning strategies on the worlds of ADR-0016 that the solve-rate fixture does not
//! hold: a tactics map of 100 positions, 300 interchangeable trees, and a warehouse of 300 items.
//! It also plans the warehouse with and without limits, for the warehouse rows of ADR-0017, and the
//! tactics map with health and ammunition as numbers (ADR-0021).
//! Measurement only: no budget, no regression gate, no baseline file.
//!
//! The worlds are read from the investigation behind the ADR, which is never revised, so the rows
//! printed here can stand beside the ADR's. The tactics rows are over every goal of two or three
//! objectives from the map's pool, and the ADR gives a median and a worst goal for them. Criterion
//! reports one figure for a repeated piece of work, so this bench times each goal itself.
//!
//! Run it with `cargo bench -p planter-language --bench strategies`. With `-- --test` it plans each
//! goal once, which checks that it still runs.

use std::path::Path;
use std::sync::Arc;
use std::time::{Duration, Instant};

use planter_fact_store::State;
use planter_language::load;
use planter_planner::{
    ActionCost, Cost, Goal, PlannerOptions, PlanningStrategy, SchemaSet, StepArgument,
    StrategyName, plan,
};

const TIMEOUT: Duration = Duration::from_secs(5);
const RUNS: usize = 11;

/// What the warehouse's operators guarantee.
const WAREHOUSE_LIMITS: &str = "\
limit 1 at(robot, ?place).
limit 1 per ?item in(?item, ?room), holding(?item).
limit 1 holding(?item), handEmpty.";

/// A delivery with a way back, and the five impossible goals of ADR-0017.
const LIMITED_GOALS: [(&str, &str); 6] = [
    ("deliver and return", "in(item1, lab), at(robot, depot)"),
    ("an item in two rooms", "in(item1, lab), in(item1, office)"),
    (
        "the robot in two rooms",
        "at(robot, lab), at(robot, office)",
    ),
    ("two items held", "holding(item1), holding(item2)"),
    ("held with an empty hand", "holding(item1), handEmpty"),
    ("in a room and held", "in(item1, lab), holding(item1)"),
];

/// The tactics map's objectives.
const OBJECTIVES: [&str; 7] = [
    "down(e1)",
    "down(e2)",
    "down(e3)",
    "down(e4)",
    "inCover",
    "healed(buddy)",
    "loaded(rifle)",
];

/// The same objectives where enemies have health and the rifle a number of rounds.
const COUNTED_OBJECTIVES: [&str; 7] = [
    "hp(e1, ?h1), ?h1 <= 0",
    "hp(e2, ?h2), ?h2 <= 0",
    "hp(e3, ?h3), ?h3 <= 0",
    "hp(e4, ?h4), ?h4 <= 0",
    "inCover",
    "healed(buddy)",
    "ammo(2)",
];

/// The tactics map's operators with numbers. Every enemy starts with 6 health, so no single attack
/// brings one down, and every number has a lowest and a highest value.
const COUNTED_OPERATORS: &str = "\
operator MoveTo(?from, ?to) cost 2
    needs at(me, ?from), pos(?to)
    adds at(me, ?to)
    drops at(me, ?from), inCover.

operator Shoot(?e, ?p)
    needs at(me, ?p), inRange(rifle, ?p, ?e), hp(?e, ?h), ammo(?a), ?h > 0, ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

operator Stab(?e, ?p)
    needs at(me, ?p), inRange(knife, ?p, ?e), hp(?e, ?h), ?h > 0
    adds hp(?e, ?h - 4)
    drops hp(?e, ?h).

operator Grenade(?e, ?p) cost 3
    needs at(me, ?p), inRange(grenade, ?p, ?e), hp(?e, ?h), has(grenade), ?h > 0
    adds hp(?e, ?h - 5)
    drops hp(?e, ?h), has(grenade).

operator Reload cost 2
    needs ammo(?a), ?a < 2
    adds ammo(?a + 1)
    drops ammo(?a).

operator TakeCover(?p)
    needs at(me, ?p), safe(?p)
    adds inCover.

operator Heal(?a, ?p) cost 2
    needs at(me, ?p), inRange(medkit, ?p, ?a), hurt(?a), ready(medkit)
    adds healed(?a)
    drops hurt(?a), ready(medkit).
";

struct World {
    state: State,
    schemas: SchemaSet,
    text: String,
}

impl World {
    fn read(relative: &str) -> Self {
        let path = Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../../../docs/investigations/2026-12-planning-strategies/worlds")
            .join(relative);
        let text = std::fs::read_to_string(&path)
            .unwrap_or_else(|error| panic!("cannot read {}: {error}", path.display()));
        Self::from_text(text)
    }

    fn from_text(text: String) -> Self {
        let document = load(&text).expect("the world loads");
        Self {
            state: document.state().clone(),
            schemas: document.schemas().clone(),
            text,
        }
    }

    /// The same world, with `limits` stated.
    fn with_limits(&self, limits: &str) -> Self {
        Self::from_text(format!("{}\n{limits}\n", self.text))
    }

    /// The tactics map with health and ammunition as numbers.
    fn counted(&self) -> Self {
        let operators = self.text.find("operator ").expect("the map has operators");
        let facts = self.text[..operators].replace("loaded(rifle).", "ammo(2).");
        let facts = (1..=4).fold(facts, |facts, enemy| {
            facts.replace(&format!("alive(e{enemy})."), &format!("hp(e{enemy}, 6)."))
        });
        Self::from_text(facts + COUNTED_OPERATORS)
    }

    fn goal(&self, conditions: &str) -> Goal {
        let text = format!("{}\n?- {conditions}.\n", self.text);
        load(&text).expect("the goal loads").goals()[0]
            .goal()
            .clone()
    }

    /// Prices `MoveTo` at one more than the distance between its two cells, as the ADR's rows do.
    fn with_moves_priced_by_distance(mut self) -> Self {
        let schemas = self.schemas.schemas().iter().map(|schema| {
            if schema.name() == "MoveTo" {
                schema
                    .clone()
                    .with_cost(ActionCost::Computed(Arc::new(|step, _| {
                        let distance = match (cell(step.get("from")), cell(step.get("to"))) {
                            (Some((ax, ay)), Some((bx, by))) => {
                                ax.abs_diff(bx).max(ay.abs_diff(by))
                            }
                            // Not yet known: the least any move costs.
                            _ => 1,
                        };
                        Cost::new(f64::from(1 + distance.max(1)))
                            .expect("a distance is not negative")
                    })))
            } else {
                schema.clone()
            }
        });
        self.schemas = SchemaSet::create(schemas).expect("only a cost changed");
        self
    }
}

/// The coordinates of a cell named `p<x>_<y>`.
fn cell(argument: StepArgument<'_>) -> Option<(u32, u32)> {
    let name = argument.known()?.to_string();
    let (x, y) = name.strip_prefix('p')?.split_once('_')?;
    Some((x.parse().ok()?, y.parse().ok()?))
}

/// Every choice of `size` members of `pool`, in order, as the text of a goal.
fn conjunctions(pool: &[&str], size: usize) -> Vec<String> {
    if size == 0 {
        return vec![String::new()];
    }
    let mut found = Vec::new();
    for (index, first) in pool.iter().enumerate() {
        for rest in conjunctions(&pool[index + 1..], size - 1) {
            found.push(if rest.is_empty() {
                (*first).to_owned()
            } else {
                format!("{first}, {rest}")
            });
        }
    }
    found
}

/// The median time of `runs` calls, and the plan's cost or the failure. A call that fails is not
/// repeated: most failures here last as long as the timeout.
fn time(world: &World, goal: &Goal, options: &PlannerOptions, runs: usize) -> (Duration, String) {
    let mut times = Vec::with_capacity(runs);
    let mut answer = String::new();
    for _ in 0..runs {
        let started = Instant::now();
        let outcome = plan(&world.state, &world.schemas, goal, options);
        times.push(started.elapsed());
        match outcome {
            Ok(success) => answer = format!("cost {}", success.plan().total_cost()),
            Err(failure) => {
                answer = failure.kind().to_string();
                break;
            }
        }
    }
    (median(&mut times), answer)
}

fn median(times: &mut [Duration]) -> Duration {
    times.sort_unstable();
    times[times.len() / 2]
}

fn milliseconds(time: Duration) -> f64 {
    time.as_secs_f64() * 1e3
}

/// Times every goal of `size` objectives from `pool`, and prints a row for each strategy.
fn time_objectives(
    label: &str,
    world: &World,
    pool: &[&str],
    size: usize,
    strategies: &[(StrategyName, PlannerOptions)],
    runs: usize,
) {
    let goals: Vec<Goal> = conjunctions(pool, size)
        .iter()
        .map(|conditions| world.goal(conditions))
        .collect();
    for (name, options) in strategies {
        let mut solved = Vec::new();
        for goal in &goals {
            let (elapsed, answer) = time(world, goal, options, runs);
            if answer.starts_with("cost") {
                solved.push(elapsed);
            }
        }
        let count = solved.len();
        if solved.is_empty() {
            println!(
                "{label}, {size} objectives | {name} | 0 of {} solved",
                goals.len()
            );
            continue;
        }
        println!(
            "{label}, {size} objectives | {name} | {count} of {} solved | median {:.2} ms, worst {:.2} ms",
            goals.len(),
            milliseconds(median(&mut solved)),
            milliseconds(solved[count - 1]),
        );
    }
}

fn main() {
    let runs = if std::env::args().any(|argument| argument == "--test") {
        1
    } else {
        RUNS
    };
    let strategies = [
        PlanningStrategy::Forward,
        PlanningStrategy::ForwardFast,
        PlanningStrategy::backward(),
    ]
    .map(|strategy| {
        let options = PlannerOptions::default()
            .with_strategy(strategy.clone())
            .with_timeout(Some(TIMEOUT));
        (strategy.name(), options)
    });

    let map = World::read("tactics-xl.plant");
    let counted = map.counted().with_moves_priced_by_distance();
    let tactics = map.with_moves_priced_by_distance();
    for size in [2, 3] {
        time_objectives("tactics", &tactics, &OBJECTIVES, size, &strategies, runs);
    }
    // `backward` refuses a model with numbers.
    let forward = &strategies[..2];
    time_objectives(
        "tactics with numbers",
        &counted,
        &COUNTED_OBJECTIVES,
        2,
        forward,
        runs,
    );

    let trees = World::read("scale/trees-300.plant");
    let warehouse = World::read("scale/warehouse-300.plant");
    for (label, world, conditions) in [
        (
            "300 trees, three-part goal",
            &trees,
            "felled(t1), felled(t2), hasFirewood",
        ),
        ("300 items, one delivery", &warehouse, "in(item1, lab)"),
        (
            "300 items, two deliveries",
            &warehouse,
            "in(item1, lab), in(item2, depot)",
        ),
    ] {
        let goal = world.goal(conditions);
        for (name, options) in &strategies {
            let (elapsed, answer) = time(world, &goal, options, runs);
            println!(
                "{label} | {name} | {answer} | {:.2} ms",
                milliseconds(elapsed)
            );
        }
    }

    let limited = warehouse.with_limits(WAREHOUSE_LIMITS);
    for (label, conditions) in LIMITED_GOALS {
        for (model, world) in [("no limits", &warehouse), ("limits", &limited)] {
            let goal = world.goal(conditions);
            for (name, options) in &strategies {
                let (elapsed, answer) = time(world, &goal, options, runs);
                println!(
                    "300 items, {label} | {model} | {name} | {answer} | {:.3} ms",
                    milliseconds(elapsed)
                );
            }
        }
    }
}

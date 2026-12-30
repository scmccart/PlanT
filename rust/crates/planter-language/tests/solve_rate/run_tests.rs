//! Whole runs on scratch copies of the fixture held in memory: the summary is written whatever
//! fails, it does not depend on the number of threads or the order calls complete in, and two
//! configurations are measured apart.

use std::collections::{BTreeMap, HashSet};
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::{Condvar, Mutex};
use std::time::{Duration, Instant};

use planter_planner::PlanningFailureKind::{
    IterationLimitReached, SearchExhausted, StrategyCannotHandleModel,
};
use serde_json::{Value, json};

use crate::fixture::{GoalNames, Snapshot, goal_text, read_fixture};
use crate::planning::{Observation, Outcome, Task, plan_task};
use crate::run::{in_lanes, run_measurement, schedule};
use crate::support::{MemorySink, edit, failed, read, scratch, solved, sound};

const BASELINE: &str = "borrow-and-return/smith.plain.baseline.json";

fn one_at_a_time(tasks: &[Task]) -> Vec<Vec<Observation>> {
    in_lanes(tasks, 1, plan_task)
}

/// Holds each arrival until every one with a higher position has been released, so `count` lanes
/// running at once complete last-started first.
struct Backwards {
    remaining: Mutex<usize>,
    turn: Condvar,
}

impl Backwards {
    fn new(count: usize) -> Self {
        Self {
            remaining: Mutex::new(count),
            turn: Condvar::new(),
        }
    }

    fn release<R>(&self, position: usize, then: impl FnOnce() -> R) -> R {
        let remaining = self.remaining.lock().expect("unpoisoned");
        // The time limit only turns a runner that cannot reach this turn into a failure rather
        // than a hang; no result depends on it.
        let (mut remaining, waited) = self
            .turn
            .wait_timeout_while(remaining, Duration::from_secs(120), |remaining| {
                *remaining != position + 1
            })
            .expect("unpoisoned");
        assert!(!waited.timed_out(), "position {position} was never reached");
        let result = then();
        *remaining -= 1;
        self.turn.notify_all();
        result
    }
}

#[test]
fn a_limit_that_costs_a_goal_or_a_proof_fails_naming_the_goal() {
    // Made-up calls: the plain model solves its first goal and exhausts the others, and the model
    // with limits settles nothing.
    let costly = |tasks: &[Task]| -> Vec<Vec<Observation>> {
        let call = |task: &Task, position: usize| {
            if task.text.contains("\nlimit ") {
                failed(IterationLimitReached)
            } else if position == 0 {
                solved(6)
            } else {
                failed(SearchExhausted)
            }
        };
        tasks
            .iter()
            .map(|task| {
                (0..task.goals.len())
                    .filter_map(|position| call(task, position))
                    .collect()
            })
            .collect()
    };
    let failures = run_measurement(
        &scratch(&["keys.plain", "keys.with-limits"]),
        &costly,
        &mut MemorySink::default(),
    );
    let costs: Vec<&String> = failures
        .iter()
        .filter(|failure| failure.contains("the limits cost"))
        .collect();
    let at = "movement-with-locks/keys.with-limits, configuration default: the limits cost";
    for expected in [
        format!(r#"{at} ["hasGem"]: the plain model solves it"#),
        format!(r#"{at} ["inHall", "inVault"]: the plain model proves it impossible"#),
    ] {
        assert!(costs.contains(&&expected), "{expected}");
    }
    // The one goal solved and the 74 impossible ones, under each of three configurations.
    assert_eq!(costs.len(), 3 * 75);
}

#[test]
fn a_sound_fixture_passes_and_two_runs_give_equal_summaries() {
    let snapshot = scratch(&["smith.plain", "lumberjack.plain"]);
    let mut first = MemorySink::default();
    let mut second = MemorySink::default();
    assert_eq!(
        run_measurement(&snapshot, &one_at_a_time, &mut first),
        [""; 0]
    );
    let four = |tasks: &[Task]| in_lanes(tasks, 4, plan_task);
    assert_eq!(run_measurement(&snapshot, &four, &mut second), [""; 0]);
    assert_eq!(first.text, second.text);
    let text = first.text.expect("a summary was written");
    let summary: Value = serde_json::from_str(&text).expect("the summary is JSON");
    let created = &summary["configurations"][0]["totals"]["nodesCreated"];
    assert!(created.as_u64() > Some(0), "node counts are in the summary");
}

#[test]
fn the_summary_does_not_depend_on_completion_order() {
    let snapshot = scratch(&["smith.plain", "lumberjack.plain", "tactics-m.plain"]);
    let completed = Mutex::new(Vec::new());
    // Every task is in flight at once, and they are handed back last first.
    let backwards = |tasks: &[Task]| {
        let gate = Backwards::new(tasks.len());
        let positions: Vec<usize> = (0..tasks.len()).collect();
        in_lanes(&positions, tasks.len(), |&position| {
            let observations = plan_task(&tasks[position]);
            gate.release(position, || {
                completed.lock().expect("unpoisoned").push(position);
                observations
            })
        })
    };
    let mut forwards = MemorySink::default();
    let mut reversed = MemorySink::default();
    assert_eq!(
        run_measurement(&snapshot, &one_at_a_time, &mut forwards),
        [""; 0]
    );
    assert_eq!(
        run_measurement(&snapshot, &backwards, &mut reversed),
        [""; 0]
    );
    // Three worlds under three configurations.
    assert_eq!(
        *completed.lock().expect("unpoisoned"),
        [8, 7, 6, 5, 4, 3, 2, 1, 0]
    );
    assert_eq!(reversed.text, forwards.text);
}

#[test]
fn lanes_are_limited_and_results_keep_the_order_of_the_items() {
    let (running, most) = (AtomicUsize::new(0), AtomicUsize::new(0));
    // Two lanes each take one item; the second finishes first.
    let gate = Backwards::new(2);
    let results = in_lanes(&[0, 1, 2, 3, 4], 2, |&item: &usize| {
        most.fetch_max(running.fetch_add(1, Ordering::SeqCst) + 1, Ordering::SeqCst);
        // The second waits for the first to be running, so the lanes overlap on a slow machine too.
        let started = Instant::now();
        while item == 1 && running.load(Ordering::SeqCst) < 2 {
            assert!(started.elapsed() < Duration::from_secs(120), "one lane");
            std::thread::yield_now();
        }
        if item < 2 {
            gate.release(item, || {});
        }
        running.fetch_sub(1, Ordering::SeqCst);
        item * 10
    });
    assert_eq!(results, [0, 10, 20, 30, 40]);
    assert_eq!(most.load(Ordering::SeqCst), 2);
    assert_eq!(in_lanes(&[] as &[usize], 4, |&item| item), [0; 0]);
}

#[test]
fn the_tasks_expected_to_run_longest_are_planned_first() {
    let measured = sound(&scratch(&["smith.plain", "lumberjack.plain"]));
    let tasks = schedule(&measured);
    let order: Vec<(&str, &str)> = tasks
        .iter()
        .map(|task| {
            let configuration = &measured.configurations[task.configuration];
            let world = &measured.worlds[task.world];
            (world.world.as_str(), configuration.name.as_str())
        })
        .collect();
    // The planned goals each baseline leaves out: lumberjack 58 under `backward` and 50 under the
    // other two, smith 31 and 18.
    assert_eq!(
        order,
        [
            ("lumberjack.plain", "backward"),
            ("lumberjack.plain", "default"),
            ("lumberjack.plain", "forward-fast"),
            ("smith.plain", "backward"),
            ("smith.plain", "default"),
            ("smith.plain", "forward-fast"),
        ]
    );
}

#[test]
fn a_failing_run_still_writes_its_summary() {
    let snapshot = scratch(&["smith.plain"]);
    let recorded = read(&snapshot, BASELINE);
    let mut passing = MemorySink::default();
    assert_eq!(
        run_measurement(&snapshot, &one_at_a_time, &mut passing),
        [""; 0]
    );

    let goal = recorded
        .split_inclusive('\n')
        .find(|line| line.starts_with("    [") && line.ends_with(",\n"))
        .expect("the baseline lists goals");
    let shorter = recorded.replacen(goal, "", 1);
    let cases = [
        (
            Some(shorter.as_str()),
            "borrow-and-return/smith.plain, configuration default: gained [",
        ),
        (None, "smith.plain.baseline.json: is missing"),
        (Some("{"), "smith.plain.baseline.json: malformed JSON"),
    ];
    for (baseline, expected) in cases {
        let mut sink = MemorySink::default();
        let changed = edit(&snapshot, BASELINE, baseline);
        let failures = run_measurement(&changed, &one_at_a_time, &mut sink);
        assert_eq!(failures.len(), 1, "{failures:?}");
        assert!(failures[0].contains(expected), "{failures:?}");
        assert_eq!(sink.text, passing.text);
    }
}

#[test]
fn a_refusal_fails_the_run_only_in_a_world_without_a_comparison_or_a_sum() {
    let refusing = |tasks: &[Task]| -> Vec<Vec<Observation>> {
        tasks
            .iter()
            .map(|task| {
                let refusal = |_| failed(StrategyCannotHandleModel);
                task.goals.iter().filter_map(refusal).collect()
            })
            .collect()
    };
    let refusals = |world: &str| -> Vec<String> {
        let mut found = run_measurement(&scratch(&[world]), &refusing, &mut MemorySink::default());
        found.retain(|failure| failure.contains("the strategy refuses the world"));
        found
    };
    assert_eq!(refusals("skirmish.plain"), Vec::<String>::new());
    // The other model lists its levels as facts, so it gives no strategy a reason to refuse it.
    let expected = ["default", "forward-fast", "backward"].map(|name| {
        format!(
            "counting-and-thresholds/skirmish.levels-as-facts, configuration {name}: the \
             strategy refuses the world, which holds neither a comparison nor a sum"
        )
    });
    assert_eq!(refusals("skirmish.levels-as-facts"), expected);
}

#[test]
fn backward_refuses_the_skirmish_and_no_other_strategy_does() {
    let mut sink = MemorySink::default();
    let failures = run_measurement(&scratch(&["skirmish.plain"]), &one_at_a_time, &mut sink);
    assert_eq!(failures, Vec::<String>::new());
    let summary: Value = serde_json::from_str(&sink.text.expect("written")).expect("parses");
    let found: Vec<Value> = summary["configurations"]
        .as_array()
        .expect("a list")
        .iter()
        .map(|c| {
            json!([
                c["configuration"],
                c["worlds"][0]["refused"],
                c["totals"]["measured"]
            ])
        })
        .collect();
    assert_eq!(
        found,
        [
            json!(["default", false, 41]),
            json!(["forward-fast", false, 41]),
            json!(["backward", true, 0]),
        ]
    );
}

#[test]
fn a_fixture_that_cannot_be_measured_leaves_no_summary() {
    let mut sink = MemorySink {
        text: Some("from an earlier run".to_string()),
    };
    let broken = edit(&scratch(&["smith.plain"]), "bounds.json", Some("{}"));
    let failures = run_measurement(&broken, &one_at_a_time, &mut sink);
    assert!(failures[0].starts_with("bounds.json: "), "{failures:?}");
    assert_eq!(sink.text, None);
}

/// The goals each of the two configurations solves, by world path.
type SolvedSets = BTreeMap<String, [Vec<GoalNames>; 2]>;

/// Smith and kitchen under two configurations, each world's baseline listing what planning it
/// finds, with those sets and the observations to replay.
fn two_configurations() -> (
    Snapshot,
    SolvedSets,
    impl Fn(&[Task]) -> Vec<Vec<Observation>>,
) {
    let mut snapshot = edit(
        &scratch(&["smith.plain", "kitchen.plain"]),
        "configurations.json",
        Some(
            r#"{ "configurations": [
              { "name": "default", "options": {} },
              { "name": "branch-over-ties", "options": { "strategy": "backward", "branchOverTiedConditions": true } }
            ] }"#,
        ),
    );
    // These worlds have no baseline for the second configuration yet, so the reading has faults
    // but can be measured.
    let measured = read_fixture(&snapshot).measurement.expect("measurable");
    let key = |task: &Task| format!("{task:?}");
    let mut planned = BTreeMap::new();
    let mut sets = SolvedSets::new();
    for entry in schedule(&measured) {
        let calls = plan_task(&entry.task);
        let world = &measured.worlds[entry.world];
        let path = format!("{}/{}", world.kind, world.world);
        sets.entry(path).or_default()[entry.configuration] = entry
            .task
            .goals
            .iter()
            .zip(&calls)
            .filter(|(_, call)| matches!(call.outcome, Outcome::Solved { .. }))
            .map(|(goal, _)| goal.clone())
            .collect();
        planned.insert(key(&entry.task), calls);
    }
    for (path, [first, second]) in &sets {
        let world = path.split('/').nth(1).expect("a path has a world");
        let text = baseline(world, first, second);
        snapshot = edit(&snapshot, &format!("{path}.baseline.json"), Some(&text));
    }
    let replay = move |tasks: &[Task]| {
        tasks
            .iter()
            .map(|task| planned[&key(task)].clone())
            .collect()
    };
    (snapshot, sets, replay)
}

fn baseline(world: &str, first: &[GoalNames], second: &[GoalNames]) -> String {
    json!({ "world": world, "solved": { "default": first, "branch-over-ties": second } })
        .to_string()
}

fn texts(goals: &[GoalNames]) -> HashSet<String> {
    goals.iter().map(|goal| goal_text(goal)).collect()
}

#[test]
fn two_configurations_are_measured_and_pinned_apart() {
    let (snapshot, sets, replay) = two_configurations();
    let mut sink = MemorySink::default();
    assert_eq!(run_measurement(&snapshot, &replay, &mut sink), [""; 0]);
    let summary: Value = serde_json::from_str(&sink.text.expect("written")).expect("JSON");

    // A section for each configuration.
    let sections = summary["configurations"].as_array().expect("a list");
    assert_eq!(sections.len(), 2);
    assert_eq!(sections[0]["options"], json!({}));
    assert_eq!(sections[1]["configuration"], "branch-over-ties");
    assert_eq!(
        sections[1]["options"],
        json!({ "strategy": "backward", "branchOverTiedConditions": true })
    );
    for (c, section) in sections.iter().enumerate() {
        for world in section["worlds"].as_array().expect("a list") {
            let path = format!(
                "{}/{}",
                world["type"].as_str().expect("a type"),
                world["world"].as_str().expect("a world")
            );
            assert_eq!(
                world["solved"].as_u64(),
                u64::try_from(sets[&path][c].len()).ok()
            );
        }
    }

    // Comparisons for each type and the totals, over the goals both solved.
    let both = |path: &str| {
        let [first, second] = &sets[path];
        texts(first).intersection(&texts(second)).count() as u64
    };
    let smith = both("borrow-and-return/smith.plain");
    let kitchen = both("restore-and-toggle/kitchen.plain");
    let comparisons = summary["comparisons"].as_array().expect("a list");
    let counted: Vec<_> = comparisons
        .iter()
        .map(|c| (c["type"].as_str(), c["solvedByEvery"].as_u64()))
        .collect();
    assert_eq!(
        counted,
        [
            (Some("borrow-and-return"), Some(smith)),
            (Some("restore-and-toggle"), Some(kitchen)),
            (None, Some(smith + kitchen)),
        ]
    );
    let [by_default, _] = &sets["borrow-and-return/smith.plain"];
    assert!(smith > 0 && smith < by_default.len() as u64);
    // Over fewer goals than a configuration solved, the sum is below its whole-world count.
    for (c, section) in sections.iter().enumerate() {
        let sum = comparisons[0]["configurations"][c]["nodesExpanded"].as_u64();
        let whole = section["types"][0]["nodesExpanded"].as_u64();
        assert!(sum > Some(0) && sum < whole);
    }
}

#[test]
fn a_goal_in_one_configurations_baseline_and_not_the_others_is_told_apart() {
    let (snapshot, sets, replay) = two_configurations();
    let [by_default, by_ties] = &sets["borrow-and-return/smith.plain"];
    let ties = texts(by_ties);
    let only = by_default
        .iter()
        .find(|goal| !ties.contains(&goal_text(goal)))
        .expect("smith has a goal only `default` solves");
    // Moved to the other configuration's baseline, the goal is gained by one and lost by the
    // other.
    let without: Vec<GoalNames> = by_default.iter().filter(|g| *g != only).cloned().collect();
    let with: Vec<GoalNames> = by_ties.iter().chain([only]).cloned().collect();
    let text = baseline("smith.plain", &without, &with);
    let moved = edit(&snapshot, BASELINE, Some(&text));
    let failures = run_measurement(&moved, &replay, &mut MemorySink::default());
    let at = "borrow-and-return/smith.plain, configuration";
    let goal = goal_text(only);
    assert_eq!(failures.len(), 2, "{failures:?}");
    assert_eq!(failures[0], format!("{at} default: gained {goal}"));
    assert!(
        failures[1].starts_with(&format!("{at} branch-over-ties: lost {goal}: ")),
        "{failures:?}"
    );
}

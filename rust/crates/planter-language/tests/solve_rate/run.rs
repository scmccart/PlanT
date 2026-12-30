//! One run of the measurement: read, plan, summarise, write, and only then report. The two
//! effects, planning (in threads) and writing the summary, are passed in.

use std::sync::Mutex;
use std::sync::atomic::{AtomicUsize, Ordering};

use crate::compare::{Outcomes, REFUSED_WITHOUT_NUMBERS, compare, is_refused, limit_costs};
use crate::fixture::{Answer, Measurement, Snapshot, read_fixture};
use crate::planning::{Observation, Task, guarantees};
use crate::summary::{Observed, broken_acceptance, serialize, summarise};

/// Plans every task and gives the observations of each, in the tasks' order.
pub type Execute<'a> = dyn Fn(&[Task]) -> Vec<Vec<Observation>> + 'a;

/// Where the summary goes. `clear` removes what an earlier run left.
pub trait SummarySink {
    fn clear(&mut self) -> std::io::Result<()>;
    fn write(&mut self, text: &str) -> std::io::Result<()>;
}

/// Runs `run` for each of `items` on at most `lanes` threads, starting them in order. The results
/// are in the order of the items, however the runs complete.
pub fn in_lanes<T: Sync, R: Send>(
    items: &[T],
    lanes: usize,
    run: impl Fn(&T) -> R + Sync,
) -> Vec<R> {
    let next = AtomicUsize::new(0);
    let done = Mutex::new(Vec::with_capacity(items.len()));
    std::thread::scope(|scope| {
        for _ in 0..lanes.max(1).min(items.len()) {
            scope.spawn(|| {
                loop {
                    let index = next.fetch_add(1, Ordering::Relaxed);
                    let Some(item) = items.get(index) else { break };
                    let result = run(item);
                    done.lock()
                        .expect("no lane panics while holding the lock")
                        .push((index, result));
                }
            });
        }
    });
    let mut done = done
        .into_inner()
        .expect("no lane panics while holding the lock");
    done.sort_by_key(|&(index, _)| index);
    done.into_iter().map(|(_, result)| result).collect()
}

/// One world under one configuration: the task, and where its observations belong.
pub struct ScheduledTask {
    pub configuration: usize,
    pub world: usize,
    pub task: Task,
}

/// The tasks of a measurement, the ones expected to run longest first. A call that solves its
/// goal is cheap and one that fails often runs to a bound, so the guess is the number of goals the
/// baseline does not list. The order changes only how long a run takes.
pub fn schedule(measurement: &Measurement) -> Vec<ScheduledTask> {
    let mut tasks: Vec<(usize, ScheduledTask)> = Vec::new();
    for (configuration, chosen) in measurement.configurations.iter().enumerate() {
        for (index, world) in measurement.worlds.iter().enumerate() {
            let goals: Vec<_> = world
                .goals
                .iter()
                .filter(|entry| entry.answer != Answer::HoldsAtStart)
                .map(|entry| entry.goal.clone())
                .collect();
            let listed = world
                .baseline
                .as_ref()
                .and_then(|baseline| baseline.get(&chosen.name))
                .map_or(0, Vec::len);
            let expected = goals.len().saturating_sub(listed);
            tasks.push((
                expected,
                ScheduledTask {
                    configuration,
                    world: index,
                    task: Task {
                        text: world.text.clone(),
                        goals,
                        bounds: measurement.bounds,
                        options: chosen.options,
                    },
                },
            ));
        }
    }
    // The sort is stable, so ties keep the recorded order.
    tasks.sort_by_key(|&(expected, _)| std::cmp::Reverse(expected));
    tasks.into_iter().map(|(_, task)| task).collect()
}

/// Measures `snapshot` and returns every reason the run fails; an empty list is a pass. The
/// summary is written before the failures are returned. No summary is left when the fixture cannot
/// be measured.
pub fn run_measurement(
    snapshot: &Snapshot,
    execute: &Execute<'_>,
    sink: &mut dyn SummarySink,
) -> Vec<String> {
    if let Err(error) = sink.clear() {
        return vec![format!("cannot remove the earlier summary: {error}")];
    }
    let reading = read_fixture(snapshot);
    let mut failures = reading.faults;
    let Some(measurement) = reading.measurement else {
        return failures;
    };

    let scheduled = schedule(&measurement);
    let tasks: Vec<Task> = scheduled.iter().map(|entry| entry.task.clone()).collect();
    let results = execute(&tasks);
    assert_eq!(
        results.len(),
        tasks.len(),
        "runner bug: a result for each task"
    );
    let mut observed: Observed =
        vec![vec![Outcomes::new(); measurement.worlds.len()]; measurement.configurations.len()];
    for (entry, result) in scheduled.iter().zip(results) {
        // Spread the observations back over every measured goal, leaving the unplanned ones empty.
        let mut calls = result.into_iter();
        observed[entry.configuration][entry.world] = measurement.worlds[entry.world]
            .goals
            .iter()
            .map(|goal| match goal.answer {
                Answer::HoldsAtStart => None,
                _ => Some(calls.next().expect("runner bug: a call for each goal")),
            })
            .collect();
    }
    let summary = summarise(&measurement, &observed);
    if let Err(error) = sink.write(&serialize(&summary)) {
        failures.push(format!("cannot write the summary: {error}"));
    }
    failures.extend(broken_acceptance(&summary));

    for (configuration, outcomes) in measurement.configurations.iter().zip(&observed) {
        let name = &configuration.name;
        let promised = guarantees(configuration.options);
        for (world, answers) in measurement.worlds.iter().zip(outcomes) {
            let baseline = world
                .baseline
                .as_ref()
                .and_then(|baseline| baseline.get(name));
            let baseline = baseline.map(Vec::as_slice);
            let mut found = compare(promised, &world.goals, baseline, answers);
            if is_refused(answers) && !world.uses_numbers {
                found.push(REFUSED_WITHOUT_NUMBERS.to_string());
            }
            let plain = measurement.worlds.iter().position(|other| {
                other.kind == world.kind && other.problem == world.problem && other.model == "plain"
            });
            if let Some(plain) = plain.filter(|_| world.model == "with-limits") {
                found.extend(limit_costs(
                    (&measurement.worlds[plain].goals, &outcomes[plain]),
                    (&world.goals, answers),
                ));
            }
            for failure in found {
                failures.push(format!(
                    "{}/{}, configuration {name}: {failure}",
                    world.kind, world.world
                ));
            }
        }
    }
    failures
}

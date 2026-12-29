// One run of the measurement: read, plan, summarise, write, and only then report. The two effects,
// planning (in workers or in process) and writing the summary, are passed in.

import {
  compare,
  isRefused,
  limitCosts,
  type Outcomes,
  REFUSED_WITHOUT_NUMBERS,
} from "./compare.ts";
import { type FixtureSnapshot, type Measurement, readFixture } from "./fixture.ts";
import { guarantees, type Observation, type PlanningTask } from "./planning.ts";
import { brokenAcceptance, serializeSummary, summarise } from "./summary.ts";

/** Plans every task and gives the observations of each, in the tasks' order. */
export type Execute = (tasks: ReadonlyArray<PlanningTask>) => Promise<Observation[][]>;

/** Where the summary goes. `clear` removes what an earlier run left. */
export interface SummarySink {
  clear(): void;
  write(text: string): void;
}

/**
 * Runs `run` for each of `items`, at most `lanes` at a time, starting them in order. The results
 * are in the order of the items, however the runs complete.
 */
export async function inLanes<T, R>(
  items: ReadonlyArray<T>,
  lanes: number,
  run: (item: T) => Promise<R>,
): Promise<R[]> {
  const results: R[] = new Array<R>(items.length);
  let next = 0;
  const lane = async (): Promise<void> => {
    while (next < items.length) {
      const index = next++;
      results[index] = await run(items[index]);
    }
  };
  await Promise.all(Array.from({ length: Math.min(Math.max(lanes, 1), items.length) }, lane));
  return results;
}

/** One world under one configuration: the task, and where its observations belong. */
export interface ScheduledTask {
  readonly configuration: number;
  readonly world: number;
  readonly task: PlanningTask;
}

/**
 * The tasks of a measurement, the ones expected to run longest first. A call that solves its goal
 * is cheap and one that fails often runs to a bound, so the guess is the number of goals the
 * baseline does not list. The order changes only how long a run takes.
 */
export function schedule(measurement: Measurement): ScheduledTask[] {
  const tasks = measurement.configurations.flatMap(({ name, options }, configuration) =>
    measurement.worlds.map((world, index) => {
      const goals = world.goals
        .filter((entry) => entry.answer !== "holdsAtStart")
        .map((entry) => entry.goal);
      const scheduled = {
        configuration,
        world: index,
        task: { text: world.text, goals, options: { ...measurement.bounds, ...options } },
      };
      return { scheduled, expected: goals.length - (world.baseline?.get(name)?.length ?? 0) };
    }),
  );
  // The sort is stable, so ties keep the recorded order.
  return tasks.sort((a, b) => b.expected - a.expected).map(({ scheduled }) => scheduled);
}

/**
 * Measures `snapshot` and returns every reason the run fails; an empty list is a pass. The summary
 * is written before the failures are returned. No summary is left when the fixture cannot be
 * measured.
 */
export async function runMeasurement(
  snapshot: FixtureSnapshot,
  execute: Execute,
  sink: SummarySink,
): Promise<string[]> {
  sink.clear();
  const { measurement, faults } = readFixture(snapshot);
  if (measurement === undefined) return [...faults];

  const tasks = schedule(measurement);
  const results = await execute(tasks.map(({ task }) => task));
  const observed: Outcomes[][] = measurement.configurations.map(() => []);
  for (const [position, { configuration, world }] of tasks.entries()) {
    // Spread the observations back over every measured goal, leaving the unplanned ones empty.
    let next = 0;
    observed[configuration][world] = measurement.worlds[world].goals.map((entry) =>
      entry.answer === "holdsAtStart" ? undefined : results[position][next++],
    );
  }
  const summary = summarise(measurement, observed);
  sink.write(serializeSummary(summary));

  const failures = [...faults];
  for (const configuration of summary.configurations) {
    const broken = brokenAcceptance(configuration);
    if (broken !== undefined) failures.push(broken);
  }
  for (const [c, { name, options }] of measurement.configurations.entries()) {
    const promised = guarantees(options);
    for (const [w, world] of measurement.worlds.entries()) {
      const found = compare(promised, world.goals, world.baseline?.get(name), observed[c][w]);
      if (isRefused(observed[c][w]) && !world.usesNumbers) found.push(REFUSED_WITHOUT_NUMBERS);
      for (const failure of found) {
        failures.push(`${world.type}/${world.world}, configuration ${name}: ${failure}`);
      }
      if (world.model !== "with-limits") continue;
      const p = measurement.worlds.findIndex(
        (other) =>
          other.type === world.type && other.problem === world.problem && other.model === "plain",
      );
      if (p < 0) continue;
      const costs = limitCosts(
        { goals: measurement.worlds[p].goals, outcomes: observed[c][p] },
        { goals: world.goals, outcomes: observed[c][w] },
      );
      for (const cost of costs) {
        failures.push(`${world.type}/${world.world}, configuration ${name}: ${cost}`);
      }
    }
  }
  return failures;
}

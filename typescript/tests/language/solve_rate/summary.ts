// The summary (`fixtures/solve-rate/README.md`, "The summary"), as a pure function of what was
// measured and what was observed. All three ports write the same JSON value, so the order rules
// and the zero counts matter. No time is written.

import type { PlanningFailureKind } from "../../../src/planner/mod.ts";
import { isRefused, type Outcomes } from "./compare.ts";
import {
  type Bounds,
  byName,
  type ConfigurationOptions,
  type GoalNames,
  type Measurement,
  type WorldCase,
} from "./fixture.ts";

/**
 * Every failure kind a call here can end with: it is never cancelled, and a world states no false
 * limit.
 */
export type CountedFailureKind = Exclude<PlanningFailureKind, "cancelled" | "limitBroken">;

export interface Counts {
  readonly measured: number;
  readonly solvable: number;
  readonly solved: number;
  readonly solvedAtLeastCost: number;
  readonly solvableExhausted: number;
  readonly impossible: number;
  readonly impossibleReportedAsFailure: number;
  readonly impossibleExhausted: number;
  readonly invalidPlans: number;
  readonly failures: Readonly<Record<CountedFailureKind, number>>;
  readonly nodesExpanded: number;
  readonly nodesCreated: number;
}

export interface WorldSummary extends Counts {
  readonly world: string;
  readonly type: string;
  readonly problem: string;
  readonly model: string;
  readonly refused: boolean;
}

export interface TypeSummary extends Counts {
  readonly type: string;
}

export interface ModelSummary {
  readonly model: string;
  readonly refused: boolean;
  readonly solved: number;
  readonly impossibleExhausted: number;
  readonly impossibleAtBound: number;
}

export interface ProblemSummary {
  readonly problem: string;
  readonly type: string;
  readonly sharedGoals: number;
  readonly solvableShared: number;
  readonly models: ReadonlyArray<ModelSummary>;
}

/** The solvable and impossible goals of the plain worlds of the acceptance problems. */
export interface Acceptance {
  readonly solvable: number;
  readonly solved: number;
  readonly impossible: number;
  readonly impossibleExhausted: number;
}

export interface ConfigurationSummary {
  readonly configuration: string;
  readonly options: ConfigurationOptions;
  readonly worlds: ReadonlyArray<WorldSummary>;
  readonly types: ReadonlyArray<TypeSummary>;
  readonly problems: ReadonlyArray<ProblemSummary>;
  readonly acceptance: Acceptance;
  readonly totals: Counts;
}

export interface Comparison {
  readonly type: string | null;
  readonly solvable: number;
  readonly solvedByEvery: number;
  readonly configurations: ReadonlyArray<{
    readonly configuration: string;
    readonly nodesExpanded: number;
    readonly nodesCreated: number;
  }>;
}

export interface Summary {
  readonly bounds: Bounds;
  readonly configurations: ReadonlyArray<ConfigurationSummary>;
  readonly comparisons: ReadonlyArray<Comparison>;
}

/** The observed outcomes, as `observed[configuration][world]` in the measurement's order. */
export type Observed = ReadonlyArray<ReadonlyArray<Outcomes>>;

const PLAIN = "plain";

/** The problems whose plain worlds every goal is to be answered in. */
const ACCEPTANCE_PROBLEMS: ReadonlyArray<string> = [
  "lumberjack",
  "kitchen",
  "smith",
  "blocks",
  "courier",
  "keys",
  "skirmish",
];

/** The configuration the acceptance rule binds. */
const ACCEPTED = "default";

function acceptanceOf(plain: ReadonlyArray<WorldSummary>): Acceptance {
  const counted = sum(plain.filter((world) => ACCEPTANCE_PROBLEMS.includes(world.problem)));
  return {
    solvable: counted.solvable,
    solved: counted.solved,
    impossible: counted.impossible,
    impossibleExhausted: counted.impossibleExhausted,
  };
}

/**
 * Why a configuration's acceptance counts fail the run. Only the default is bound by them: it has
 * to solve every solvable goal and report every impossible one as exhausted.
 */
export function brokenAcceptance({
  configuration,
  acceptance,
}: ConfigurationSummary): string | undefined {
  const { solvable, solved, impossible, impossibleExhausted } = acceptance;
  if (configuration !== ACCEPTED) return undefined;
  if (solved === solvable && impossibleExhausted === impossible) return undefined;
  return (
    `configuration ${configuration} solves ${solved} of ${solvable} solvable goals and reports ` +
    `${impossibleExhausted} of ${impossible} impossible goals as exhausted in the plain worlds ` +
    `of ${ACCEPTANCE_PROBLEMS.join(", ")}: it has to do so for all`
  );
}

function countsOf(world: WorldCase, outcomes: Outcomes): Counts {
  const failures: Record<CountedFailureKind, number> = {
    searchExhausted: 0,
    iterationLimitReached: 0,
    nodeLimitReached: 0,
    timeoutReached: 0,
    ungroundPlanStep: 0,
    strategyCannotHandleModel: 0,
    groundStepLimitReached: 0,
  };
  const counts = {
    measured: world.goals.length,
    solvable: 0,
    solved: 0,
    solvedAtLeastCost: 0,
    solvableExhausted: 0,
    impossible: 0,
    impossibleReportedAsFailure: 0,
    impossibleExhausted: 0,
    invalidPlans: 0,
    failures,
    nodesExpanded: 0,
    nodesCreated: 0,
  };
  for (const [position, entry] of world.goals.entries()) {
    if (entry.answer === "solvable") counts.solvable += 1;
    if (entry.answer === "impossible") counts.impossible += 1;
    const observation = outcomes[position];
    if (entry.answer === "holdsAtStart" || observation === undefined) continue;
    counts.nodesExpanded += observation.nodesExpanded;
    counts.nodesCreated += observation.nodesCreated;
    if (observation.kind === "invalidPlan") counts.invalidPlans += 1;
    if (observation.kind === "failed") {
      const kind = observation.failureKind;
      if (kind === "cancelled") throw new Error("runner bug: a call cancelled");
      if (kind === "limitBroken") throw new Error("a world states a false limit");
      failures[kind] += 1;
    }
    const exhausted =
      observation.kind === "failed" && observation.failureKind === "searchExhausted";
    if (entry.answer === "solvable") {
      if (observation.kind === "solved") {
        counts.solved += 1;
        if (observation.cost === entry.leastCost) counts.solvedAtLeastCost += 1;
      }
      if (exhausted) counts.solvableExhausted += 1;
    } else {
      if (observation.kind === "failed") counts.impossibleReportedAsFailure += 1;
      if (exhausted) counts.impossibleExhausted += 1;
    }
  }
  return counts;
}

function sum(all: ReadonlyArray<Counts>): Counts {
  const total = (read: (counts: Counts) => number): number =>
    all.reduce((running, counts) => running + read(counts), 0);
  return {
    measured: total((c) => c.measured),
    solvable: total((c) => c.solvable),
    solved: total((c) => c.solved),
    solvedAtLeastCost: total((c) => c.solvedAtLeastCost),
    solvableExhausted: total((c) => c.solvableExhausted),
    impossible: total((c) => c.impossible),
    impossibleReportedAsFailure: total((c) => c.impossibleReportedAsFailure),
    impossibleExhausted: total((c) => c.impossibleExhausted),
    invalidPlans: total((c) => c.invalidPlans),
    failures: {
      searchExhausted: total((c) => c.failures.searchExhausted),
      iterationLimitReached: total((c) => c.failures.iterationLimitReached),
      nodeLimitReached: total((c) => c.failures.nodeLimitReached),
      timeoutReached: total((c) => c.failures.timeoutReached),
      ungroundPlanStep: total((c) => c.failures.ungroundPlanStep),
      strategyCannotHandleModel: total((c) => c.failures.strategyCannotHandleModel),
      groundStepLimitReached: total((c) => c.failures.groundStepLimitReached),
    },
    nodesExpanded: total((c) => c.nodesExpanded),
    nodesCreated: total((c) => c.nodesCreated),
  };
}

/** A goal's set of pool names: two models may write their pools in different orders. */
function setKey(goal: GoalNames): string {
  return JSON.stringify([...goal].sort(byName));
}

/** The models of one problem, `plain` first and the rest by name. */
function modelOrder(a: WorldCase, b: WorldCase): number {
  if (a.model === b.model) return 0;
  if (a.model === PLAIN) return -1;
  if (b.model === PLAIN) return 1;
  return byName(a.model, b.model);
}

interface Measured {
  readonly world: WorldCase;
  readonly outcomes: Outcomes;
}

function problemSummary(models: ReadonlyArray<Measured>): ProblemSummary {
  const [base] = models;
  const keys = models.map(({ world }) => new Set(world.goals.map((entry) => setKey(entry.goal))));
  const shared = base.world.goals.filter((entry) => keys.every((k) => k.has(setKey(entry.goal))));
  const sharedKeys = new Set(shared.map((entry) => setKey(entry.goal)));
  return {
    problem: base.world.problem,
    type: base.world.type,
    sharedGoals: shared.length,
    solvableShared: shared.filter((entry) => entry.answer === "solvable").length,
    models: models.map(({ world, outcomes }) => {
      let solved = 0;
      let impossibleExhausted = 0;
      let impossibleAtBound = 0;
      for (const [position, entry] of world.goals.entries()) {
        const observation = outcomes[position];
        if (!sharedKeys.has(setKey(entry.goal))) continue;
        if (entry.answer === "solvable" && observation?.kind === "solved") solved += 1;
        if (entry.answer !== "impossible" || observation?.kind !== "failed") continue;
        if (observation.failureKind === "searchExhausted") impossibleExhausted += 1;
        if (
          observation.failureKind === "iterationLimitReached" ||
          observation.failureKind === "nodeLimitReached" ||
          observation.failureKind === "timeoutReached" ||
          observation.failureKind === "groundStepLimitReached"
        ) {
          impossibleAtBound += 1;
        }
      }
      const refused = isRefused(outcomes);
      return { model: world.model, refused, solved, impossibleExhausted, impossibleAtBound };
    }),
  };
}

function configurationSummary(
  measurement: Measurement,
  index: number,
  observed: ReadonlyArray<Outcomes>,
): ConfigurationSummary {
  const { name, options } = measurement.configurations[index];
  // The measurement's worlds are already ordered by type and then by world name.
  const measured = measurement.worlds.map((world, w) => ({ world, outcomes: observed[w] }));
  const worlds = measured.map(({ world, outcomes }) => ({
    world: world.world,
    type: world.type,
    problem: world.problem,
    model: world.model,
    refused: isRefused(outcomes),
    ...countsOf(world, outcomes),
  }));
  const plain = worlds.filter((world) => world.model === PLAIN);
  // The goals of a refused world were not tried, so they are not counted as missed.
  const tried = plain.filter((world) => !world.refused);
  const types = [...new Set(plain.map((world) => world.type))].sort(byName).map((type) => ({
    type,
    ...sum(tried.filter((world) => world.type === type)),
  }));

  const problems = new Map<string, Measured[]>();
  for (const entry of measured) {
    const key = JSON.stringify([entry.world.type, entry.world.problem]);
    problems.set(key, [...(problems.get(key) ?? []), entry]);
  }
  const several = [...problems.values()]
    .filter((models) => models.length > 1)
    .sort(
      ([a], [b]) => byName(a.world.type, b.world.type) || byName(a.world.problem, b.world.problem),
    )
    .map((models) => problemSummary([...models].sort((a, b) => modelOrder(a.world, b.world))));

  return {
    configuration: name,
    options,
    worlds,
    types,
    problems: several,
    acceptance: acceptanceOf(plain),
    totals: sum(tried),
  };
}

/**
 * The configurations compared on the solvable goals of plain models that every one of them solved.
 * One entry for each type and then one for the totals; empty when there is one configuration.
 */
function comparisons(measurement: Measurement, observed: Observed): Comparison[] {
  if (measurement.configurations.length < 2) return [];
  const plain = measurement.worlds
    .map((world, index) => ({ world, index }))
    .filter(({ world }) => world.model === PLAIN);
  const types = [...new Set(plain.map(({ world }) => world.type))].sort(byName);
  return [...types, null].map((type) => {
    let solvable = 0;
    let solvedByEvery = 0;
    const sums = measurement.configurations.map(({ name }) => ({
      configuration: name,
      nodesExpanded: 0,
      nodesCreated: 0,
    }));
    for (const { world, index } of plain) {
      if (type !== null && world.type !== type) continue;
      for (const [position, entry] of world.goals.entries()) {
        if (entry.answer !== "solvable") continue;
        solvable += 1;
        const calls = observed.map((configuration) => configuration[index][position]);
        if (!calls.every((call) => call?.kind === "solved")) continue;
        solvedByEvery += 1;
        for (const [c, call] of calls.entries()) {
          sums[c].nodesExpanded += call?.nodesExpanded ?? 0;
          sums[c].nodesCreated += call?.nodesCreated ?? 0;
        }
      }
    }
    return { type, solvable, solvedByEvery, configurations: sums };
  });
}

/** The summary of one run. */
export function summarise(measurement: Measurement, observed: Observed): Summary {
  return {
    bounds: measurement.bounds,
    configurations: measurement.configurations.map((_, index) =>
      configurationSummary(measurement, index, observed[index]),
    ),
    comparisons: comparisons(measurement, observed),
  };
}

/** The summary file's text. */
export function serializeSummary(summary: Summary): string {
  return `${JSON.stringify(summary, null, 2)}\n`;
}

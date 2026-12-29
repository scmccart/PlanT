/**
 * The host strategies: ways a host can call the planner, measured with the TypeScript port on the
 * plain model of each problem and recorded beside it (openspec change
 * `modelling-guide-by-world-type`, design decision D4).
 *
 * Like `baseline.ts` this module calls the planner, and the oracle and the world never reach it.
 * Everything here is a pure function of a {@link FixtureSnapshot}, and no outcome depends on the
 * clock.
 *
 * @module
 */

import { type factStore, planner } from "../../../typescript/src/mod.ts";
import {
  BOUNDS_FILE,
  type Bounds,
  CONFIGURATIONS_FILE,
  type ConfigurationOptions,
  DEFAULT_CONFIGURATION,
  parseBounds,
  parseConfigurations,
} from "./configuration.ts";
import { optionsFor } from "./baseline.ts";
import {
  analyse,
  type FileWrite,
  type FixtureSnapshot,
  PLAIN,
  REPORTED_MODELS,
  sameBytes,
  STRATEGIES_SUFFIX,
} from "./fixture.ts";
import type { ReferenceGoal } from "./reference.ts";
import { type Violation, type WorldId, worldName, worldPath } from "./violation.ts";
import type { MeasuredGoal, World } from "./world.ts";

/** One host strategy: its name, and what the host does. */
export type HostStrategy =
  /** One call that sets `options`. */
  | {
      readonly name: string;
      readonly kind: "oneCall";
      readonly options: ConfigurationOptions;
    }
  /** One call for each condition, each from the state the plans before it leave. */
  | {
      readonly name: string;
      readonly kind: "oneConditionAtATime";
      readonly options: ConfigurationOptions;
    };

/**
 * The host strategies the fixture's README defines, in the order they are recorded. Each is a way of
 * getting more out of the `backward` search, and names it.
 */
export const HOST_STRATEGIES: readonly HostStrategy[] = [
  {
    name: "one-condition-at-a-time",
    kind: "oneConditionAtATime",
    options: { strategy: "backward" },
  },
  {
    name: "plan-length-limit",
    kind: "oneCall",
    options: { strategy: "backward", maxPlanLength: 10 },
  },
  {
    name: "branch-over-tied-conditions",
    kind: "oneCall",
    options: { strategy: "backward", branchOverTiedConditions: true },
  },
];

/** What one call for each goal gives under a configuration, summed over a world's goals. */
export interface Figures {
  /** How many goals it found a plan for. */
  readonly solved: number;
  /** How many of those plans have the least cost. */
  readonly leastCost: number;
  /** How many impossible goals it reported as exhausted. */
  readonly impossibleExhausted: number;
  /** How many nodes it expanded, over every goal it planned. */
  readonly nodesExpanded: number;
}

/** The figures in the order they are recorded. */
const FIGURES = ["solved", "leastCost", "impossibleExhausted", "nodesExpanded"] as const;

/** What the figures of a configuration are when its strategy refuses the world. */
export const REFUSED = "refused";

/** What a configuration gives on a world: its figures, or {@link REFUSED}. */
export type Reported = Figures | typeof REFUSED;

/** What the strategies did on one world. */
export interface StrategyResult {
  /** The world's name. */
  readonly world: string;
  /** What each recorded configuration gives, by its name, in the recorded order. */
  readonly configurations: Readonly<Record<string, Reported>>;
  /** The goals each strategy solved, by its name, in the reference's order. */
  readonly solved: Readonly<Record<string, readonly (readonly string[])[]>>;
}

/** How one strategy fared on one world. */
export interface StrategyRun {
  /** The world planned. */
  readonly world: WorldId;
  /** The strategy's name. */
  readonly strategy: string;
  /** How many goals were tried: the measured goals that do not hold at the start. */
  readonly planned: number;
  /** How many of them were solved. */
  readonly solved: number;
  /** Whether the planner refused the world, so that no goal was tried. */
  readonly refused: boolean;
}

/** What `strategies` is to write, and what it could not do. */
export interface StrategyMeasurement {
  /** How many worlds were measured: the ones of a reported model. */
  readonly worlds: number;
  /** One entry for each world and strategy, in order. */
  readonly runs: readonly StrategyRun[];
  /** The result files whose recorded bytes are missing or differ. */
  readonly writes: readonly FileWrite[];
  /** How many result files are already current. */
  readonly unchanged: number;
  /** Every broken rule of the fixture, and every plan the reference contradicts. */
  readonly violations: readonly Violation[];
}

/** What trying one goal gave: the cost of reaching it, no plan, or a plan that does not hold up. */
type Attempt =
  | { readonly kind: "solved"; readonly cost: number }
  | { readonly kind: "unsolved"; readonly refused?: boolean }
  | { readonly kind: "invalid"; readonly detail: string };

const UNSOLVED: Attempt = { kind: "unsolved" };

/**
 * Plans each group of conditions in turn, each from the state the plans before it leave, and
 * accepts the result only when the last state satisfies every condition of `goal`. One group
 * holding the whole goal is a single call.
 */
function attempt(
  world: World,
  goal: MeasuredGoal,
  groups: readonly (readonly MeasuredGoal["conditions"][number][])[],
  options: planner.PlannerOptions,
): Attempt {
  let state: factStore.State = world.start;
  let cost = 0;
  for (const conditions of groups) {
    const outcome = planner.plan(state, world.schemas, planner.Goal.of(conditions), options);
    if (outcome.kind !== "success") {
      return { kind: "unsolved", refused: outcome.failureKind === "strategyCannotHandleModel" };
    }
    const validity = outcome.plan.validate(state);
    if (validity.kind !== "valid") return { kind: "invalid", detail: validity.kind };
    const trace = outcome.plan.simulate(state);
    if (!trace.ok) return { kind: "invalid", detail: "a step does not apply" };
    state = trace.value.finalState;
    cost += outcome.plan.totalCost.value;
  }
  const holds = planner.Goal.of(goal.conditions).isSatisfiedBy(state) !== undefined;
  return holds ? { kind: "solved", cost } : UNSOLVED;
}

/** The goals of one world a strategy solves, and every plan the reference contradicts. */
function measure(
  id: WorldId,
  world: World,
  goals: readonly ReferenceGoal[],
  strategy: HostStrategy,
  options: planner.PlannerOptions,
): {
  readonly solved: (readonly string[])[];
  readonly refused: boolean;
  readonly violations: Violation[];
} {
  const measured = world.measuredGoals();
  const solved: (readonly string[])[] = [];
  let refused = false;
  const violations: Violation[] = [];
  for (const [position, entry] of goals.entries()) {
    if (entry.answer === "holdsAtStart") continue;
    const goal = measured[position];
    const groups =
      strategy.kind === "oneCall"
        ? [goal.conditions]
        : goal.conditions.map((condition) => [condition]);
    const result = attempt(world, goal, groups, options);
    const at = { world: id, configuration: strategy.name, goal: entry.goal };
    if (result.kind === "unsolved") refused ||= result.refused === true;
    if (result.kind === "invalid") {
      violations.push({ rule: "invalidPlanReturned", ...at, detail: result.detail });
    } else if (result.kind === "solved") {
      if (entry.answer === "impossible") violations.push({ rule: "planForImpossibleGoal", ...at });
      else if (result.cost < entry.leastCost) {
        violations.push({
          rule: "planBelowLeastCost",
          ...at,
          cost: result.cost,
          leastCost: entry.leastCost,
        });
      } else solved.push(entry.goal);
    }
  }
  return { solved, refused, violations };
}

/**
 * What one call with `options` for each goal gives. `baseline` is the command that holds the plans
 * to the reference, so this only counts.
 */
function figuresOf(
  world: World,
  goals: readonly ReferenceGoal[],
  options: planner.PlannerOptions,
): Reported {
  const measured = world.measuredGoals();
  const sum = { solved: 0, leastCost: 0, impossibleExhausted: 0, nodesExpanded: 0 };
  for (const [position, entry] of goals.entries()) {
    if (entry.answer === "holdsAtStart") continue;
    const goal = planner.Goal.of(measured[position].conditions);
    const outcome = planner.plan(world.start, world.schemas, goal, options);
    sum.nodesExpanded += outcome.diagnostics.nodesExpanded;
    if (outcome.kind === "success") {
      if (entry.answer !== "solvable") continue;
      sum.solved += 1;
      if (outcome.plan.totalCost.value === entry.leastCost) sum.leastCost += 1;
    } else if (outcome.failureKind === "strategyCannotHandleModel") {
      // The model is what it refuses, so it refuses every goal.
      return REFUSED;
    } else if (entry.answer === "impossible" && outcome.failureKind === "searchExhausted") {
      sum.impossibleExhausted += 1;
    }
  }
  return sum;
}

/** The text of a result file: one goal on each line, after the baseline file's layout. */
export function serializeStrategies(result: StrategyResult): string {
  const blocks = Object.entries(result.solved).map(([name, goals]) => {
    const body = goals
      .map((goal) => `    [${goal.map((part) => JSON.stringify(part)).join(", ")}]`)
      .join(",\n");
    return `    ${JSON.stringify(name)}: ${goals.length === 0 ? "[]" : `[\n${body.replaceAll(/^/gm, "  ")}\n    ]`}`;
  });
  const figures = Object.entries(result.configurations).map(
    ([name, each]) =>
      `    ${JSON.stringify(name)}: ` +
      (each === REFUSED
        ? JSON.stringify(REFUSED)
        : `{ ${FIGURES.map((key) => `"${key}": ${each[key]}`).join(", ")} }`),
  );
  const solved = blocks.length === 0 ? "{}" : `{\n${blocks.join(",\n")}\n  }`;
  return (
    `{\n  "world": ${JSON.stringify(result.world)},\n` +
    `  "configurations": {\n${figures.join(",\n")}\n  },\n` +
    `  "solved": ${solved}\n}\n`
  );
}

function isNames(value: unknown): value is readonly string[] {
  return Array.isArray(value) && value.every((name) => typeof name === "string");
}

function isReported(value: unknown): value is Reported {
  return (
    value === REFUSED ||
    (typeof value === "object" &&
      value !== null &&
      Object.keys(value).join() === FIGURES.join() &&
      Object.values(value).every((count) => typeof count === "number"))
  );
}

function isReportedByName(value: unknown): value is Readonly<Record<string, Reported>> {
  return typeof value === "object" && value !== null && Object.values(value).every(isReported);
}

/** Reads a result file, or gives `undefined` when it is not one. */
export function parseStrategies(bytes: Uint8Array): StrategyResult | undefined {
  let value: unknown;
  try {
    value = JSON.parse(new TextDecoder("utf-8", { fatal: true }).decode(bytes));
  } catch {
    return undefined;
  }
  if (typeof value !== "object" || value === null) return undefined;
  if (Object.keys(value).join() !== "world,configurations,solved") return undefined;
  const { world, configurations, solved } = value as Record<string, unknown>;
  if (typeof world !== "string" || !isReportedByName(configurations)) return undefined;
  if (typeof solved !== "object" || solved === null) return undefined;
  const lists: Record<string, readonly (readonly string[])[]> = {};
  for (const [name, goals] of Object.entries(solved)) {
    if (!Array.isArray(goals) || !goals.every(isNames)) return undefined;
    lists[name] = goals;
  }
  return { world, configurations, solved: lists };
}

/** The recorded result file of the world `id`, when there is one. */
export function recordedStrategies(snapshot: FixtureSnapshot, id: WorldId): Uint8Array | undefined {
  return snapshot.folders
    .find((folder) => folder.name === id.type)
    ?.files.find((file) => file.name === `${worldName(id)}${STRATEGIES_SUFFIX}`)?.bytes;
}

function callOptions(bounds: Bounds, options: ConfigurationOptions): planner.PlannerOptions {
  const made = optionsFor(bounds, { name: DEFAULT_CONFIGURATION, options });
  if (!made.ok) throw new Error("solve-rate bug: a host strategy sets an option value it may not");
  return made.options;
}

/**
 * The `strategies` command as a function: tries every measured goal of every plain world with each
 * host strategy and counts what each recorded configuration gives, for the modelling guide's tables.
 * The other reported models get the counts and no host strategy. It gives the result files whose recorded
 * bytes are missing or differ. A world whose reference a plan contradicts gets no file.
 */
export function measureStrategies(snapshot: FixtureSnapshot): StrategyMeasurement {
  const analysis = analyse(snapshot);
  const violations: Violation[] = [...analysis.violations];
  const bounds = parseBounds(snapshot.files.find((file) => file.name === BOUNDS_FILE)?.bytes);
  const configurations = parseConfigurations(
    snapshot.files.find((file) => file.name === CONFIGURATIONS_FILE)?.bytes,
  );
  if (!bounds.ok || !configurations.ok) {
    if (!bounds.ok) violations.push(...bounds.error);
    if (!configurations.ok) violations.push(...configurations.error);
    return { worlds: 0, runs: [], writes: [], unchanged: 0, violations };
  }

  const encoder = new TextEncoder();
  const runs: StrategyRun[] = [];
  const writes: FileWrite[] = [];
  let worlds = 0;
  let unchanged = 0;
  for (const { id, world, reference } of analysis.worlds) {
    if (!REPORTED_MODELS.includes(id.model)) continue;
    if (world === undefined || reference === undefined) continue;
    worlds += 1;
    const solved: Record<string, readonly (readonly string[])[]> = {};
    let contradicted = false;
    // The other reported models are compared with the plain one by their figures alone.
    for (const strategy of id.model === PLAIN ? HOST_STRATEGIES : []) {
      const options = callOptions(bounds.value, strategy.options);
      const result = measure(id, world, reference.goals, strategy, options);
      solved[strategy.name] = result.solved;
      violations.push(...result.violations);
      contradicted ||= result.violations.length > 0;
      runs.push({
        world: id,
        strategy: strategy.name,
        planned: reference.goals.filter((goal) => goal.answer !== "holdsAtStart").length,
        solved: result.solved.length,
        refused: result.refused,
      });
    }
    if (contradicted) continue;
    const figures = Object.fromEntries(
      configurations.value.map(({ name, options }) => [
        name,
        figuresOf(world, reference.goals, callOptions(bounds.value, options)),
      ]),
    );
    const bytes = encoder.encode(
      serializeStrategies({ world: worldName(id), configurations: figures, solved }),
    );
    const recorded = recordedStrategies(snapshot, id);
    if (recorded !== undefined && sameBytes(recorded, bytes)) unchanged += 1;
    else writes.push({ path: `${worldPath(id)}${STRATEGIES_SUFFIX}`, bytes });
  }
  return { worlds, runs, writes, unchanged, violations };
}

/**
 * What is out of date in the recorded results, one sentence for each fault, given what
 * {@link measureStrategies} would write. Each names the world, and the strategies that differ.
 */
export function staleStrategies(snapshot: FixtureSnapshot, writes: readonly FileWrite[]): string[] {
  return writes.map(({ path, bytes }) => {
    const [type, name] = path.split("/");
    const recorded = snapshot.folders
      .find((folder) => folder.name === type)
      ?.files.find((file) => file.name === name)?.bytes;
    if (recorded === undefined) return `${path}: the world has no recorded result`;
    const old = parseStrategies(recorded);
    const now = parseStrategies(bytes);
    if (old === undefined || now === undefined) return `${path}: the file is malformed`;
    const names = new Set([...Object.keys(old.solved), ...Object.keys(now.solved)]);
    const differing = [...names].filter(
      (each) => JSON.stringify(old.solved[each]) !== JSON.stringify(now.solved[each]),
    );
    if (differing.length > 0) {
      return `${path}: the recorded result differs from the measured one for ${differing.join(", ")}`;
    }
    return `${path}: the recorded file differs from the measured one`;
  });
}

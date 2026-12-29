/**
 * The `baseline` command as a function: plans every measured goal of every world with the
 * TypeScript port, once for each configuration, and gives the bytes of each world's baseline file
 * (openspec change `solve-rate-yardstick`, design decisions 6, 8, and 14).
 *
 * This is the one module of the tool that calls the planner. The oracle and the world never do,
 * and the tool's import test checks that of them. Everything here is a pure function of a
 * {@link FixtureSnapshot}: no outcome depends on the clock, because the planner is given the two
 * recorded bounds, the options of the configuration, and nothing else.
 *
 * @module
 */

import { planner } from "../../../typescript/src/mod.ts";
import {
  BOUNDS_FILE,
  type Bounds,
  CONFIGURATIONS_FILE,
  type Configuration,
  type ConfigurationOptions,
  parseBounds,
  parseConfigurations,
} from "./configuration.ts";
import {
  analyse,
  BASELINE_SUFFIX,
  type FileWrite,
  type FixtureSnapshot,
  type TypeFolder,
  sameBytes,
} from "./fixture.ts";
import type { ReferenceGoal } from "./reference.ts";
import { type Violation, type WorldId, worldName } from "./violation.ts";
import type { World } from "./world.ts";

/** How one configuration fared on one world. */
export interface BaselineRun {
  /** The world planned. */
  readonly world: WorldId;
  /** The configuration's name. */
  readonly configuration: string;
  /** How many goals were planned: the measured goals that do not hold at the start. */
  readonly planned: number;
  /** How many of them were solved: a valid plan was returned. */
  readonly solved: number;
  /** Whether the configuration's strategy refused the world, so that it tried no goal. */
  readonly refused: boolean;
}

/** What `baseline` is to write, and what it could not do. */
export interface Baselining {
  /** How many worlds the fixture holds. */
  readonly worlds: number;
  /** One entry for each world and configuration that was planned, in recorded order. */
  readonly runs: readonly BaselineRun[];
  /** The baseline files whose recorded bytes are missing or differ. */
  readonly writes: readonly FileWrite[];
  /** How many baseline files are already current. */
  readonly unchanged: number;
  /** Every broken rule of the fixture, and every plan the reference contradicts. */
  readonly violations: readonly Violation[];
}

const encoder = new TextEncoder();

function recordedFile(snapshot: FixtureSnapshot, name: string): Uint8Array | undefined {
  return snapshot.files.find((file) => file.name === name)?.bytes;
}

function recordedBaseline(folders: readonly TypeFolder[], id: WorldId): Uint8Array | undefined {
  const name = `${worldName(id)}${BASELINE_SUFFIX}`;
  return folders.find((folder) => folder.name === id.type)?.files.find((file) => file.name === name)
    ?.bytes;
}

/** The strategy `options` name, with the settings they give it, or `undefined` for the default. */
function strategyOf(options: ConfigurationOptions): planner.PlanningStrategy | undefined {
  const { strategy, branchOverTiedConditions } = options;
  switch (strategy) {
    case undefined:
      return undefined;
    case "forward":
      return planner.PlanningStrategy.forward;
    case "forwardFast":
      return planner.PlanningStrategy.forwardFast;
    case "backward":
      return planner.PlanningStrategy.backward(
        branchOverTiedConditions === undefined ? {} : { branchOverTiedConditions },
      );
  }
}

/**
 * The planner options of one configuration: the two bounds, then the configuration's options, and
 * nothing else. No timeout, no cancellation, and no candidate ordering is set, so the outcome of
 * a call never depends on the clock. A value the planner rejects is returned as a violation.
 */
export function optionsFor(
  bounds: Bounds,
  configuration: Configuration,
):
  | { readonly ok: true; readonly options: planner.PlannerOptions }
  | {
      readonly ok: false;
      readonly violation: Violation;
    } {
  // Each option is named here, never spread: the planner ignores a field it does not know.
  const { maxPlanLength } = configuration.options;
  const strategy = strategyOf(configuration.options);
  const created = planner.PlannerOptions.create({
    maxIterations: bounds.maxIterations,
    maxNodesCreated: bounds.maxNodesCreated,
    ...(maxPlanLength === undefined ? {} : { maxPlanLength }),
    ...(strategy === undefined ? {} : { strategy }),
  });
  if (created.ok) return { ok: true, options: created.value };
  return {
    ok: false,
    violation: {
      rule: "invalidConfigurationOption",
      configuration: configuration.name,
      option: created.error.option,
      detail: created.error.message,
    },
  };
}

/** What planning one world under one configuration found. */
interface Solving {
  /** The goals solved, in the reference's order. */
  readonly solved: readonly (readonly string[])[];
  /** How many goals were planned. */
  readonly planned: number;
  /** Whether the strategy refused the world. */
  readonly refused: boolean;
  /** The plans the reference contradicts, or that do not validate. */
  readonly violations: readonly Violation[];
}

/**
 * Plans every goal of `goals` that does not hold at the start, under `options`, and gives the
 * ones solved, in the reference's order. `goals` is the reference of `world`, so its entries and
 * the world's measured goals are the same goals in the same order.
 *
 * It also holds the strategy to its guarantees (planner design, "Planning Strategies"): `forward`
 * returns the cheapest plan, and under every strategy exhaustion proves that there is no plan. A
 * limit on the plan's length takes both away, because the reference has none. A strategy may refuse
 * a world only for its comparisons and sums.
 */
function solve(
  id: WorldId,
  world: World,
  goals: readonly ReferenceGoal[],
  configuration: string,
  options: planner.PlannerOptions,
): Solving {
  const measured = world.measuredGoals();
  const solved: (readonly string[])[] = [];
  const violations: Violation[] = [];
  const unlimited = options.maxPlanLength === undefined;
  const cheapest = unlimited && options.strategy.kind === "forward";
  let planned = 0;
  let refused = false;
  for (const [position, entry] of goals.entries()) {
    if (entry.answer === "holdsAtStart") continue;
    planned += 1;
    const goal = planner.Goal.of(measured[position].conditions);
    const outcome = planner.plan(world.start, world.schemas, goal, options);
    if (outcome.kind !== "success") {
      refused ||= outcome.failureKind === "strategyCannotHandleModel";
      if (unlimited && entry.answer === "solvable" && outcome.failureKind === "searchExhausted") {
        violations.push({
          rule: "solvableGoalExhausted",
          world: id,
          configuration,
          goal: entry.goal,
        });
      }
      continue;
    }
    const validity = outcome.plan.validate(world.start);
    if (validity.kind !== "valid") {
      violations.push({
        rule: "invalidPlanReturned",
        world: id,
        configuration,
        goal: entry.goal,
        detail: validity.kind,
      });
    } else if (entry.answer === "impossible") {
      violations.push({
        rule: "planForImpossibleGoal",
        world: id,
        configuration,
        goal: entry.goal,
      });
    } else if (outcome.plan.totalCost.value < entry.leastCost) {
      violations.push({
        rule: "planBelowLeastCost",
        world: id,
        configuration,
        goal: entry.goal,
        cost: outcome.plan.totalCost.value,
        leastCost: entry.leastCost,
      });
    } else if (cheapest && outcome.plan.totalCost.value > entry.leastCost) {
      violations.push({
        rule: "planAboveLeastCost",
        world: id,
        configuration,
        goal: entry.goal,
        cost: outcome.plan.totalCost.value,
        leastCost: entry.leastCost,
      });
    } else {
      solved.push(entry.goal);
    }
  }
  if (refused && !world.usesNumbers) {
    violations.push({ rule: "worldRefusedWithoutNumbers", world: id, configuration });
  }
  return { solved, planned, refused, violations };
}

function goalText(goal: readonly string[]): string {
  return `[${goal.map((name) => JSON.stringify(name)).join(", ")}]`;
}

/**
 * The text of a baseline file. This function defines the layout, after the reference file's: LF
 * line endings, two-space indentation, `world` and then `solved` with one block for each
 * configuration in the order given, each goal on one line, and one newline at the end.
 */
export function serializeBaseline(
  world: string,
  solved: readonly {
    readonly configuration: string;
    readonly goals: readonly (readonly string[])[];
  }[],
): string {
  const blocks = solved.map(({ configuration, goals }) => {
    const body =
      goals.length === 0
        ? "[]"
        : `[\n${goals.map((goal) => `    ${goalText(goal)}`).join(",\n")}\n  ]`;
    return `  ${JSON.stringify(configuration)}: ${body}`;
  });
  return `{ "world": ${JSON.stringify(world)}, "solved": {\n${blocks.join(",\n")}\n} }\n`;
}

/**
 * The `baseline` command as a function. It reads the bounds and the configurations, and when both
 * are sound plans every measured goal that does not hold at the start, in every world that keeps
 * its own rules, once for each configuration. It gives a baseline file to write for each such
 * world whose recorded file is missing or differs.
 *
 * A world gets no file when a plan the planner returned does not validate, or contradicts the
 * reference (a plan for an impossible goal, or one below the least cost), or when the strategy
 * breaks a guarantee it states: the baseline would record an answer that cannot be right. Nothing is planned when the bounds or the configurations
 * break a rule. The violations hold all of these and every other rule of the fixture that
 * `check` finds apart from the comparison with the recorded references.
 */
export function baselineFixture(snapshot: FixtureSnapshot): Baselining {
  const analysis = analyse(snapshot);
  const violations: Violation[] = [...analysis.violations];

  const bounds = parseBounds(recordedFile(snapshot, BOUNDS_FILE));
  const configurations = parseConfigurations(recordedFile(snapshot, CONFIGURATIONS_FILE));
  if (!bounds.ok) violations.push(...bounds.error);
  if (!configurations.ok) violations.push(...configurations.error);
  const empty = { worlds: analysis.worlds.length, runs: [], writes: [], unchanged: 0 };
  if (!bounds.ok || !configurations.ok) return { ...empty, violations };

  const options: { name: string; options: planner.PlannerOptions }[] = [];
  for (const configuration of configurations.value) {
    const made = optionsFor(bounds.value, configuration);
    if (made.ok) options.push({ name: configuration.name, options: made.options });
    else violations.push(made.violation);
  }
  if (options.length < configurations.value.length) return { ...empty, violations };

  const runs: BaselineRun[] = [];
  const writes: FileWrite[] = [];
  let unchanged = 0;
  for (const entry of analysis.worlds) {
    const { world, reference } = entry;
    if (world === undefined || reference === undefined) continue;
    const solvings = options.map(({ name, options: configured }) => ({
      name,
      solving: solve(entry.id, world, reference.goals, name, configured),
    }));
    for (const { name, solving } of solvings) {
      runs.push({
        world: entry.id,
        configuration: name,
        planned: solving.planned,
        solved: solving.solved.length,
        refused: solving.refused,
      });
      violations.push(...solving.violations);
    }
    if (solvings.some(({ solving }) => solving.violations.length > 0)) continue;

    const expected = encoder.encode(
      serializeBaseline(
        worldName(entry.id),
        solvings.map(({ name, solving }) => ({ configuration: name, goals: solving.solved })),
      ),
    );
    const recorded = recordedBaseline(snapshot.folders, entry.id);
    if (recorded !== undefined && sameBytes(recorded, expected)) unchanged += 1;
    else {
      writes.push({
        path: `${entry.id.type}/${worldName(entry.id)}${BASELINE_SUFFIX}`,
        bytes: expected,
      });
    }
  }
  return { worlds: analysis.worlds.length, runs, writes, unchanged, violations };
}

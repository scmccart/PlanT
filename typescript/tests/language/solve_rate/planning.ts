// The planning calls of one world under one configuration. A task and its observations are plain
// data, so they cross a worker boundary; the world's text is loaded again on the far side.

import { load } from "../../../src/language/mod.ts";
import {
  Goal,
  PlannerOptions,
  type PlanningFailureKind,
  PlanningStrategy,
  plan,
} from "../../../src/planner/mod.ts";
import type { Fact } from "../../../src/unification/mod.ts";
import type { Bounds, ConfigurationOptions, GoalNames } from "./fixture.ts";

/** What one planning call did. */
export type Observation = {
  readonly nodesExpanded: number;
  readonly nodesCreated: number;
} & (
  | { readonly kind: "solved"; readonly cost: number }
  | { readonly kind: "invalidPlan"; readonly detail: string }
  | { readonly kind: "failed"; readonly failureKind: PlanningFailureKind }
);

/** The goals to plan in one world, and the options of every call. */
export interface PlanningTask {
  readonly text: string;
  readonly goals: ReadonlyArray<GoalNames>;
  /** The two bounds and the configuration's options, and nothing else. */
  readonly options: Bounds & ConfigurationOptions;
}

/** The strategy a configuration names; with no name, the library's default is left to apply. */
function namedStrategy({
  strategy,
  branchOverTiedConditions,
}: ConfigurationOptions): PlanningStrategy | undefined {
  switch (strategy) {
    case undefined:
      return undefined;
    case "forward":
      return PlanningStrategy.forward;
    case "forwardFast":
      return PlanningStrategy.forwardFast;
    case "backward":
      return PlanningStrategy.backward(
        branchOverTiedConditions === undefined ? {} : { branchOverTiedConditions },
      );
  }
}

/**
 * The planner options of a call. Each one is written out here: the library ignores a key it does
 * not have, so spreading a configuration into them would drop a setting without saying so.
 */
export function plannerOptions(options: Partial<Bounds> & ConfigurationOptions): PlannerOptions {
  const { maxIterations, maxNodesCreated, maxPlanLength } = options;
  const strategy = namedStrategy(options);
  const built = PlannerOptions.create({
    ...(maxIterations === undefined ? {} : { maxIterations }),
    ...(maxNodesCreated === undefined ? {} : { maxNodesCreated }),
    ...(maxPlanLength === undefined ? {} : { maxPlanLength }),
    ...(strategy === undefined ? {} : { strategy }),
  });
  if (!built.ok) throw new Error(`runner bug: ${built.error}`);
  return built.value;
}

/** What a configuration's strategy promises about its answers. */
export interface Guarantees {
  /** A plan it returns has the least cost there is. */
  readonly cheapest: boolean;
  /** `searchExhausted` means that no plan exists. */
  readonly exhaustionIsProof: boolean;
}

/**
 * What the calls of a configuration promise. A length limit takes both promises away, and only
 * `forward` promises the cheapest plan.
 */
export function guarantees(options: ConfigurationOptions): Guarantees {
  const unlimited = options.maxPlanLength === undefined;
  return {
    cheapest: unlimited && plannerOptions(options).strategy.kind === "forward",
    exhaustionIsProof: unlimited,
  };
}

/**
 * Plans every goal of `task`, in order. The task comes from a fixture that has been read, so a
 * world that does not load or an unknown pool name is a defect in the runner and throws.
 */
export function planTask(task: PlanningTask): Observation[] {
  const loaded = load(task.text);
  if (!loaded.ok) throw new Error(`runner bug: ${loaded.error}`);
  const { state, schemas } = loaded.value;
  const options = plannerOptions(task.options);
  const pool = new Map<string, Fact>(
    loaded.value.goals.map(({ name, goal }) => [name ?? "", goal.conditions[0]]),
  );
  return task.goals.map((names): Observation => {
    const goal = Goal.of(
      names.map((name) => {
        const condition = pool.get(name);
        if (condition === undefined) throw new Error(`runner bug: no pool goal '${name}'`);
        return condition;
      }),
    );
    const outcome = plan(state, schemas, goal, options);
    const { nodesExpanded, nodesCreated } = outcome.diagnostics;
    if (outcome.kind === "failure") {
      return { kind: "failed", failureKind: outcome.failureKind, nodesExpanded, nodesCreated };
    }
    const validity = outcome.plan.validate(state);
    return validity.kind === "valid"
      ? { kind: "solved", cost: outcome.plan.totalCost.value, nodesExpanded, nodesCreated }
      : { kind: "invalidPlan", detail: validity.kind, nodesExpanded, nodesCreated };
  });
}

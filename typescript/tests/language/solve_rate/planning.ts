// The planning calls of one world under one configuration. A task and its observations are plain
// data, so they cross a worker boundary; the world's text is loaded again on the far side.

import { load } from "../../../src/language/mod.ts";
import { Goal, PlannerOptions, type PlanningFailureKind, plan } from "../../../src/planner/mod.ts";
import type { Fact } from "../../../src/unification/mod.ts";
import { backwardInit } from "../../helpers.ts";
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

/**
 * Plans every goal of `task`, in order. The task comes from a fixture that has been read, so a
 * world that does not load or an unknown pool name is a defect in the runner and throws.
 */
export function planTask(task: PlanningTask): Observation[] {
  const loaded = load(task.text);
  if (!loaded.ok) throw new Error(`runner bug: ${loaded.error}`);
  const { state, schemas } = loaded.value;
  const options = PlannerOptions.create(backwardInit(task.options));
  if (!options.ok) throw new Error(`runner bug: ${options.error}`);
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
    const outcome = plan(state, schemas, goal, options.value);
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

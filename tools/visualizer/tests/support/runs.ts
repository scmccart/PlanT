import { DEFAULT_MAX_ITERATIONS, run } from "../../src/planner/run.ts";
import type { NoPlanFound, OptionsView, PlanFound, RunResult } from "../../src/planner/views.ts";
import { WORLDS } from "../../src/worlds/lumberjack/presets.ts";

/** The library's defaults, as the interface sends them. */
export const OPTIONS: OptionsView = {
  maxIterations: DEFAULT_MAX_ITERATIONS,
  maxPlanLength: null,
  branchOverTiedConditions: false,
};

/** Plans `goal`, in the lumberjack world unless another is given. */
export function runGoal(
  goal: string,
  world: string = WORLDS.lumberjack.text,
  options: OptionsView = OPTIONS,
): RunResult {
  return run({ world, goal, options });
}

/** Plans `goal` and requires a plan. */
export function planGoal(goal: string, world?: string): PlanFound {
  const result = runGoal(goal, world);
  if (result.kind !== "success") throw new Error(`expected a plan, got ${JSON.stringify(result)}`);
  return result;
}

/** Plans `goal` and requires the planner to fail. */
export function failGoal(goal: string, world?: string, options?: OptionsView): NoPlanFound {
  const result = runGoal(goal, world, options);
  if (result.kind !== "failure") throw new Error(`expected no plan, got ${JSON.stringify(result)}`);
  return result;
}

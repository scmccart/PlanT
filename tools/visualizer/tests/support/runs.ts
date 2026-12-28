import { DEFAULT_MAX_ITERATIONS, run } from "../../src/planner/run.ts";
import type {
  NoPlanFound,
  OptionsView,
  PlanFound,
  RunResult,
  SearchNode,
} from "../../src/planner/views.ts";
import { type Preset, WORLDS } from "../../src/worlds/lumberjack/presets.ts";

/** The library's defaults, as the interface sends them. */
export const OPTIONS: OptionsView = {
  maxIterations: DEFAULT_MAX_ITERATIONS,
  maxPlanLength: null,
  maxSelectionRevisits: null,
  branchOverTiedConditions: false,
};

/** The options that stop the search after its first pass. */
export const FIRST_PASS: OptionsView = { ...OPTIONS, maxSelectionRevisits: 0 };

/** The options the interface sends when `preset` is chosen. */
export function optionsOf(preset: Preset): OptionsView {
  return { ...OPTIONS, maxSelectionRevisits: preset.maxSelectionRevisits ?? null };
}

/** The recorded nodes of every pass, by ascending `id`. */
export function nodesOf(result: PlanFound | NoPlanFound): readonly SearchNode[] {
  return result.search.passes.flatMap((pass) => pass.nodes);
}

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

/**
 * The plain data the planner side hands to the interface. Library values hold private fields and
 * class identity, which structured cloning drops, so none of them crosses the worker boundary:
 * everything here is strings, numbers, booleans, arrays, and plain objects.
 */

/** A fact, or a condition that may still hold variables. */
export interface FactView {
  /** The fact in the PlanT language, e.g. `log(oak1)`; also its identity within a fact set. */
  readonly text: string;
  /** The functor name. */
  readonly functor: string;
  /** The arguments, each in display form. */
  readonly args: readonly string[];
}

/** One load error, positioned in the text the user typed. */
export interface ErrorView {
  readonly kind: string;
  readonly line: number;
  readonly column: number;
  readonly message: string;
}

/** One ground step of a plan. */
export interface StepView {
  /** The step in display form, e.g. `Chop(oak1)`. */
  readonly text: string;
  /** The operator's name. */
  readonly operator: string;
  readonly args: readonly string[];
  readonly cost: number;
  readonly needs: readonly FactView[];
  readonly adds: readonly FactView[];
  readonly drops: readonly FactView[];
}

/** The planner's diagnostics, attached to both outcomes. */
export interface DiagnosticsView {
  readonly nodesExpanded: number;
  readonly elapsedMs: number;
  /** The open conditions of the closest node seen; empty on success. */
  readonly closestGoalSet: readonly FactView[];
  readonly closestPartialPlanLength: number;
  readonly planLengthBoundPruned: boolean;
}

/** The planner options the interface offers. */
export interface OptionsView {
  /** The iteration limit. Always present, so every run is bounded. */
  readonly maxIterations: number;
  /** The longest plan to consider, or `null` for no limit. */
  readonly maxPlanLength: number | null;
  readonly branchOverTiedConditions: boolean;
}

/** Everything one planning run depends on. */
export interface RunInput {
  readonly world: string;
  readonly goal: string;
  readonly options: OptionsView;
}

/** The planner returned a plan. `states` has one more entry than `steps`. */
export interface PlanFound {
  readonly kind: "success";
  readonly steps: readonly StepView[];
  /** The fact set before the first step, then after each step, each in canonical order. */
  readonly states: readonly (readonly FactView[])[];
  readonly totalCost: number;
  readonly diagnostics: DiagnosticsView;
}

/** The planner returned a failure. */
export interface NoPlanFound {
  readonly kind: "failure";
  /** The planner's own failure kind, e.g. `searchExhausted`. */
  readonly failureKind: string;
  /** The schema and symbol of an `ungroundPlanStep` failure. */
  readonly ungrounded: { readonly operator: string; readonly symbol: string } | null;
  readonly initial: readonly FactView[];
  readonly diagnostics: DiagnosticsView;
}

/** The world, the goal, or the options were rejected, so nothing was planned. */
export type Rejected =
  | { readonly kind: "worldErrors"; readonly errors: readonly ErrorView[] }
  | { readonly kind: "goalErrors"; readonly errors: readonly ErrorView[] }
  | { readonly kind: "optionsError"; readonly message: string };

/** What a planning run gives back. */
export type RunResult = PlanFound | NoPlanFound | Rejected;

/** A goal the world text declares, ready for the goal field. */
export interface WorldGoalView {
  readonly name: string | null;
  readonly text: string;
}

/** What the interface shows about a world text before any planning. */
export type WorldView =
  | {
      readonly ok: true;
      readonly initial: readonly FactView[];
      readonly operators: readonly string[];
      readonly goals: readonly WorldGoalView[];
    }
  | { readonly ok: false; readonly errors: readonly ErrorView[] };

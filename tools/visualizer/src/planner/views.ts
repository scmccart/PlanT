/**
 * The plain data the planner side hands to the interface. Library values hold private fields and
 * class identity, which structured cloning drops, so none of them crosses the worker boundary:
 * everything here is strings, numbers, booleans, arrays, and plain objects.
 */

/** A fact, or a condition that may still hold variables. */
export interface FactView {
  /** The fact in the Planter language, e.g. `log(oak1)`; also its identity within a fact set. */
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
  /** The nodes the search created, the root included; zero when the goal already held. */
  readonly nodesCreated: number;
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
  /** How many times a path may work on an alternative condition, or `null` for no limit. */
  readonly maxSelectionRevisits: number | null;
  readonly branchOverTiedConditions: boolean;
}

/** Everything one planning run depends on. */
export interface RunInput {
  readonly world: string;
  readonly goal: string;
  readonly options: OptionsView;
}

/** How the search reached a node from its parent. */
export type MoveView =
  | {
      /** An initial fact satisfied the condition. */
      readonly kind: "resolved";
      readonly condition: FactView;
      readonly fact: FactView;
    }
  | {
      /** An operator that adds the condition was applied backward. */
      readonly kind: "regressed";
      readonly condition: FactView;
      /** The operator with its arguments, e.g. `Chop(?t)`. */
      readonly operator: string;
      /** The other conditions the same step supplies. */
      readonly supplied: readonly FactView[];
    };

/** Candidates the planner discarded for one reason. */
export interface RejectionView {
  readonly candidate:
    | { readonly kind: "fact"; readonly fact: FactView }
    | { readonly kind: "operator"; readonly name: string };
  /** The planner's own reason kind, e.g. `deletesNeeded`. It may be one this tool does not know. */
  readonly reason: string;
  /** The fact the reason is about, if it names one. */
  readonly fact: FactView | null;
  /** The limit the reason is about, if it names one. */
  readonly limit: string | null;
  /** How many times this was reported for the condition. */
  readonly count: number;
}

/** A condition the planner chose to work on, and what came of it. */
export interface ChosenCondition {
  readonly condition: FactView;
  /** Whether it was an alternative to the condition the planner prefers at this node. */
  readonly alternative: boolean;
  /** How many nodes it led to, including any left out of the trace. */
  readonly created: number;
  readonly rejections: readonly RejectionView[];
}

/** One node of the search. */
export interface SearchNode {
  /** The planner's number for the node. The first root is 0, and a child's is above its parent's. */
  readonly id: number;
  /** The node it was reached from, or `null` for the root of a pass. */
  readonly parent: number | null;
  /** How it was reached, or `null` for the root of a pass. */
  readonly move: MoveView | null;
  /** Whether that move was made for an alternative to the condition the planner preferred. */
  readonly alternative: boolean;
  /** The conditions still open, in the node's own order. One may appear twice. */
  readonly open: readonly FactView[];
  readonly cost: number;
  readonly estimate: number;
  /** The steps in the partial plan. */
  readonly planLength: number;
  /** The node's place in the order of expansion, from 1, or `null` if it was never expanded. */
  readonly expanded: number | null;
  readonly chosen: readonly ChosenCondition[];
  /** Whether its plan was returned, or skipped because a value was left open. */
  readonly solution:
    | { readonly kind: "returned" }
    | { readonly kind: "skipped"; readonly operator: string; readonly symbol: string }
    | null;
}

/** One pass of the search: a tree of its own, which starts again from the goal. */
export interface SearchPass {
  /** How many times a path may work on an alternative condition, or `null` for no limit. */
  readonly maxRevisits: number | null;
  /** The recorded nodes by ascending `id`, the root first. Every node's parent is among them. */
  readonly nodes: readonly SearchNode[];
}

/** The search behind an outcome, built from what the planner reported during the call. */
export interface SearchTrace {
  /** The passes in the order they ran; empty when no search was needed. */
  readonly passes: readonly SearchPass[];
  /** How many nodes the search created, and how many it expanded, recorded or not. */
  readonly created: number;
  readonly expanded: number;
  /** The nodes from the root to the returned solution; empty when there was none. */
  readonly solutionPath: readonly number[];
  /** For each step of the plan, the node that introduced it. */
  readonly stepNodes: readonly number[];
}

/** The planner returned a plan. `states` has one more entry than `steps`. */
export interface PlanFound {
  readonly kind: "success";
  readonly steps: readonly StepView[];
  /** The fact set before the first step, then after each step, each in canonical order. */
  readonly states: readonly (readonly FactView[])[];
  readonly totalCost: number;
  readonly diagnostics: DiagnosticsView;
  readonly search: SearchTrace;
}

/** A limit of the world that a state turned out to break. */
export interface FalseLimitView {
  /** The limit in the Planter language, without its period. */
  readonly limit: string;
  /** The facts that hold together and break it. */
  readonly facts: readonly FactView[];
  /** The step after which they do, counted from 1, or `null` when the start facts break it. */
  readonly after: { readonly number: number; readonly step: string } | null;
}

/** The planner returned a failure. */
export interface NoPlanFound {
  readonly kind: "failure";
  /** The planner's own failure kind, e.g. `searchExhausted`. */
  readonly failureKind: string;
  /** The schema and symbol of an `ungroundPlanStep` failure. */
  readonly ungrounded: { readonly operator: string; readonly symbol: string } | null;
  /** The limit of a `limitBroken` failure, and what shows it to be false. */
  readonly falseLimit: FalseLimitView | null;
  /** The limit the goal's own conditions break, when that is the whole reason for the failure. */
  readonly impossibleBy: string | null;
  /** What `backward` refused for its comparisons or sums: an operator, or the goal when `null`. */
  readonly refusedNumbers: { readonly operator: string | null } | null;
  readonly initial: readonly FactView[];
  readonly diagnostics: DiagnosticsView;
  readonly search: SearchTrace;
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

// Planning strategies: which search a planning call runs (planner design "Planning Strategies",
// ADR-0016).

import type { CandidateOrdering } from "../fact_store/ordering.ts";
import { type PlanningHeuristic, unsatisfiedConditionCount } from "./heuristics.ts";

/** The settings that only the `backward` strategy reads. Every field is optional. */
export interface BackwardSettings {
  /** The search-ordering heuristic. Defaults to `unsatisfiedConditionCount`. */
  readonly heuristic?: PlanningHeuristic;
  /**
   * Per-call candidate ordering: the order in which the planner tries the facts that match a
   * condition. Defaults to the initial state's default ordering (`State.defaultOrdering`).
   * Facts the ordering ranks equal, and all facts when there is no ordering at all, are tried in
   * the canonical condition order, ascending, so the result never depends on how the state was
   * built.
   */
  readonly candidateOrdering?: CandidateOrdering;
  /**
   * Prefer every tied-best condition instead of one. Defaults to `false`.
   *
   * It changes the order of the search, not whether a plan can be reached: that is what
   * `maxSelectionRevisits` decides (ADR-0020). It can find a cheaper plan in the first pass, at a
   * cost the host chooses to pay. Measured on the shared corpus, turning it on moves
   * `survival-agent` from 164 to 6,653 nodes expanded and `blocks-world-sussman` from 17 to 730,
   * so do not enable it on a hot path without measuring.
   */
  readonly branchOverTiedConditions?: boolean;
  /**
   * How many moves on a path may be made for a condition other than the preferred one; `null`
   * means no limit, which is the default.
   *
   * At each node the planner prefers one open condition. The achiever of the condition it works on
   * becomes the last step of the remaining plan, so a search that never tries another condition
   * misses every plan that ends differently. The planner therefore searches in passes that allow
   * 0, 1, 2 and then any number of such revisits, and that share `maxIterations`
   * (`docs/designs/planner.md`, "Preferred Conditions and Alternatives").
   *
   * With no limit, `"searchExhausted"` means that the goal has no plan within `maxPlanLength`. The
   * price is that a goal with no plan takes longer to report, and can trip a bound instead. `0`
   * runs the first pass alone, under the whole iteration cap: a faster "no" that means only that
   * this search found no plan.
   */
  readonly maxSelectionRevisits?: number | null;
}

/**
 * The forward search whose estimate is never too high. It returns the cheapest plan, finds a plan
 * whenever one exists, and exhausts only when there is none. It refuses a model with an operator
 * parameter that no precondition mentions.
 */
export interface ForwardStrategy {
  /** Discriminant. */
  readonly kind: "forward";
  /** A setting of `backward`; it cannot be set here. */
  readonly heuristic?: never;
  /** A setting of `backward`; it cannot be set here. */
  readonly candidateOrdering?: never;
  /** A setting of `backward`; it cannot be set here. */
  readonly branchOverTiedConditions?: never;
  /** A setting of `backward`; it cannot be set here. */
  readonly maxSelectionRevisits?: never;
}

/**
 * The forward search that adds up the prices of what is still to be done. It is often faster than
 * `forward` and its plan need not be the cheapest. It finds a plan whenever one exists, exhausts
 * only when there is none, and refuses the same models as `forward`.
 */
export interface ForwardFastStrategy {
  /** Discriminant. */
  readonly kind: "forwardFast";
  /** A setting of `backward`; it cannot be set here. */
  readonly heuristic?: never;
  /** A setting of `backward`; it cannot be set here. */
  readonly candidateOrdering?: never;
  /** A setting of `backward`; it cannot be set here. */
  readonly branchOverTiedConditions?: never;
  /** A setting of `backward`; it cannot be set here. */
  readonly maxSelectionRevisits?: never;
}

/**
 * The search over goal sets, from the goal. Its plan need not be the cheapest, and it can miss a
 * plan by ending in `"ungroundPlanStep"`. Exhaustion proves that there is no plan only while
 * `maxSelectionRevisits` is unbounded. It needs no setup, which can make it faster in a
 * large store when a few steps reach the goal, and it refuses only a model that holds a comparison
 * or a sum.
 */
export interface BackwardStrategy extends BackwardSettings {
  /** Discriminant. */
  readonly kind: "backward";
}

/**
 * The search a planning call runs, chosen by the host for each call. The planner never replaces
 * the strategy, runs two for one call, or picks one by looking at the model. Every strategy
 * returns only valid plans, and no limit is particular to one, except `maxGroundSteps`, which
 * `backward` does not read.
 */
export type PlanningStrategy = ForwardStrategy | ForwardFastStrategy | BackwardStrategy;

/** The name of a {@link PlanningStrategy}; the same in every port and every shared data file. */
export type PlanningStrategyName = PlanningStrategy["kind"];

/** `backward` as {@link BackwardStrategy} with every setting's default filled in. */
export interface ResolvedBackwardStrategy {
  /** Discriminant. */
  readonly kind: "backward";
  /** The search-ordering heuristic. */
  readonly heuristic: PlanningHeuristic;
  /**
   * Per-call candidate ordering, or `undefined` for the initial state's default ordering. Either
   * way the canonical condition order, ascending, places the facts the ordering ranks equal, and
   * is the whole order when there is no ordering at all.
   */
  readonly candidateOrdering: CandidateOrdering | undefined;
  /**
   * Whether the planner prefers every tied-best condition instead of one. It changes the order of
   * the search, not whether a plan can be reached.
   */
  readonly branchOverTiedConditions: boolean;
  /**
   * How many moves on a path may be made for a condition other than the preferred one;
   * `undefined` is no limit. With no limit, `"searchExhausted"` means that the goal has no plan
   * within `maxPlanLength`; `0` runs the first pass alone.
   */
  readonly maxSelectionRevisits: number | undefined;
}

/** A strategy as `PlannerOptions` holds it: a {@link PlanningStrategy} with its defaults. */
export type ResolvedPlanningStrategy =
  | ForwardStrategy
  | ForwardFastStrategy
  | ResolvedBackwardStrategy;

const FORWARD: ForwardStrategy = Object.freeze({ kind: "forward" });
const FORWARD_FAST: ForwardFastStrategy = Object.freeze({ kind: "forwardFast" });

/** The three strategies. */
export const PlanningStrategy: {
  /** The {@link ForwardStrategy}. */
  readonly forward: ForwardStrategy;
  /** The {@link ForwardFastStrategy}. */
  readonly forwardFast: ForwardFastStrategy;
  /** The {@link BackwardStrategy} with `settings`; every setting left out is at its default. */
  backward(settings?: BackwardSettings): BackwardStrategy;
} = Object.freeze({
  forward: FORWARD,
  forwardFast: FORWARD_FAST,
  backward(settings: BackwardSettings = {}): BackwardStrategy {
    return Object.freeze({ ...settings, kind: "backward" });
  },
});

/**
 * Fills in the defaults of `strategy`, which must already have valid bounds.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function resolveStrategy(strategy: PlanningStrategy): ResolvedPlanningStrategy {
  switch (strategy.kind) {
    case "forward":
      return FORWARD;
    case "forwardFast":
      return FORWARD_FAST;
    case "backward":
      return Object.freeze({
        kind: "backward",
        heuristic: strategy.heuristic ?? unsatisfiedConditionCount,
        candidateOrdering: strategy.candidateOrdering,
        branchOverTiedConditions: strategy.branchOverTiedConditions ?? false,
        maxSelectionRevisits: strategy.maxSelectionRevisits ?? undefined,
      });
  }
}

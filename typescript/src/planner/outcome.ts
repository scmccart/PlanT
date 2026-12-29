// What a planning call returns, whichever strategy searched.

import type { Fact } from "../unification/fact.ts";
import type { Variable } from "../unification/term.ts";
import type { Limit, LimitBreach } from "./limit.ts";
import type { Plan } from "./plan.ts";
import type { PlanningStrategyName } from "./strategy.ts";

/**
 * How a bounded planning call ended without producing a plan. Closed by design (ADR-0002,
 * ADR-0005): hosts match it completely.
 *
 * - `searchExhausted`: the search finished without reaching a solution node, not even an unground
 *   one. Under `forward` and `forwardFast` (ADR-0016), and under `backward` with
 *   `maxSelectionRevisits` unbounded, its default (ADR-0020), the goal has no plan within
 *   `maxPlanLength`; `PlanningDiagnostics.planLengthBoundPruned` says whether the length limit cut
 *   anything. With `maxSelectionRevisits` set, it means only that this search found no plan: one
 *   may exist whose last step achieves a condition the search did not try
 *   (`docs/designs/planner.md`, "Completeness Boundary"). When the goal's own conditions break a
 *   limit, every strategy answers this at once, without a search, and `PlanningFailure.impossibleBy`
 *   names the limit. All of this holds for a model whose limits are true.
 * - `limitBroken`: a limit the model states is false: the start facts break it, or a state that the
 *   plan found passes through does. `PlanningFailure.breach` says which limit, where, and by which
 *   facts. The plan is not returned, and the search does not go on. Remedy: correct the limit, the
 *   start facts or the operators.
 * - `strategyCannotHandleModel`: the strategy cannot search this model;
 *   `PlanningFailure.refusal` names the strategy, the operator or the goal, and the reason. No
 *   node was created, and a plan may exist. A forward strategy refuses an operator with a
 *   parameter that none of its preconditions mentions. Remedy: bind the parameter with a
 *   precondition, or name `backward`, which takes such an operator if the model holds no
 *   comparison or sum. `backward` also refuses a model that holds a comparison or a sum.
 * - `groundStepLimitReached`: a forward strategy needed to hold one more ground step than
 *   `maxGroundSteps` allows, and a plan may exist. No node was created, unless an operator adds a
 *   sum: the steps of such a model are made during the search. Remedy: raise the limit, model
 *   with fewer objects or smaller numbers, or, for a model without comparisons or sums, name
 *   `backward`, which lists no steps.
 * - `iterationLimitReached`: `maxIterations` expansions happened before a solution was found.
 * - `nodeLimitReached`: the search needed to create one more node than `maxNodesCreated` allows.
 *   The iteration limit caps the nodes popped and this caps the nodes pushed: a node that had
 *   passed every other check could not be pushed, so `PlanningDiagnostics.nodesCreated` equals the
 *   limit. The search stops there, inside the expansion, and does not look through the nodes
 *   already created for a solution. Remedy: raise `maxNodesCreated`, pass `null` to remove it for
 *   the call, or shrink the search.
 * - `timeoutReached`: `timeoutMs` elapsed before a solution was found.
 * - `cancelled`: the host's `AbortSignal` was aborted before a solution was found.
 * - `ungroundPlanStep`: the search exhausted having reached only solution nodes whose steps could
 *   not be fully grounded (ADR-0005); `PlanningFailure.ungrounded` names the first. Remedy: pass
 *   a ground goal, or give the schema a precondition that binds the parameter against a state fact.
 */
export type PlanningFailureKind =
  | "searchExhausted"
  | "limitBroken"
  | "strategyCannotHandleModel"
  | "groundStepLimitReached"
  | "iterationLimitReached"
  | "nodeLimitReached"
  | "timeoutReached"
  | "cancelled"
  | "ungroundPlanStep";

/**
 * Names the schema and the first offending symbol of an `ungroundPlanStep` failure: in practice a
 * parameter's display form without its standardize-apart generation, e.g. `?to`.
 */
export class UngroundedStep {
  /** The name of the schema whose step could not be fully grounded. */
  readonly schemaName: string;
  /** The display form of the first offending parameter or fact. */
  readonly offendingSymbol: string;

  /** Builds the payload for `schemaName` and `offendingSymbol`. */
  constructor(schemaName: string, offendingSymbol: string) {
    this.schemaName = schemaName;
    this.offendingSymbol = offendingSymbol;
    Object.freeze(this);
  }

  /** Structural equality. */
  equals(other: UngroundedStep): boolean {
    return this.schemaName === other.schemaName && this.offendingSymbol === other.offendingSymbol;
  }

  /** `schema 'Explore', symbol '?to'`. */
  toString(): string {
    return `schema '${this.schemaName}', symbol '${this.offendingSymbol}'`;
  }
}

/**
 * What about an operator or a goal a strategy cannot handle. Later versions may add reasons.
 *
 * - `unboundParameter`: no precondition mentions this parameter, so nothing says which constants a
 *   forward search should try for it. It is the operator's first such parameter.
 * - `numbers`: it compares or computes numbers, which the strategy cannot do.
 */
export type RefusalReason =
  | {
      /** Discriminant. */
      readonly kind: "unboundParameter";
      /** The parameter. */
      readonly parameter: Variable;
    }
  | {
      /** Discriminant. */
      readonly kind: "numbers";
    };

/**
 * Why a strategy refused a model (`strategyCannotHandleModel`): the strategy, the first operator
 * in registration order that it cannot handle, or else the goal, and the reason.
 */
export class StrategyRefusal {
  /** The strategy that refused the model. */
  readonly strategy: PlanningStrategyName;
  /** The name of the operator the strategy cannot handle, or `undefined` when it is the goal. */
  readonly operator: string | undefined;
  /** What about the operator or the goal the strategy cannot handle. */
  readonly reason: RefusalReason;

  /** Builds the payload from its parts. */
  constructor(strategy: PlanningStrategyName, operator: string | undefined, reason: RefusalReason) {
    this.strategy = strategy;
    this.operator = operator;
    this.reason = Object.freeze(reason);
    Object.freeze(this);
  }

  /** `strategy 'forward', operator 'Send': no precondition binds parameter '?to'`. */
  toString(): string {
    const what = this.operator === undefined ? "the goal" : `operator '${this.operator}'`;
    const why =
      this.reason.kind === "numbers"
        ? "it compares or computes numbers"
        : `no precondition binds parameter '${this.reason.parameter}'`;
    return `strategy '${this.strategy}', ${what}: ${why}`;
  }
}

/**
 * Search effort and progress from one planning call, attached to both outcomes.
 * Diagnostics travel beside the plan rather than on it, keeping plan equality about the plan.
 */
export class PlanningDiagnostics {
  /**
   * How many search nodes were expanded: popped from the open list under `backward`, or had their
   * steps tried under a forward strategy, which does not count a dead end, a goal state, or a
   * state it reached by a better route.
   */
  readonly nodesExpanded: number;
  /**
   * How many search nodes were pushed onto the open list, the root included. It is at least
   * `nodesExpanded`, under `backward` it equals the number of `nodeCreated` events an observer
   * receives, and it never exceeds `maxNodesCreated`. Zero when the goal already held, because no
   * search ran, and when a forward strategy failed before it searched.
   */
  readonly nodesCreated: number;
  /** Time spent in the search, in milliseconds on the call's configured clock. */
  readonly elapsedMs: number;
  /**
   * What was still missing where the search came closest, in the canonical condition order so goal
   * order never leaks. Empty on success.
   *
   * Under `backward` it is the open condition set of the best node seen (lowest heuristic
   * estimate, ties by lowest total cost). Under a forward strategy it is the goal conditions that
   * no fact of the closest state matches, each taken on its own, so it can be empty on a failure,
   * when every condition matches a fact and no one binding serves them all. The closest state is
   * the expanded one with the fewest such conditions, the earliest on a tie, or the start state
   * when none was expanded.
   */
  readonly closestGoalSet: ReadonlyArray<Fact>;
  /** The step count of the partial plan `closestGoalSet` was taken from. */
  readonly closestPartialPlanLength: number;
  /** Whether any branch was cut short by `maxPlanLength`. */
  readonly planLengthBoundPruned: boolean;
  /**
   * How many ground steps a forward strategy found, which is the number `maxGroundSteps` limits:
   * those that could ever apply, of which the search then leaves out the ones that cannot
   * contribute to the goal, or in a model with a sum the steps made so far. Zero under `backward`,
   * when the goal already held, and when the strategy refused the model.
   */
  readonly groundSteps: number;

  /** Builds diagnostics; copies and freezes `closestGoalSet`. */
  constructor(
    nodesExpanded: number,
    nodesCreated: number,
    elapsedMs: number,
    closestGoalSet: Iterable<Fact>,
    closestPartialPlanLength: number,
    planLengthBoundPruned: boolean,
    groundSteps = 0,
  ) {
    this.nodesExpanded = nodesExpanded;
    this.nodesCreated = nodesCreated;
    this.elapsedMs = elapsedMs;
    this.closestGoalSet = Object.freeze([...closestGoalSet]);
    this.closestPartialPlanLength = closestPartialPlanLength;
    this.planLengthBoundPruned = planLengthBoundPruned;
    this.groundSteps = groundSteps;
    Object.freeze(this);
  }
}

/** The success side of a planning call: the ground plan plus how much search it took. */
export class PlanningSuccess {
  /** Discriminant. */
  readonly kind = "success";
  /** The ground plan found. */
  readonly plan: Plan;
  /** How much search it took. */
  readonly diagnostics: PlanningDiagnostics;

  /** Builds a success from its parts. */
  constructor(plan: Plan, diagnostics: PlanningDiagnostics) {
    this.plan = plan;
    this.diagnostics = diagnostics;
    Object.freeze(this);
  }
}

/** The failure side of a planning call: which bound ended the search, and how far it got. */
export class PlanningFailure {
  /** Discriminant. */
  readonly kind = "failure";
  /** The ADR-governed reason the search ended without a plan. */
  readonly failureKind: PlanningFailureKind;
  /** How far the search got. */
  readonly diagnostics: PlanningDiagnostics;
  /** Present only when `failureKind` is `"ungroundPlanStep"`. */
  readonly ungrounded: UngroundedStep | undefined;
  /** Present only when `failureKind` is `"strategyCannotHandleModel"`. */
  readonly refusal: StrategyRefusal | undefined;

  /** The limit that turned out to be false, and where. Present only for `"limitBroken"`. */
  readonly breach: LimitBreach | undefined;
  /**
   * The limit that the goal's own conditions break, when that is why `failureKind` is
   * `"searchExhausted"`. `undefined` when a search gave that answer, and for every other kind.
   */
  readonly impossibleBy: Limit | undefined;

  /**
   * Builds a failure; `ungrounded` is supplied only for `"ungroundPlanStep"`, `refusal` only for
   * `"strategyCannotHandleModel"`, `breach` only for `"limitBroken"`, and `impossibleBy` only for
   * `"searchExhausted"`.
   */
  constructor(
    failureKind: PlanningFailureKind,
    diagnostics: PlanningDiagnostics,
    ungrounded?: UngroundedStep,
    refusal?: StrategyRefusal,
    breach?: LimitBreach,
    impossibleBy?: Limit,
  ) {
    this.failureKind = failureKind;
    this.diagnostics = diagnostics;
    this.ungrounded = ungrounded;
    this.refusal = refusal;
    this.breach = breach;
    this.impossibleBy = impossibleBy;
    Object.freeze(this);
  }

  /** `iterationLimitReached (nodes expanded: 3)`, plus the failure's payload when present. */
  toString(): string {
    const payload =
      this.ungrounded ??
      this.refusal ??
      this.breach ??
      (this.impossibleBy === undefined ? undefined : `the goal breaks '${this.impossibleBy}'`);
    const suffix = payload === undefined ? "" : ` [${payload}]`;
    return `${this.failureKind} (nodes expanded: ${this.diagnostics.nodesExpanded})${suffix}`;
  }
}

/** The result of a planning call; switch on `kind` (or on `failureKind` within a failure). */
export type PlanningOutcome = PlanningSuccess | PlanningFailure;

import type { CandidateOrdering } from "../fact_store/ordering.ts";
import { err, ok, type Result } from "../unification/result.ts";
import { type PlanningHeuristic, unsatisfiedConditionCount } from "./heuristics.ts";
import type { SearchObserver } from "./search_event.ts";

/**
 * A source of time in milliseconds on a monotonic scale, abstracted so tests can drive
 * {@link PlannerOptions.timeoutMs} deterministically without sleeping.
 */
export type Clock = () => number;

/**
 * The part of the platform's `AbortSignal` the planner reads: whether it has been aborted. Any
 * `AbortSignal` satisfies it. Declared structurally so the published package type-checks without
 * the DOM or Node type libraries; the planner only polls `aborted`, never listens for events and
 * never reads the signal's reason.
 */
export interface CancellationSignal {
  /** Whether cancellation has been requested. */
  readonly aborted: boolean;
}

// The platform monotonic clock, typed structurally for the same reason as `CancellationSignal`.
declare const performance: { now(): number };

/** Which bound option {@link PlannerOptionsError} is about. */
export type BoundOption = "maxIterations" | "timeoutMs" | "maxPlanLength";

/**
 * A construction-contract violation for {@link PlannerOptions}, returned as the `error` of a
 * failed {@link Result}; a value to inspect, so it does not extend `Error`. TypeScript has no
 * unsigned integer type, so the guarantee the Rust port gets from `u64` is validated here.
 */
export class PlannerOptionsError {
  /** `negativeBound` for a value below zero; `nonIntegerBound` for a fractional, `NaN`, or `+∞` one. */
  readonly kind: "negativeBound" | "nonIntegerBound";
  /** The option whose value was rejected. */
  readonly option: BoundOption;
  /** The rejected value. */
  readonly value: number;
  /** A human-readable message naming the option, the value, and the rule. */
  readonly message: string;

  /** Builds an error of `kind` for the rejected `value` of `option`. */
  constructor(kind: "negativeBound" | "nonIntegerBound", option: BoundOption, value: number) {
    this.kind = kind;
    this.option = option;
    this.value = value;
    this.message =
      kind === "negativeBound"
        ? `${option} must not be negative; got ${value}`
        : `${option} must be a finite whole number; got ${value}`;
    Object.freeze(this);
  }

  /** The message. */
  toString(): string {
    return this.message;
  }
}

/** The inputs to {@link PlannerOptions.create}; every field is optional. */
export interface PlannerOptionsInit {
  /** Node-expansion cap. Defaults to 20 000; `null` means unbounded. */
  readonly maxIterations?: number | null;
  /** Wall-clock budget in whole milliseconds. Defaults to unbounded. */
  readonly timeoutMs?: number;
  /** Cap on operators per plan; longer branches are pruned. Defaults to unbounded. */
  readonly maxPlanLength?: number;
  /**
   * Expand every tied-best condition instead of one. Defaults to `false`.
   *
   * A heuristic-widening opt-in, not a completeness guarantee: it recovers cases the default
   * consumer-first rule cannot see, at a cost the host chooses to pay. Measured on the shared
   * corpus, turning it on moves `survival-agent` from 164 to 6,653 nodes expanded and
   * `blocks-world-sussman` from 17 to 730, so do not enable it on a hot path without measuring.
   * It only helps tied-selection misses, not selection commitment.
   */
  readonly branchOverTiedConditions?: boolean;
  /** The search-ordering heuristic. Defaults to {@link unsatisfiedConditionCount}. */
  readonly heuristic?: PlanningHeuristic;
  /**
   * Per-call candidate ordering: the order in which the planner tries the facts that match a
   * condition. Defaults to the initial state's default ordering (`State.defaultOrdering`).
   * Facts the ordering ranks equal, and all facts when there is no ordering at all, are tried in
   * the canonical condition order, ascending, so the result never depends on how the state was
   * built.
   */
  readonly candidateOrdering?: CandidateOrdering;
  /** The time source. Defaults to `performance.now`. */
  readonly clock?: Clock;
  /** Cooperative cancellation: an `AbortSignal`, polled at the bound checkpoint. */
  readonly signal?: CancellationSignal;
  /** Watches the search as it runs, without changing it. Defaults to none. */
  readonly observer?: SearchObserver;
}

const DEFAULT_MAX_ITERATIONS = 20_000;
const systemClock: Clock = () => performance.now();

function checkBound(
  option: BoundOption,
  value: number | undefined,
): PlannerOptionsError | undefined {
  if (value === undefined) return undefined;
  if (value < 0) return new PlannerOptionsError("negativeBound", option, value);
  if (!Number.isInteger(value)) return new PlannerOptionsError("nonIntegerBound", option, value);
  return undefined;
}

/**
 * Per-call planner configuration: bounds, heuristic, candidate ordering, clock, and
 * cancellation. Built only through {@link PlannerOptions.create}, which rejects a negative or
 * non-integer bound as a value; `undefined` on a bound means unbounded.
 */
export class PlannerOptions {
  /** The options every field of which is at its default. */
  static readonly DEFAULT: PlannerOptions = new PlannerOptions({});

  /** Cap on nodes expanded before the search gives up; `undefined` is unbounded. */
  readonly maxIterations: number | undefined;
  /** Wall-clock budget in milliseconds, measured on {@link PlannerOptions.clock}. */
  readonly timeoutMs: number | undefined;
  /** Maximum steps a candidate plan may reach before its branch is pruned. */
  readonly maxPlanLength: number | undefined;
  /** Whether selection expands every tied-best condition, at a cost the host chooses to pay. */
  readonly branchOverTiedConditions: boolean;
  /** The search-ordering heuristic. */
  readonly heuristic: PlanningHeuristic;
  /**
   * Per-call candidate ordering, or `undefined` for the initial state's default ordering. Either
   * way the canonical condition order, ascending, places the facts the ordering ranks equal, and
   * is the whole order when there is no ordering at all.
   */
  readonly candidateOrdering: CandidateOrdering | undefined;
  /** The time source. */
  readonly clock: Clock;
  /** The cancellation signal polled at the bound checkpoint, if any. */
  readonly signal: CancellationSignal | undefined;
  /** The observer told what the search does, if any. */
  readonly observer: SearchObserver | undefined;

  private constructor(init: PlannerOptionsInit) {
    this.maxIterations =
      init.maxIterations === null ? undefined : (init.maxIterations ?? DEFAULT_MAX_ITERATIONS);
    this.timeoutMs = init.timeoutMs;
    this.maxPlanLength = init.maxPlanLength;
    this.branchOverTiedConditions = init.branchOverTiedConditions ?? false;
    this.heuristic = init.heuristic ?? unsatisfiedConditionCount;
    this.candidateOrdering = init.candidateOrdering;
    this.clock = init.clock ?? systemClock;
    this.signal = init.signal;
    this.observer = init.observer;
    Object.freeze(this);
  }

  /** Builds options, rejecting a negative, fractional, or non-finite bound as a value. */
  static create(init: PlannerOptionsInit = {}): Result<PlannerOptions, PlannerOptionsError> {
    const error =
      checkBound("maxIterations", init.maxIterations ?? undefined) ??
      checkBound("timeoutMs", init.timeoutMs) ??
      checkBound("maxPlanLength", init.maxPlanLength);
    return error === undefined ? ok(new PlannerOptions(init)) : err(error);
  }
}

import { err, ok, type Result } from "../unification/result.ts";
import type { SearchObserver } from "./search_event.ts";
import {
  type PlanningStrategy,
  type ResolvedPlanningStrategy,
  resolveStrategy,
} from "./strategy.ts";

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
export type BoundOption =
  | "maxIterations"
  | "maxNodesCreated"
  | "maxGroundSteps"
  | "timeoutMs"
  | "maxPlanLength"
  | "maxSelectionRevisits";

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
  /**
   * Which search the call runs, with that search's own settings. Defaults to `forward`, which
   * returns the cheapest plan. See `PlanningStrategy`.
   */
  readonly strategy?: PlanningStrategy;
  /**
   * Cap on the ground steps a forward strategy may hold: those it lists before it searches, or in
   * a model with a sum those it makes during the search. Defaults to 500 000; `null` removes the
   * limit. The limit is exact: a model with exactly as many steps does not trip
   * it. `backward` does not read it.
   */
  readonly maxGroundSteps?: number | null;
  /** Node-expansion cap. Defaults to 20 000; `null` means unbounded. */
  readonly maxIterations?: number | null;
  /**
   * Cap on the nodes the search may create, which is the nodes it pushes onto the open list, the
   * root included. Defaults to 200 000; `null` removes the limit for the call.
   *
   * `maxIterations` caps the nodes popped, and one popped node can push any number of children,
   * so this is the bound on how much a call holds in memory. It bounds a count, not bytes: a node
   * grows with its open conditions and its plan. The limit is exact: the search never creates
   * more nodes than this, and fails with `"nodeLimitReached"` only when a node that passed every
   * other check could not be pushed. A limit of `0` fails any call whose goal does not already
   * hold, before the root is pushed. Raise it, or pass `null`, for a search known to be large.
   */
  readonly maxNodesCreated?: number | null;
  /**
   * Wall-clock budget in whole milliseconds. Defaults to unbounded. It is checked before each node
   * is expanded and, inside an expansion, before each condition is selected and before each
   * candidate is examined.
   */
  readonly timeoutMs?: number;
  /** Cap on operators per plan; longer branches are pruned. Defaults to unbounded. */
  readonly maxPlanLength?: number;
  /** The time source. Defaults to `performance.now`. */
  readonly clock?: Clock;
  /**
   * Cooperative cancellation: an `AbortSignal`, polled wherever `timeoutMs` is checked and before
   * it.
   */
  readonly signal?: CancellationSignal;
  /** Watches the search as it runs, without changing it. Defaults to none. */
  readonly observer?: SearchObserver;
}

const DEFAULT_MAX_ITERATIONS = 20_000;
const DEFAULT_MAX_NODES_CREATED = 200_000;
const DEFAULT_MAX_GROUND_STEPS = 500_000;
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
 * Per-call planner configuration: strategy, bounds, clock, cancellation and observer. Built only through {@link PlannerOptions.create}, which rejects a negative or
 * non-integer bound as a value; `undefined` on a bound means unbounded.
 */
export class PlannerOptions {
  /** The options every field of which is at its default. */
  static readonly DEFAULT: PlannerOptions = new PlannerOptions({});

  /** Cap on nodes expanded before the search gives up; `undefined` is unbounded. */
  readonly maxIterations: number | undefined;
  /**
   * Cap on nodes created (pushed onto the open list, the root included); `undefined` is
   * unbounded. The iteration cap bounds pops and this bounds pushes; it bounds a count, not bytes.
   */
  readonly maxNodesCreated: number | undefined;
  /**
   * Wall-clock budget in milliseconds, measured on {@link PlannerOptions.clock}. Checked before
   * each node is expanded, before each condition is selected, and before each candidate.
   */
  readonly timeoutMs: number | undefined;
  /** Maximum steps a candidate plan may reach before its branch is pruned. */
  readonly maxPlanLength: number | undefined;
  /** Which search the call runs, with every setting of that search filled in. */
  readonly strategy: ResolvedPlanningStrategy;
  /** Cap on the ground steps a forward strategy may hold; `undefined` is unbounded. */
  readonly maxGroundSteps: number | undefined;
  /** The time source. */
  readonly clock: Clock;
  /** The cancellation signal, polled wherever {@link PlannerOptions.timeoutMs} is checked, if any. */
  readonly signal: CancellationSignal | undefined;
  /** The observer told what the search does, if any. */
  readonly observer: SearchObserver | undefined;

  private constructor(init: PlannerOptionsInit) {
    this.maxIterations =
      init.maxIterations === null ? undefined : (init.maxIterations ?? DEFAULT_MAX_ITERATIONS);
    this.maxNodesCreated =
      init.maxNodesCreated === null
        ? undefined
        : (init.maxNodesCreated ?? DEFAULT_MAX_NODES_CREATED);
    this.timeoutMs = init.timeoutMs;
    this.maxPlanLength = init.maxPlanLength;
    this.strategy = resolveStrategy(init.strategy ?? { kind: "forward" });
    this.maxGroundSteps =
      init.maxGroundSteps === null ? undefined : (init.maxGroundSteps ?? DEFAULT_MAX_GROUND_STEPS);
    this.clock = init.clock ?? systemClock;
    this.signal = init.signal;
    this.observer = init.observer;
    Object.freeze(this);
  }

  /** Builds options, rejecting a negative, fractional, or non-finite bound as a value. */
  static create(init: PlannerOptionsInit = {}): Result<PlannerOptions, PlannerOptionsError> {
    const error =
      checkBound("maxIterations", init.maxIterations ?? undefined) ??
      checkBound("maxNodesCreated", init.maxNodesCreated ?? undefined) ??
      checkBound("timeoutMs", init.timeoutMs) ??
      checkBound("maxPlanLength", init.maxPlanLength) ??
      checkBound("maxGroundSteps", init.maxGroundSteps ?? undefined) ??
      checkBound("maxSelectionRevisits", init.strategy?.maxSelectionRevisits ?? undefined);
    return error === undefined ? ok(new PlannerOptions(init)) : err(error);
  }
}

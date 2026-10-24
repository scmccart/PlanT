import type { CandidateOrdering } from "../fact_store/ordering.js";
import { type Result } from "../unification/result.js";
import { type PlanningHeuristic } from "./heuristics.js";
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
/** Which bound option {@link PlannerOptionsError} is about. */
export type BoundOption = "maxIterations" | "timeoutMs" | "maxPlanLength";
/**
 * A construction-contract violation for {@link PlannerOptions}, returned as the `error` of a
 * failed {@link Result}; a value to inspect, so it does not extend `Error`. TypeScript has no
 * unsigned integer type, so the guarantee the Rust port gets from `u64` is validated here.
 */
export declare class PlannerOptionsError {
    /** `negativeBound` for a value below zero; `nonIntegerBound` for a fractional, `NaN`, or `+∞` one. */
    readonly kind: "negativeBound" | "nonIntegerBound";
    /** The option whose value was rejected. */
    readonly option: BoundOption;
    /** The rejected value. */
    readonly value: number;
    /** A human-readable message naming the option, the value, and the rule. */
    readonly message: string;
    /** Builds an error of `kind` for the rejected `value` of `option`. */
    constructor(kind: "negativeBound" | "nonIntegerBound", option: BoundOption, value: number);
    /** The message. */
    toString(): string;
}
/** The inputs to {@link PlannerOptions.create}; every field is optional. */
export interface PlannerOptionsInit {
    /** Node-expansion cap. Defaults to 20 000; `null` means unbounded. */
    readonly maxIterations?: number | null;
    /** Wall-clock budget in whole milliseconds. Defaults to unbounded. */
    readonly timeoutMs?: number;
    /** Cap on operators per plan; longer branches are pruned. Defaults to unbounded. */
    readonly maxPlanLength?: number;
    /** Expand every tied-best condition instead of one. Defaults to `false`. */
    readonly branchOverTiedConditions?: boolean;
    /** The search-ordering heuristic. Defaults to {@link unsatisfiedConditionCount}. */
    readonly heuristic?: PlanningHeuristic;
    /** Per-call candidate ordering for resolve moves. Defaults to the state's own ordering. */
    readonly candidateOrdering?: CandidateOrdering;
    /** The time source. Defaults to `performance.now`. */
    readonly clock?: Clock;
    /** Cooperative cancellation: an `AbortSignal`, polled at the bound checkpoint. */
    readonly signal?: CancellationSignal;
}
/**
 * Per-call planner configuration: bounds, heuristic, candidate ordering, clock, and
 * cancellation. Built only through {@link PlannerOptions.create}, which rejects a negative or
 * non-integer bound as a value; `undefined` on a bound means unbounded.
 */
export declare class PlannerOptions {
    /** The options every field of which is at its default. */
    static readonly DEFAULT: PlannerOptions;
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
    /** Per-call candidate ordering, or `undefined` for the state's own. */
    readonly candidateOrdering: CandidateOrdering | undefined;
    /** The time source. */
    readonly clock: Clock;
    /** The cancellation signal polled at the bound checkpoint, if any. */
    readonly signal: CancellationSignal | undefined;
    private constructor();
    /** Builds options, rejecting a negative, fractional, or non-finite bound as a value. */
    static create(init?: PlannerOptionsInit): Result<PlannerOptions, PlannerOptionsError>;
}

import { type Result } from "../unification/result.js";
/**
 * A construction-contract violation for {@link Cost}, returned as the `error` of a failed
 * {@link Result}. It is a value to inspect, not an exception, so it deliberately does not extend
 * `Error`.
 */
export declare class CostError {
    /** Which rule was violated; the value was `NaN`, infinite, or negative. */
    readonly kind = "invalid";
    /** The rejected value. */
    readonly value: number;
    /** A human-readable message naming the rejected value and the rule. */
    readonly message: string;
    /** Builds an error for the rejected `value`. */
    constructor(value: number);
    /** The message. */
    toString(): string;
}
/**
 * A validated cost amount: always finite and non-negative. {@link Cost.create} is the only way to
 * mint one, and it applies the same rule everywhere a `Cost` is made, so a bad static cost fails
 * at schema definition and a host cost function that computes a negative amount fails at the
 * earliest detectable point. Construction normalizes `-0` to `0`, so every zero-valued cost is
 * indistinguishable from {@link Cost.ZERO}.
 */
export declare class Cost {
    /** The zero cost. */
    static readonly ZERO: Cost;
    /** The cost amount; always finite and non-negative. */
    readonly value: number;
    private constructor();
    /** Builds a cost; rejects `NaN`, infinite, and negative values. */
    static create(value: number): Result<Cost, CostError>;
    /**
     * The sum of this cost and `other`. Two valid costs can only sum to an invalid one by
     * overflowing to infinity, which no realistic cost approaches; that is an internal invariant
     * break and throws.
     */
    add(other: Cost): Cost;
    /** Numeric order: negative, zero, or positive as this cost is less than, equal to, or greater. */
    compare(other: Cost): number;
    /** Equality by value. */
    equals(other: Cost): boolean;
    /** The value in .NET `double` form, e.g. `4.5`, `7`, `1E+17`. */
    toString(): string;
}

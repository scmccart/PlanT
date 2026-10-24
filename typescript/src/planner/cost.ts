import { err, ok, type Result } from "../unification/result.ts";
import { renderDouble } from "../unification/render.ts";

/**
 * A construction-contract violation for {@link Cost}, returned as the `error` of a failed
 * {@link Result}. It is a value to inspect, not an exception, so it deliberately does not extend
 * `Error`.
 */
export class CostError {
  /** Which rule was violated; the value was `NaN`, infinite, or negative. */
  readonly kind = "invalid";
  /** The rejected value. */
  readonly value: number;
  /** A human-readable message naming the rejected value and the rule. */
  readonly message: string;

  /** Builds an error for the rejected `value`. */
  constructor(value: number) {
    this.value = value;
    this.message = `cost value must be finite and non-negative; got '${renderDouble(value)}'`;
    Object.freeze(this);
  }

  /** The message. */
  toString(): string {
    return this.message;
  }
}

/**
 * A validated cost amount: always finite and non-negative. {@link Cost.create} is the only way to
 * mint one, and it applies the same rule everywhere a `Cost` is made, so a bad static cost fails
 * at schema definition and a host cost function that computes a negative amount fails at the
 * earliest detectable point. Construction normalizes `-0` to `0`, so every zero-valued cost is
 * indistinguishable from {@link Cost.ZERO}.
 */
export class Cost {
  /** The zero cost. */
  static readonly ZERO: Cost = new Cost(0);

  /** The cost amount; always finite and non-negative. */
  readonly value: number;

  private constructor(value: number) {
    this.value = value;
    Object.freeze(this);
  }

  /** Builds a cost; rejects `NaN`, infinite, and negative values. */
  static create(value: number): Result<Cost, CostError> {
    if (!Number.isFinite(value) || value < 0) return err(new CostError(value));
    return ok(value === 0 ? Cost.ZERO : new Cost(value));
  }

  /**
   * The sum of this cost and `other`. Two valid costs can only sum to an invalid one by
   * overflowing to infinity, which no realistic cost approaches; that is an internal invariant
   * break and throws.
   */
  add(other: Cost): Cost {
    const sum = this.value + other.value;
    if (!Number.isFinite(sum)) {
      throw new Error("Planner bug: summing two valid costs overflowed to infinity");
    }
    return sum === 0 ? Cost.ZERO : new Cost(sum);
  }

  /** Numeric order: negative, zero, or positive as this cost is less than, equal to, or greater. */
  compare(other: Cost): number {
    return this.value < other.value ? -1 : this.value > other.value ? 1 : 0;
  }

  /** Equality by value. */
  equals(other: Cost): boolean {
    return this.value === other.value;
  }

  /** The value in .NET `double` form, e.g. `4.5`, `7`, `1E+17`. */
  toString(): string {
    return renderDouble(this.value);
  }
}

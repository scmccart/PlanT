import { matchesUnordered, type State } from "../fact_store/state.ts";
import type { QueryMatch } from "../fact_store/query_match.ts";
import type { Fact } from "../unification/fact.ts";
import { err, ok, type Result } from "../unification/result.ts";
import { Substitution } from "../unification/substitution.ts";
import { isVariable, type Variable } from "../unification/term.ts";
import { type Comparison, comparisonHoldsUnder } from "./numbers.ts";

/**
 * A construction-contract violation for {@link Goal}, returned as the `error` of a failed
 * {@link Result}; a value to inspect, so it does not extend `Error`.
 */
export class GoalShapeError {
  /**
   * Which rule was violated: a comparison uses a variable that none of the conditions holds, so it
   * could never be tested.
   */
  readonly kind = "unboundNumericVariable";
  /** The variable. */
  readonly variable: Variable;
  /** A human-readable message naming the variable and the rule. */
  readonly message: string;

  /** Builds an error for the unbound `variable`. */
  constructor(variable: Variable) {
    this.variable = variable;
    this.message =
      `the goal compares '${variable}', which appears in none of its facts; add a condition ` +
      `that holds '${variable}', or correct the name`;
    Object.freeze(this);
  }

  /** The message. */
  toString(): string {
    return this.message;
  }
}

/**
 * An existential conjunction of facts: `log(?x) ∧ felled(?x)` asks whether some object satisfies
 * both conditions at once, a variable shared across conditions being forced to one binding
 * everywhere. A goal can also hold comparisons, such as `?h <= 0` in
 * `hp(goblin, ?h), ?h <= 0`; the same binding has to make every condition a fact and every
 * comparison true. A goal is check-only: it answers whether a state satisfies it and under what
 * bindings. Goals are equal when their conditions and comparisons are equal in the same order.
 *
 * This module must not import `schema.ts` (the Operators/Goals peer rule).
 */
export class Goal {
  /** The conjunction's conditions, in the order they are matched. */
  readonly conditions: ReadonlyArray<Fact>;
  /** The comparisons that must be true under the binding that satisfies the conditions. */
  readonly comparisons: ReadonlyArray<Comparison>;

  private constructor(conditions: ReadonlyArray<Fact>, comparisons: ReadonlyArray<Comparison>) {
    this.conditions = conditions;
    this.comparisons = comparisons;
    Object.freeze(this);
  }

  /**
   * Builds a goal matched left to right in the given order. Infallible: the empty conjunction is
   * legal and trivially satisfied by every state. Copies `conditions`.
   */
  static of(conditions: Iterable<Fact>): Goal {
    return new Goal(Object.freeze([...conditions]), Object.freeze([]));
  }

  /**
   * Builds a goal from conditions and comparisons, copying both. Fails, naming the first such
   * variable, when a comparison uses a variable that occurs in no condition. Only the forward
   * strategies plan for a goal with a comparison.
   */
  static withComparisons(
    conditions: Iterable<Fact>,
    comparisons: Iterable<Comparison>,
  ): Result<Goal, GoalShapeError> {
    const goal = new Goal(Object.freeze([...conditions]), Object.freeze([...comparisons]));
    const unbound = goal.comparisons
      .flatMap((comparison) => comparison.variables())
      .find((variable) => !goal.conditions.some((condition) => mentions(condition, variable)));
    return unbound === undefined ? ok(goal) : err(new GoalShapeError(unbound));
  }

  /**
   * Lazily enumerates every solution: a backtracking left-to-right fold over `State.matches`
   * that threads each condition's extended substitution into the next. The empty goal yields
   * `Substitution.EMPTY` exactly once. Nothing is computed until pulled, and only as far as
   * the caller pulls.
   */
  *satisfy(state: State): IterableIterator<Substitution> {
    for (const bindings of this.#solve(state)) {
      if (this.comparisons.every((comparison) => comparisonHoldsUnder(comparison, bindings))) {
        yield bindings;
      }
    }
  }

  /** The first solution of {@link Goal.satisfy}, or `undefined` when the state has none. */
  isSatisfiedBy(state: State): Substitution | undefined {
    const first = this.satisfy(state).next();
    return first.done ? undefined : first.value;
  }

  /** Whether `other` has the same conditions and comparisons in the same order. */
  equals(other: Goal): boolean {
    return (
      this === other ||
      (this.conditions.length === other.conditions.length &&
        this.conditions.every((condition, i) => condition.equals(other.conditions[i])) &&
        this.comparisons.length === other.comparisons.length &&
        this.comparisons.every((comparison, i) => comparison.equals(other.comparisons[i])))
    );
  }

  // Iterative so the depth (one frame per condition) never touches the call stack: a goal of
  // any caller-constructible length must not throw. `stack[i]` iterates the matches of
  // `conditions[i]` under the substitution accumulated from conditions before it; iterators are
  // created only on demand, so nothing runs before the first pull.
  *#solve(state: State): IterableIterator<Substitution> {
    const count = this.conditions.length;
    if (count === 0) {
      yield Substitution.EMPTY;
      return;
    }
    const stack: Iterator<QueryMatch>[] = [state.matches(this.conditions[0], Substitution.EMPTY)];
    while (stack.length > 0) {
      const next = stack[stack.length - 1].next();
      if (next.done) {
        stack.pop();
      } else if (stack.length === count) {
        yield next.value.bindings;
      } else {
        stack.push(state.matches(this.conditions[stack.length], next.value.bindings));
      }
    }
  }
}

function mentions(fact: Fact, variable: Variable): boolean {
  return fact.args.some((term) => isVariable(term) && term.equals(variable));
}

/**
 * The comparisons of `goal` with a variable or more, all of which occur in `condition`.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function comparisonsOf(goal: Goal, condition: Fact): ReadonlyArray<Comparison> {
  return goal.comparisons.filter((comparison) => {
    const variables = comparison.variables();
    return variables.length > 0 && variables.every((variable) => mentions(condition, variable));
  });
}

/**
 * The conditions of `goal` that no fact of `state` meets, each taken on its own, in order. A fact
 * meets a condition when it matches it and makes true every comparison whose variables all occur
 * in it.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function unmetConditions(goal: Goal, state: State): Fact[] {
  return goal.conditions.filter((condition) => {
    const comparisons = comparisonsOf(goal, condition);
    for (const found of matchesUnordered(state, condition, Substitution.EMPTY)) {
      if (comparisons.every((c) => comparisonHoldsUnder(c, found.bindings))) return false;
    }
    return true;
  });
}

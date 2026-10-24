import type { State } from "../fact_store/state.ts";
import type { QueryMatch } from "../fact_store/query_match.ts";
import type { Fact } from "../unification/fact.ts";
import { Substitution } from "../unification/substitution.ts";

/**
 * An existential conjunction of facts: `log(?x) ∧ felled(?x)` asks whether some object satisfies
 * both conditions at once, a variable shared across conditions being forced to one binding
 * everywhere. A goal is check-only: it answers whether a state satisfies it and under what
 * bindings. Goals are equal when their conditions are equal in the same order.
 *
 * This module must not import `schema.ts` (the Operators/Goals peer rule).
 */
export class Goal {
  /** The conjunction's conditions, in the order they are matched. */
  readonly conditions: ReadonlyArray<Fact>;

  private constructor(conditions: ReadonlyArray<Fact>) {
    this.conditions = conditions;
    Object.freeze(this);
  }

  /**
   * Builds a goal matched left to right in the given order. Infallible: the empty conjunction is
   * legal and trivially satisfied by every state. Copies `conditions`.
   */
  static of(conditions: Iterable<Fact>): Goal {
    return new Goal(Object.freeze([...conditions]));
  }

  /**
   * Lazily enumerates every solution: a backtracking left-to-right fold over `State.matches`
   * that threads each condition's extended substitution into the next. The empty goal yields
   * `Substitution.EMPTY` exactly once. Nothing is computed until pulled, and only as far as
   * the caller pulls.
   */
  satisfy(state: State): IterableIterator<Substitution> {
    return this.#solve(state);
  }

  /** The first solution of {@link Goal.satisfy}, or `undefined` when the state has none. */
  isSatisfiedBy(state: State): Substitution | undefined {
    const first = this.satisfy(state).next();
    return first.done ? undefined : first.value;
  }

  /** Whether `other` has the same conditions in the same order. */
  equals(other: Goal): boolean {
    return (
      this === other ||
      (this.conditions.length === other.conditions.length &&
        this.conditions.every((condition, i) => condition.equals(other.conditions[i])))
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

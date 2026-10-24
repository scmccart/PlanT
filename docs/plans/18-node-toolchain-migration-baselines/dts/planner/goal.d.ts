import type { State } from "../fact_store/state.js";
import type { Fact } from "../unification/fact.js";
import { Substitution } from "../unification/substitution.js";
/**
 * An existential conjunction of facts: `log(?x) ∧ felled(?x)` asks whether some object satisfies
 * both conditions at once, a variable shared across conditions being forced to one binding
 * everywhere. A goal is check-only: it answers whether a state satisfies it and under what
 * bindings. Goals are equal when their conditions are equal in the same order.
 *
 * This module must not import `schema.ts` (the Operators/Goals peer rule).
 */
export declare class Goal {
    #private;
    /** The conjunction's conditions, in the order they are matched. */
    readonly conditions: ReadonlyArray<Fact>;
    private constructor();
    /**
     * Builds a goal matched left to right in the given order. Infallible: the empty conjunction is
     * legal and trivially satisfied by every state. Copies `conditions`.
     */
    static of(conditions: Iterable<Fact>): Goal;
    /**
     * Lazily enumerates every solution: a backtracking left-to-right fold over `State.matches`
     * that threads each condition's extended substitution into the next. The empty goal yields
     * `Substitution.EMPTY` exactly once. Nothing is computed until pulled, and only as far as
     * the caller pulls.
     */
    satisfy(state: State): IterableIterator<Substitution>;
    /** The first solution of {@link Goal.satisfy}, or `undefined` when the state has none. */
    isSatisfiedBy(state: State): Substitution | undefined;
    /** Whether `other` has the same conditions in the same order. */
    equals(other: Goal): boolean;
}

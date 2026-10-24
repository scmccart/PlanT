import { type Fact, type GroundFact } from "../unification/fact.js";
import type { Substitution } from "../unification/substitution.js";
import type { CandidateOrdering } from "./ordering.js";
import { QueryMatch } from "./query_match.js";
type Bucket = ReadonlyMap<string, GroundFact>;
type Buckets = ReadonlyMap<string, Bucket>;
/**
 * Returns the state's bucket map, `"functor/arity"` to fact-key to fact, so tests can observe
 * structural sharing by reference identity.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function bucketsOfState(state: State): Buckets;
/**
 * An immutable set of ground facts under the closed-world assumption, indexed by functor and
 * arity. The store is the state: derivations (`add`, `remove`, `apply`) return new values that
 * share every untouched bucket, by reference, with their parent. The maps are never handed out
 * mutably and no method mutates them after construction.
 */
export declare class State {
    #private;
    /** The number of facts in the state. */
    readonly size: number;
    private constructor();
    /** The state with no facts. */
    static empty(): State;
    /**
     * Builds a state from `facts`, dropping duplicates. `ordering`, when given, becomes the
     * default candidate order of `matches` and is carried through every derivation.
     */
    static fromFacts(facts: Iterable<GroundFact>, ordering?: CandidateOrdering): State;
    /** This state plus `fact`; returns `this` when the fact is already present. */
    add(fact: GroundFact): State;
    /** This state minus `fact`; returns `this` when the fact is absent. */
    remove(fact: GroundFact): State;
    /**
     * `(this - deletes) + adds`: deletes are applied first, so a fact in both lists ends up
     * present. Only the buckets the lists touch are rebuilt; the rest are shared with this state.
     * Emptied buckets are removed. Returns `this` when every delete is absent and every add is
     * already present; otherwise a new state (even if it equals this one, as for deleting and
     * re-adding the same fact).
     */
    apply(deletes: Iterable<GroundFact>, adds: Iterable<GroundFact>): State;
    /** Whether `fact` is in the state. */
    contains(fact: GroundFact): boolean;
    /** Every fact, bucket by bucket; the order is unspecified. */
    facts(): IterableIterator<GroundFact>;
    /**
     * Lazily yields one {@link QueryMatch} per fact that unifies with `pattern` under `theta`.
     * `theta` is applied to the pattern first. A pattern that is then ground is a pure membership
     * probe: it yields `theta` unchanged if the fact is present, nothing otherwise, and never
     * enumerates a bucket or consults an ordering. Otherwise only the pattern's functor/arity
     * bucket is enumerated, sorted by `ordering` (else the state's default ordering) if any.
     */
    matches(pattern: Fact, theta: Substitution, ordering?: CandidateOrdering): IterableIterator<QueryMatch>;
    /**
     * Set equality: same size, same number of buckets, and per bucket the same fact keys. The
     * ordering is excluded.
     */
    equals(other: State): boolean;
}
export {};

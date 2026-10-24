import type { GroundFact } from "../unification/fact.js";
import type { Substitution } from "../unification/substitution.js";
/** One answer to a `State.matches` query: the matching fact and the bindings that produced it. */
export declare class QueryMatch {
    /** The state fact that matched the pattern. */
    readonly fact: GroundFact;
    /** The substitution extended by unifying the pattern with `fact`. */
    readonly bindings: Substitution;
    private constructor();
    /** Builds a match from a fact and the bindings that produced it. */
    static create(fact: GroundFact, bindings: Substitution): QueryMatch;
    /** Structural equality: equal facts and equal bindings. */
    equals(other: QueryMatch): boolean;
}

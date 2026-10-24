import type { GroundFact } from "../unification/fact.ts";
import type { Substitution } from "../unification/substitution.ts";

/** One answer to a `State.matches` query: the matching fact and the bindings that produced it. */
export class QueryMatch {
  /** The state fact that matched the pattern. */
  readonly fact: GroundFact;
  /** The substitution extended by unifying the pattern with `fact`. */
  readonly bindings: Substitution;

  private constructor(fact: GroundFact, bindings: Substitution) {
    this.fact = fact;
    this.bindings = bindings;
    Object.freeze(this);
  }

  /** Builds a match from a fact and the bindings that produced it. */
  static create(fact: GroundFact, bindings: Substitution): QueryMatch {
    return new QueryMatch(fact, bindings);
  }

  /** Structural equality: equal facts and equal bindings. */
  equals(other: QueryMatch): boolean {
    return this.fact.equals(other.fact) && this.bindings.equals(other.bindings);
  }
}

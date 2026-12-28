import { type Fact, factKeyOf, type GroundFact } from "../unification/fact.ts";
import type { Substitution } from "../unification/substitution.ts";
import { unifyFacts } from "../unification/unify.ts";
import type { CandidateOrdering } from "./ordering.ts";
import { QueryMatch } from "./query_match.ts";

type Bucket = ReadonlyMap<string, GroundFact>;
type Buckets = ReadonlyMap<string, Bucket>;

/** The index key of a bucket. Injective: the arity is the text after the last slash. */
function bucketKey(functor: string, arity: number): string {
  return `${functor}/${arity}`;
}

function bucketKeyOf(fact: Fact | GroundFact): string {
  return bucketKey(fact.functor, fact.arity);
}

// Test-only window onto the inner maps, assigned in the class's static block.
let bucketsOf: (state: State) => Buckets;

// The unordered query, assigned in the class's static block.
let unordered: (state: State, pattern: Fact, theta: Substitution) => IterableIterator<QueryMatch>;

/**
 * Returns the state's bucket map, `"functor/arity"` to fact-key to fact, so tests can observe
 * structural sharing by reference identity.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function bucketsOfState(state: State): Buckets {
  return bucketsOf(state);
}

/**
 * `State.matches` with no ordering applied at all, not even the state's default: the matches come
 * in the bucket's own unspecified order. For the planner, which sorts a condition's matches itself
 * by the host's ordering and then the canonical order, so a sort here would be done twice.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function matchesUnordered(
  state: State,
  pattern: Fact,
  theta: Substitution,
): IterableIterator<QueryMatch> {
  return unordered(state, pattern, theta);
}

/**
 * An immutable set of ground facts under the closed-world assumption, indexed by functor and
 * arity. The store is the state: derivations (`add`, `remove`, `apply`) return new values that
 * share every untouched bucket, by reference, with their parent. The maps are never handed out
 * mutably and no method mutates them after construction.
 */
export class State {
  // Frozen, but `Object.freeze` cannot stop `Map.set`: the immutability guarantee is that no
  // public member exposes these maps (the `@internal` `bucketsOfState`, off the barrel, is the
  // only accessor).
  readonly #buckets: Buckets;
  readonly #ordering: CandidateOrdering | undefined;

  /** The number of facts in the state. */
  readonly size: number;

  private constructor(buckets: Buckets, size: number, ordering: CandidateOrdering | undefined) {
    this.#buckets = buckets;
    this.#ordering = ordering;
    this.size = size;
    Object.freeze(this);
  }

  static {
    bucketsOf = (state: State): Buckets => state.#buckets;
    unordered = (state: State, pattern: Fact, theta: Substitution): IterableIterator<QueryMatch> =>
      state.#matchesIn(pattern, theta, undefined);
  }

  /**
   * The default candidate ordering the state was given, or `undefined` when it was given none.
   * Every state derived from this one (`add`, `remove`, `apply`) reports the same value. The
   * planner reads it so that it can order the facts this ordering ranks equal.
   */
  get defaultOrdering(): CandidateOrdering | undefined {
    return this.#ordering;
  }

  /** The state with no facts. */
  static empty(): State {
    return new State(new Map(), 0, undefined);
  }

  /**
   * Builds a state from `facts`, dropping duplicates. `ordering`, when given, becomes the
   * default candidate order of `matches` and is carried through every derivation.
   */
  static fromFacts(facts: Iterable<GroundFact>, ordering?: CandidateOrdering): State {
    const working = new Map<string, Map<string, GroundFact>>();
    let size = 0;
    for (const fact of facts) {
      const key = bucketKeyOf(fact);
      let bucket = working.get(key);
      if (bucket === undefined) {
        bucket = new Map();
        working.set(key, bucket);
      }
      const factKey = factKeyOf(fact);
      if (!bucket.has(factKey)) {
        bucket.set(factKey, fact);
        size++;
      }
    }
    for (const bucket of working.values()) Object.freeze(bucket);
    return new State(Object.freeze(working), size, ordering);
  }

  /** This state plus `fact`; returns `this` when the fact is already present. */
  add(fact: GroundFact): State {
    return this.apply([], [fact]);
  }

  /** This state minus `fact`; returns `this` when the fact is absent. */
  remove(fact: GroundFact): State {
    return this.apply([fact], []);
  }

  /**
   * `(this - deletes) + adds`: deletes are applied first, so a fact in both lists ends up
   * present. Only the buckets the lists touch are rebuilt; the rest are shared with this state.
   * Emptied buckets are removed. Returns `this` when every delete is absent and every add is
   * already present; otherwise a new state (even if it equals this one, as for deleting and
   * re-adding the same fact).
   */
  apply(deletes: Iterable<GroundFact>, adds: Iterable<GroundFact>): State {
    let outer: Map<string, Bucket> | undefined;
    // Buckets already copied for this call; safe to mutate until frozen at the end.
    const copies = new Map<string, Map<string, GroundFact>>();
    let size = this.size;

    const current = (key: string): Bucket | undefined =>
      copies.get(key) ?? (outer ?? this.#buckets).get(key);
    const writable = (key: string): Map<string, GroundFact> => {
      let copy = copies.get(key);
      if (copy === undefined) {
        copy = new Map(this.#buckets.get(key));
        copies.set(key, copy);
        outer ??= new Map(this.#buckets);
        outer.set(key, copy);
      }
      return copy;
    };

    for (const fact of deletes) {
      const key = bucketKeyOf(fact);
      const factKey = factKeyOf(fact);
      if (!current(key)?.has(factKey)) continue;
      writable(key).delete(factKey);
      size--;
    }
    for (const fact of adds) {
      const key = bucketKeyOf(fact);
      const factKey = factKeyOf(fact);
      if (current(key)?.has(factKey)) continue;
      writable(key).set(factKey, fact);
      size++;
    }

    if (outer === undefined) return this;
    for (const [key, copy] of copies) {
      if (copy.size === 0) outer.delete(key);
      else Object.freeze(copy);
    }
    return new State(Object.freeze(outer), size, this.#ordering);
  }

  /** Whether `fact` is in the state. */
  contains(fact: GroundFact): boolean {
    return this.#buckets.get(bucketKeyOf(fact))?.has(factKeyOf(fact)) ?? false;
  }

  /**
   * Every fact, bucket by bucket. The order is unspecified: it can differ between two states that
   * hold the same facts. A host that needs a repeatable order sorts the facts with an ordering
   * that ranks no two facts equal.
   */
  *facts(): IterableIterator<GroundFact> {
    for (const bucket of this.#buckets.values()) yield* bucket.values();
  }

  /**
   * Lazily yields one {@link QueryMatch} per fact that unifies with `pattern` under `theta`.
   * `theta` is applied to the pattern first. A pattern that is then ground is a pure membership
   * probe: it yields `theta` unchanged if the fact is present, nothing otherwise, and never
   * enumerates a bucket or consults an ordering. Otherwise only the pattern's functor/arity
   * bucket is enumerated, sorted by `ordering` (else the state's default ordering) if any.
   *
   * The order of the matches is unspecified wherever that ordering does not decide it: between
   * facts it ranks equal, and between all facts when there is no ordering. It can differ between
   * two states that hold the same facts. A host that needs a repeatable order supplies an
   * ordering that ranks no two facts equal. The planner does not rely on this order: it sorts a
   * condition's matches itself.
   */
  matches(
    pattern: Fact,
    theta: Substitution,
    ordering?: CandidateOrdering,
  ): IterableIterator<QueryMatch> {
    return this.#matchesIn(pattern, theta, ordering ?? this.#ordering);
  }

  *#matchesIn(
    pattern: Fact,
    theta: Substitution,
    effective: CandidateOrdering | undefined,
  ): IterableIterator<QueryMatch> {
    const applied = theta.applyFact(pattern);
    const ground = applied.toGround();
    if (ground !== undefined) {
      if (this.contains(ground)) yield QueryMatch.create(ground, theta);
      return;
    }

    const bucket = this.#buckets.get(bucketKeyOf(applied));
    if (bucket === undefined) return;

    let candidates: Iterable<GroundFact> = bucket.values();
    if (effective !== undefined) candidates = [...candidates].sort(effective);

    for (const candidate of candidates) {
      const bindings = unifyFacts(applied, candidate.toFact(), theta);
      if (bindings !== undefined) yield QueryMatch.create(candidate, bindings);
    }
  }

  /**
   * Set equality: same size, same number of buckets, and per bucket the same fact keys. The
   * ordering is excluded.
   */
  equals(other: State): boolean {
    if (this === other || this.#buckets === other.#buckets) return true;
    if (this.size !== other.size || this.#buckets.size !== other.#buckets.size) return false;
    for (const [key, bucket] of this.#buckets) {
      const theirs = other.#buckets.get(key);
      if (theirs === undefined) return false;
      if (theirs === bucket) continue;
      if (theirs.size !== bucket.size) return false;
      for (const factKey of bucket.keys()) if (!theirs.has(factKey)) return false;
    }
    return true;
  }
}

import type { GroundFact } from "../unification/fact.ts";

/**
 * Orders candidate facts within a bucket: the `Array.prototype.sort` comparator contract
 * (negative, zero, or positive). It affects the order `State.matches` yields candidates and
 * never state equality.
 */
export type CandidateOrdering = (a: GroundFact, b: GroundFact) => number;

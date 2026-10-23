/**
 * The fact store layer: immutable, indexed fact-set states and pattern queries over them. It
 * depends only on the unification layer; the planner depends on both.
 *
 * @module
 */

export type { CandidateOrdering } from "./ordering.ts";
export { QueryMatch } from "./query_match.ts";
export { State } from "./state.ts";

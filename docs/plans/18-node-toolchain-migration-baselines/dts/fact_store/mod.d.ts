/**
 * The fact store layer: immutable, indexed fact-set states and pattern queries over them. It
 * depends only on the unification layer; the planner depends on both.
 *
 * @module
 */
export type { CandidateOrdering } from "./ordering.js";
export { QueryMatch } from "./query_match.js";
export { State } from "./state.js";

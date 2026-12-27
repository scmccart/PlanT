/**
 * The reference answer to one measured goal (openspec change `solve-rate-yardstick`, design
 * decision 4).
 *
 * @module
 */

/** The three kinds of reference answer, as a reference file spells them. */
export type AnswerKind = "solvable" | "impossible" | "holdsAtStart";

/**
 * What the exhaustive search says of one measured goal.
 *
 * - `holdsAtStart`: the start state satisfies the goal.
 * - `solvable`: some other reachable state satisfies it, and `leastCost` is the least total cost
 *   of reaching one.
 * - `impossible`: no reachable state satisfies it.
 */
export type Answer =
  | { readonly answer: "solvable"; readonly leastCost: number }
  | { readonly answer: "impossible" }
  | { readonly answer: "holdsAtStart" };

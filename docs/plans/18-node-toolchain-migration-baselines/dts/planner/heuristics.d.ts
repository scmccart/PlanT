import type { State } from "../fact_store/state.js";
import type { Fact } from "../unification/fact.js";
import type { Substitution } from "../unification/substitution.js";
/**
 * A pluggable search-ordering strategy: given the conditions still open at a search node, the
 * bindings accumulated so far, and the initial state the plan must start from, estimates how far
 * that node is from a solution. Higher means farther; `0` means "looks solved".
 *
 * Host contract, documented rather than policed: the function must be pure and must never return
 * a negative or `NaN` value. A misbehaving heuristic degrades search ordering, never soundness.
 */
export type PlanningHeuristic = (open: ReadonlyArray<Fact>, theta: Substitution, initial: State) => number;
/**
 * The default heuristic: counts the open conditions for which `initial` has no match at all
 * under `theta`. A condition already resolvable against the initial state costs nothing further;
 * one that is not costs at least one operator.
 *
 * Not admissible when one operator's add list achieves several open conditions at once: the
 * count then overestimates the operators needed, so plans are near-optimal rather than provably
 * cheapest. It remains sound; only search order and, in that case, optimality are affected.
 */
export declare function unsatisfiedConditionCount(open: ReadonlyArray<Fact>, theta: Substitution, initial: State): number;

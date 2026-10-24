import type { State } from "../fact_store/state.js";
import { type Fact } from "../unification/fact.js";
import { type Result } from "../unification/result.js";
import { Substitution } from "../unification/substitution.js";
import type { Goal } from "./goal.js";
import { type HeapKeyed, SearchHeap } from "./heap.js";
import { PlannerOptions } from "./options.js";
import { Plan } from "./plan.js";
import type { OperatorSchema } from "./schema.js";
import type { SchemaSet } from "./schema_set.js";
/**
 * How a bounded planning call ended without producing a plan. Closed by design (ADR-0002,
 * ADR-0005): hosts match it completely.
 *
 * - `searchExhausted`: the open list emptied with no solution node (not even an unground one).
 *   Not proof that no plan exists; see the planner design's "Completeness Boundary".
 * - `iterationLimitReached`: `maxIterations` expansions happened before a solution was found.
 * - `timeoutReached`: `timeoutMs` elapsed before a solution was found.
 * - `cancelled`: the host's `AbortSignal` was aborted before a solution was found.
 * - `ungroundPlanStep`: the search exhausted having reached only solution nodes whose steps could
 *   not be fully grounded (ADR-0005); `PlanningFailure.ungrounded` names the first.
 */
export type PlanningFailureKind = "searchExhausted" | "iterationLimitReached" | "timeoutReached" | "cancelled" | "ungroundPlanStep";
/**
 * Names the schema and the first offending symbol of an `ungroundPlanStep` failure: in practice a
 * parameter's display form without its standardize-apart generation, e.g. `?to`.
 */
export declare class UngroundedStep {
    /** The name of the schema whose step could not be fully grounded. */
    readonly schemaName: string;
    /** The display form of the first offending parameter or fact. */
    readonly offendingSymbol: string;
    /** Builds the payload for `schemaName` and `offendingSymbol`. */
    constructor(schemaName: string, offendingSymbol: string);
    /** Structural equality. */
    equals(other: UngroundedStep): boolean;
    /** `schema 'Explore', symbol '?to'`. */
    toString(): string;
}
/**
 * Search effort and progress from one planning call, attached to both outcomes.
 * Diagnostics travel beside the plan rather than on it, keeping plan equality about the plan.
 */
export declare class PlanningDiagnostics {
    /** How many search nodes were popped from the open list and expanded. */
    readonly nodesExpanded: number;
    /** Time spent in the search, in milliseconds on the call's configured clock. */
    readonly elapsedMs: number;
    /**
     * The open condition set of the best node seen (lowest heuristic estimate, ties by lowest
     * total cost), in the canonical condition order so goal order never leaks. Empty on success.
     */
    readonly closestGoalSet: ReadonlyArray<Fact>;
    /** The step count of the partial plan `closestGoalSet` was taken from. */
    readonly closestPartialPlanLength: number;
    /** Whether any branch was cut short by `maxPlanLength`. */
    readonly planLengthBoundPruned: boolean;
    /** Builds diagnostics; copies and freezes `closestGoalSet`. */
    constructor(nodesExpanded: number, elapsedMs: number, closestGoalSet: Iterable<Fact>, closestPartialPlanLength: number, planLengthBoundPruned: boolean);
}
/** The success side of a planning call: the ground plan plus how much search it took. */
export declare class PlanningSuccess {
    /** Discriminant. */
    readonly kind = "success";
    /** The ground plan found. */
    readonly plan: Plan;
    /** How much search it took. */
    readonly diagnostics: PlanningDiagnostics;
    /** Builds a success from its parts. */
    constructor(plan: Plan, diagnostics: PlanningDiagnostics);
}
/** The failure side of a planning call: which bound ended the search, and how far it got. */
export declare class PlanningFailure {
    /** Discriminant. */
    readonly kind = "failure";
    /** The ADR-governed reason the search ended without a plan. */
    readonly failureKind: PlanningFailureKind;
    /** How far the search got. */
    readonly diagnostics: PlanningDiagnostics;
    /** Present only when `failureKind` is `"ungroundPlanStep"`. */
    readonly ungrounded: UngroundedStep | undefined;
    /** Builds a failure; `ungrounded` is supplied only for `"ungroundPlanStep"`. */
    constructor(failureKind: PlanningFailureKind, diagnostics: PlanningDiagnostics, ungrounded?: UngroundedStep);
    /** `iterationLimitReached (nodes expanded: 3)`, plus the ungrounded payload when present. */
    toString(): string;
}
/** The result of a planning call; switch on `kind` (or on `failureKind` within a failure). */
export type PlanningOutcome = PlanningSuccess | PlanningFailure;
/**
 * A pending constraint recorded by a clobber probe (ADR-0009): `deleted` and `needed` were found
 * merely unifiable, so they are forbidden from ever denoting the same fact under the branch's
 * substitution. The pair is the negated most general unifier, so a multi-argument clobber needs
 * no per-argument disequalities. Never shown to a host.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export interface Nogood {
    /** The delete effect of a regressed instance. */
    readonly deleted: Fact;
    /** The condition the plan still needed. */
    readonly needed: Fact;
}
/**
 * The partial plan as a persistent cons list: prepending shares the whole tail.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export interface PlanLink {
    readonly schema: OperatorSchema;
    readonly next: PlanLink | undefined;
    readonly length: number;
}
/** @internal A node of the regressive A* search; exported for tests only. */
export interface SearchNode extends HeapKeyed {
    readonly open: ReadonlyArray<Fact>;
    readonly protected: ReadonlyArray<Fact>;
    readonly theta: Substitution;
    readonly plan: PlanLink | undefined;
    readonly g: number;
    readonly nogoods: ReadonlyArray<Nogood>;
}
/** @internal The call-local search state; exported for tests only. */
export interface Search {
    readonly heap: SearchHeap<SearchNode>;
    sequence: number;
    nodesExpanded: number;
    planLengthBoundPruned: boolean;
    bestOpen: ReadonlyArray<Fact>;
    bestPlanLength: number;
    bestH: number;
    bestF: number;
}
/**
 * A fresh search state whose diagnostics start at `goal`'s own conditions.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function newSearch(goal: Goal): Search;
/**
 * Assigns the next sequence number and pushes the node; a node that is never pushed (pruned or
 * violated) must therefore be rejected before this call.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function pushNode(search: Search, options: PlannerOptions, initial: State, parts: Omit<SearchNode, "f" | "sequence">): void;
/**
 * Searches for a plan achieving `goal` from `initial` using `schemas`. Every expected outcome is
 * a returned value, never a throw: a plan, or a failure carrying the reason and diagnostics.
 * Pure; all search state is local to the call.
 */
export declare function plan(initial: State, schemas: SchemaSet, goal: Goal, options?: PlannerOptions): PlanningOutcome;
/** @internal Exported for tests only. */
export declare function expandNode(node: SearchNode, initial: State, schemas: SchemaSet, options: PlannerOptions, tables: SelectionTables, search: Search): void;
/** @internal Exported for tests only. */
export declare function resolveMove(node: SearchNode, condition: Fact, openWithout: ReadonlyArray<Fact>, initial: State, options: PlannerOptions, search: Search): void;
/** @internal Exported for tests only. */
export declare function regressMove(node: SearchNode, condition: Fact, openWithout: ReadonlyArray<Fact>, initial: State, schemas: SchemaSet, options: PlannerOptions, search: Search): void;
/**
 * The outcome of probing one delete effect against one needed condition under a substitution.
 * The same probe answers recording (rule 1, with a branch's θ″) and checking (rule 2, with a
 * child's θ against an existing nogood's two facts).
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export type ClobberProbe = {
    readonly kind: "noClobber";
} | {
    readonly kind: "prune";
} | {
    readonly kind: "constrain";
    readonly nogood: Nogood;
};
/**
 * Probes `deleted` against `needed` under `theta`, discarding whatever substitution a successful
 * unification yields: no unifier is `noClobber` (permanent, since θ only grows); a unifier that
 * adds no binding means the facts are already identical, `prune`; otherwise they merely might
 * become identical, so `constrain` carries the nogood. `unifyFacts` returns `theta` itself
 * exactly when no binding was added, which makes the identical test a reference comparison.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function probeClobber(deleted: Fact, needed: Fact, theta: Substitution): ClobberProbe;
/**
 * Rule 2 (checking): walks `nogoods` in order under `theta`. A violated (identical) nogood makes
 * the child unpushable, reported as `undefined`; a settled (no longer unifiable) one is dropped
 * for good; the rest stay pending in walk order. The pending list keeps at most one nogood per
 * equivalence class, where two are equivalent under θ when their deleted facts walk to identical
 * terms and their needed facts do; the first in walk order wins.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function checkNogoods(nogoods: Iterable<Nogood>, theta: Substitution): Nogood[] | undefined;
/**
 * One discharge outcome: the substitution after every discharge folded into the branch, and the
 * positions in the remaining open conditions it discharges (positions, not facts, so a duplicate
 * fact elsewhere is never over-removed).
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export interface DischargeBranch {
    /** The substitution after every discharge in this branch. */
    readonly theta: Substitution;
    /** Indices into the remaining open conditions that the instance discharged. */
    readonly discharged: ReadonlyArray<number>;
}
/**
 * ADR-0008 decision 1: walks the remaining open conditions in canonical order, carrying a
 * substitution, and forks only where a discharge would introduce a binding. A free match (θ″
 * equals θ under ADR-0006 walked-resolution equality) suppresses only the not-discharged branch
 * for that condition; every binding-introducing effect still forks its own branch, with two
 * effects yielding the same θ″ collapsing to one. The free branch is pushed first: push order is
 * load-bearing, because it assigns the tie-break sequence numbers.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function enumerateDischarges(canonicalOrder: ReadonlyArray<number>, standardized: OperatorSchema, thetaPrime: Substitution, openWithout: ReadonlyArray<Fact>): ReadonlyArray<DischargeBranch>;
type Relation = ReadonlyMap<string, ReadonlySet<string>>;
interface Relations {
    readonly needs: Relation;
    readonly supplies: Relation;
    readonly destroys: Relation;
}
/**
 * The per-call selection tables: candidate-count buckets keyed by `functor/arity`, plus the
 * `needs`/`supplies`/`destroys` relations, built lazily on the first tie that needs them.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export interface SelectionTables {
    /** Matching initial-state facts plus add effects sharing the key, across all schemas. */
    readonly counts: ReadonlyMap<string, number>;
    /** The three relations, built on first use and cached for the rest of the call. */
    relations(): Relations;
}
/**
 * Builds the selection tables for one planning call.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function buildSelectionTables(initial: State, schemas: SchemaSet): SelectionTables;
/**
 * Fewest-candidates-first, then consumer-first, then destroyers-first, then canonical order.
 * By default returns the single winner; with `branch` set, every condition tied for the fewest
 * candidates, in canonical order. A pure function of the open set, the tables, and `branch`:
 * never of the order the host wrote the goal in.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export declare function selectConditions(open: ReadonlyArray<Fact>, tables: SelectionTables, branch: boolean): number[];
/**
 * Extracts the ground plan from a solution node, or the first {@link UngroundedStep} (ADR-0005).
 * A solution that reaches here carrying a pending nogood is an internal invariant break.
 *
 * @internal Exported for tests only.
 */
export declare function extractSolution(node: SearchNode, goal: Goal, initial: State): Result<Plan, UngroundedStep>;
export {};

import { matchesUnordered, type State } from "../fact_store/state.ts";
import { compareCanonical, type Fact, factKeyOf, type GroundFact } from "../unification/fact.ts";
import { err, ok, type Result } from "../unification/result.ts";
import { Substitution } from "../unification/substitution.ts";
import { type Constant, isVariable, type Variable } from "../unification/term.ts";
import { unifyFacts } from "../unification/unify.ts";
import { Cost } from "./cost.ts";
import { debugAssert } from "./debug_assert.ts";
import type { Goal } from "./goal.ts";
import { type HeapKeyed, SearchHeap } from "./heap.ts";
import { PlannerOptions } from "./options.ts";
import { Plan, PlanStep } from "./plan.ts";
import type { ActionCost, OperatorSchema } from "./schema.ts";
import type { SchemaSet } from "./schema_set.ts";
import type {
  RejectionReason,
  SearchCandidate,
  SearchMove,
  SearchObserver,
} from "./search_event.ts";

/**
 * How a bounded planning call ended without producing a plan. Closed by design (ADR-0002,
 * ADR-0005): hosts match it completely.
 *
 * - `searchExhausted`: the search finished without reaching a solution node, not even an unground
 *   one. With `maxSelectionRevisits` unbounded, the default, the goal has no plan within
 *   `maxPlanLength`. ADR-0020 states this claim and proves it;
 *   `PlanningDiagnostics.planLengthBoundPruned` says whether the length limit cut anything. With
 *   `maxSelectionRevisits` set, it means only that this search found no plan: one may exist whose
 *   last step achieves a condition the search did not try (`docs/designs/planner.md`,
 *   "Completeness Boundary").
 * - `iterationLimitReached`: `maxIterations` expansions happened before a solution was found.
 * - `nodeLimitReached`: the search needed to create one more node than `maxNodesCreated` allows.
 *   The iteration limit caps the nodes popped and this caps the nodes pushed: a node that had
 *   passed every other check could not be pushed, so `PlanningDiagnostics.nodesCreated` equals the
 *   limit. The search stops there, inside the expansion, and does not look through the nodes
 *   already created for a solution. Remedy: raise `maxNodesCreated`, pass `null` to remove it for
 *   the call, or shrink the search.
 * - `timeoutReached`: `timeoutMs` elapsed before a solution was found.
 * - `cancelled`: the host's `AbortSignal` was aborted before a solution was found.
 * - `ungroundPlanStep`: the search exhausted having reached only solution nodes whose steps could
 *   not be fully grounded (ADR-0005); `PlanningFailure.ungrounded` names the first. Remedy: pass
 *   a ground goal, or give the schema a precondition that binds the parameter against a state fact.
 */
export type PlanningFailureKind =
  | "searchExhausted"
  | "iterationLimitReached"
  | "nodeLimitReached"
  | "timeoutReached"
  | "cancelled"
  | "ungroundPlanStep";

/**
 * Names the schema and the first offending symbol of an `ungroundPlanStep` failure: in practice a
 * parameter's display form without its standardize-apart generation, e.g. `?to`.
 */
export class UngroundedStep {
  /** The name of the schema whose step could not be fully grounded. */
  readonly schemaName: string;
  /** The display form of the first offending parameter or fact. */
  readonly offendingSymbol: string;

  /** Builds the payload for `schemaName` and `offendingSymbol`. */
  constructor(schemaName: string, offendingSymbol: string) {
    this.schemaName = schemaName;
    this.offendingSymbol = offendingSymbol;
    Object.freeze(this);
  }

  /** Structural equality. */
  equals(other: UngroundedStep): boolean {
    return this.schemaName === other.schemaName && this.offendingSymbol === other.offendingSymbol;
  }

  /** `schema 'Explore', symbol '?to'`. */
  toString(): string {
    return `schema '${this.schemaName}', symbol '${this.offendingSymbol}'`;
  }
}

/**
 * Search effort and progress from one planning call, attached to both outcomes.
 * Diagnostics travel beside the plan rather than on it, keeping plan equality about the plan.
 */
export class PlanningDiagnostics {
  /** How many search nodes were popped from the open list and expanded. */
  readonly nodesExpanded: number;
  /**
   * How many search nodes were pushed onto the open list, the root included. It is at least
   * `nodesExpanded`, it equals the number of `nodeCreated` events an observer receives, and it
   * never exceeds `maxNodesCreated`. Zero when the goal already held, because no search ran.
   */
  readonly nodesCreated: number;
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
  constructor(
    nodesExpanded: number,
    nodesCreated: number,
    elapsedMs: number,
    closestGoalSet: Iterable<Fact>,
    closestPartialPlanLength: number,
    planLengthBoundPruned: boolean,
  ) {
    this.nodesExpanded = nodesExpanded;
    this.nodesCreated = nodesCreated;
    this.elapsedMs = elapsedMs;
    this.closestGoalSet = Object.freeze([...closestGoalSet]);
    this.closestPartialPlanLength = closestPartialPlanLength;
    this.planLengthBoundPruned = planLengthBoundPruned;
    Object.freeze(this);
  }
}

/** The success side of a planning call: the ground plan plus how much search it took. */
export class PlanningSuccess {
  /** Discriminant. */
  readonly kind = "success";
  /** The ground plan found. */
  readonly plan: Plan;
  /** How much search it took. */
  readonly diagnostics: PlanningDiagnostics;

  /** Builds a success from its parts. */
  constructor(plan: Plan, diagnostics: PlanningDiagnostics) {
    this.plan = plan;
    this.diagnostics = diagnostics;
    Object.freeze(this);
  }
}

/** The failure side of a planning call: which bound ended the search, and how far it got. */
export class PlanningFailure {
  /** Discriminant. */
  readonly kind = "failure";
  /** The ADR-governed reason the search ended without a plan. */
  readonly failureKind: PlanningFailureKind;
  /** How far the search got. */
  readonly diagnostics: PlanningDiagnostics;
  /** Present only when `failureKind` is `"ungroundPlanStep"`. */
  readonly ungrounded: UngroundedStep | undefined;

  /** Builds a failure; `ungrounded` is supplied only for `"ungroundPlanStep"`. */
  constructor(
    failureKind: PlanningFailureKind,
    diagnostics: PlanningDiagnostics,
    ungrounded?: UngroundedStep,
  ) {
    this.failureKind = failureKind;
    this.diagnostics = diagnostics;
    this.ungrounded = ungrounded;
    Object.freeze(this);
  }

  /** `iterationLimitReached (nodes expanded: 3)`, plus the ungrounded payload when present. */
  toString(): string {
    const suffix = this.ungrounded === undefined ? "" : ` [${this.ungrounded}]`;
    return `${this.failureKind} (nodes expanded: ${this.diagnostics.nodesExpanded})${suffix}`;
  }
}

/** The result of a planning call; switch on `kind` (or on `failureKind` within a failure). */
export type PlanningOutcome = PlanningSuccess | PlanningFailure;

// --- internal search machinery (openspec/changes/archive/2026-10-24-typescript-port/design.md) ---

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

// One node of the regressive A* search. `open` and `protected` hold conditions unsubstituted:
// θ is applied at match/clobber time. `plan` is in execution order (regress prepends).
// `nogoods` are the pending ADR-0009 constraints, kept in walk order. `revisits` is how many moves
// on the path from the root were made for an alternative (ADR-0020).
/** @internal A node of the regressive A* search; exported for tests only. */
export interface SearchNode extends HeapKeyed {
  readonly open: ReadonlyArray<Fact>;
  readonly protected: ReadonlyArray<Fact>;
  readonly theta: Substitution;
  readonly plan: PlanLink | undefined;
  readonly g: number;
  readonly nogoods: ReadonlyArray<Nogood>;
  readonly revisits: number;
}

/** @internal The call-local search state; exported for tests only. */
export interface Search {
  readonly heap: SearchHeap<SearchNode>;
  sequence: number;
  nodesExpanded: number;
  // Sticky: set when `maxPlanLength` cuts any branch, so exhaustion can be read as a cap artifact.
  planLengthBoundPruned: boolean;
  // The best node seen across every node ever pushed, root included, so a bound trip still
  // reports how close the search got.
  bestOpen: ReadonlyArray<Fact>;
  bestPlanLength: number;
  bestH: number;
  bestF: number;
  // The running pass's limit on `SearchNode.revisits`; `undefined` is no limit.
  revisitLimit: number | undefined;
  // Whether that limit has kept the running pass from trying an alternative.
  withheld: boolean;
}

/**
 * A fresh search state whose diagnostics start at `goal`'s own conditions.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function newSearch(goal: Goal): Search {
  return {
    heap: new SearchHeap<SearchNode>(),
    sequence: 0,
    nodesExpanded: 0,
    planLengthBoundPruned: false,
    bestOpen: goal.conditions,
    bestPlanLength: 0,
    bestH: Number.POSITIVE_INFINITY,
    bestF: Number.POSITIVE_INFINITY,
    revisitLimit: undefined,
    withheld: false,
  };
}

function planLength(plan: PlanLink | undefined): number {
  return plan?.length ?? 0;
}

function evaluateCost(cost: ActionCost, theta: Substitution, initial: State): Cost {
  return cost.kind === "static" ? cost.cost : cost.evaluate(theta, initial);
}

/**
 * Assigns the next sequence number and pushes the node; a node that is never pushed (pruned or
 * violated) must therefore be rejected before this call. `origin` says where the node came from,
 * for the observer; it is absent for the root and when nothing observes the search.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function pushNode(
  search: Search,
  options: PlannerOptions,
  initial: State,
  parts: Omit<SearchNode, "f" | "sequence">,
  origin?: { readonly parent: number; readonly move: SearchMove },
): void {
  const sequence = search.sequence++;
  const h = options.heuristic(parts.open, parts.theta, initial);
  const f = parts.g + h;
  if (h < search.bestH || (h === search.bestH && f < search.bestF)) {
    search.bestH = h;
    search.bestF = f;
    search.bestOpen = parts.open;
    search.bestPlanLength = planLength(parts.plan);
  }
  search.heap.push({ ...parts, f, sequence });
  options.observer?.(
    Object.freeze({
      kind: "nodeCreated",
      node: sequence,
      parent: origin?.parent,
      move: origin?.move,
      open: applyAll(parts.open, parts.theta),
      g: parts.g,
      h,
      planLength: planLength(parts.plan),
    }),
  );
}

// Event values are built only when an observer is present; every caller tests for one first.
function applyAll(facts: ReadonlyArray<Fact>, theta: Substitution): ReadonlyArray<Fact> {
  return Object.freeze(facts.map((fact) => theta.applyFact(fact)));
}

function reportRejection(
  observer: SearchObserver,
  node: SearchNode,
  condition: Fact,
  candidate: SearchCandidate,
  reason: RejectionReason,
): void {
  observer(
    Object.freeze({
      kind: "candidateRejected",
      node: node.sequence,
      condition: node.theta.applyFact(condition),
      candidate: Object.freeze(candidate),
      reason: Object.freeze(reason),
    }),
  );
}

// Milliseconds since `start` on the call's clock, saturating at zero like Rust's
// `Instant::duration_since`: a host clock that runs backwards or returns NaN reads as no time.
function elapsedSince(options: PlannerOptions, start: number): number {
  const elapsed = options.clock() - start;
  return Math.max(elapsed || 0, 0);
}

function diagnosticsOf(
  search: Search,
  options: PlannerOptions,
  start: number,
): PlanningDiagnostics {
  return new PlanningDiagnostics(
    search.nodesExpanded,
    search.sequence,
    elapsedSince(options, start),
    [...search.bestOpen].sort(compareCanonical),
    search.bestPlanLength,
    search.planLengthBoundPruned,
  );
}

/**
 * Searches for a plan achieving `goal` from `initial` using `schemas`. Every expected outcome is
 * a returned value, never a throw: a plan, or a failure carrying the reason and diagnostics.
 * Pure; all search state is local to the call.
 */
export function plan(
  initial: State,
  schemas: SchemaSet,
  goal: Goal,
  options: PlannerOptions = PlannerOptions.DEFAULT,
): PlanningOutcome {
  const start = options.clock();

  // Goal-already-satisfied fast path: the empty plan, with zero expansions (not one).
  if (goal.isSatisfiedBy(initial) !== undefined) {
    return new PlanningSuccess(
      Plan.create([], goal, Cost.ZERO),
      new PlanningDiagnostics(0, 0, elapsedSince(options, start), [], 0, false),
    );
  }

  const tables = buildSelectionTables(initial, schemas);
  const search = newSearch(goal);
  // The first solution node that failed to ground, reported only if the search exhausts.
  const first: FirstUngrounded = { found: undefined };

  for (const [index, pass] of passes(options).entries()) {
    const end = runPass(
      pass,
      index > 0,
      initial,
      schemas,
      goal,
      options,
      tables,
      search,
      first,
      start,
    );
    if (end === "outOfShare") continue;
    if (end !== "emptied") return end;
    // It withheld nothing, so a wider pass would only repeat it.
    if (!search.withheld) break;
  }

  // Exhaustion. The last pass has no share to run out of, so the open list is empty.
  if (first.found === undefined) {
    return new PlanningFailure("searchExhausted", diagnosticsOf(search, options, start));
  }
  // Exhaustion's counters, but the closest node is the skipped solution itself.
  const base = diagnosticsOf(search, options, start);
  return new PlanningFailure(
    "ungroundPlanStep",
    new PlanningDiagnostics(
      base.nodesExpanded,
      base.nodesCreated,
      base.elapsedMs,
      [],
      first.found.planLength,
      base.planLengthBoundPruned,
    ),
    first.found.step,
  );
}

// One pass of the search (design "Preferred Conditions and Alternatives").
interface Pass {
  readonly revisitLimit: number | undefined;
  // The iterations the pass may use; `undefined`, for the last pass only, means all that are left.
  readonly share: number | undefined;
}

// The first pass's least share, unless the whole cap is smaller. It makes certain that a call with
// a cap of this or less gives the first pass every iteration it would have had alone.
const FIRST_PASS_MINIMUM = 1_000;

// The iteration cap that a call without one divides between its early passes. Without it, a first
// pass that never ends would keep the others from starting.
const SHARED_CAP_WHEN_UNBOUNDED = 20_000;

// The passes of a call, in order.
function passes(options: PlannerOptions): Pass[] {
  const cap = options.maxIterations ?? SHARED_CAP_WHEN_UNBOUNDED;
  const quarter = Math.floor(cap / 4);
  const last = options.maxSelectionRevisits;
  const early: ReadonlyArray<readonly [limit: number, share: number]> = [
    [0, Math.max(quarter, Math.min(FIRST_PASS_MINIMUM, cap))],
    [1, quarter],
    [2, quarter],
  ];
  return [
    ...early
      .filter(
        ([limit, share]) => (last === undefined || limit < last) && (limit === 0 || share > 0),
      )
      .map(([revisitLimit, share]) => ({ revisitLimit, share })),
    { revisitLimit: last, share: undefined },
  ];
}

// The first unground solution of a call, carried from pass to pass.
interface FirstUngrounded {
  found: { readonly step: UngroundedStep; readonly planLength: number } | undefined;
}

// How a pass ended: with the call's result (a plan, or a bound that spans the call), with an empty
// open list, or with its share used and its open list not empty.
type PassEnd = PlanningOutcome | "emptied" | "outOfShare";

// One pass: a search from a new root with an empty open list. The counts, the sequence numbers and
// the best node in `search`, and `first`, carry on from the pass before.
function runPass(
  pass: Pass,
  announce: boolean,
  initial: State,
  schemas: SchemaSet,
  goal: Goal,
  options: PlannerOptions,
  tables: SelectionTables,
  search: Search,
  first: FirstUngrounded,
  start: number,
): PassEnd {
  search.heap.clear();
  search.revisitLimit = pass.revisitLimit;
  search.withheld = false;
  const startedAt = search.nodesExpanded;

  // The push checkpoint covers the root too: a limit of zero fails here, before any event and
  // before the first bound check, so it is reported even when the call is already cancelled.
  const rootBlocked = checkNodeLimit(search, options);
  if (rootBlocked !== undefined) {
    return new PlanningFailure(rootBlocked, diagnosticsOf(search, options, start));
  }
  if (announce && options.observer !== undefined) {
    const left =
      options.maxIterations === undefined ? undefined : options.maxIterations - startedAt;
    options.observer(
      Object.freeze({
        kind: "passStarted",
        maxRevisits: pass.revisitLimit,
        iterations:
          pass.share === undefined || left === undefined
            ? (pass.share ?? left)
            : Math.min(pass.share, left),
      }),
    );
  }
  pushNode(search, options, initial, {
    open: goal.conditions,
    protected: [],
    theta: Substitution.EMPTY,
    plan: undefined,
    g: 0,
    nogoods: [],
    revisits: 0,
  });

  for (;;) {
    // Bound checkpoint (ADR-0002), pinned order: cancellation, iterations, timeout, an empty open
    // list, the pass's share. The signal is only polled, never listened to and its reason never
    // read; the clock is consulted here only when a timeout is set.
    if (options.signal?.aborted) {
      return new PlanningFailure("cancelled", diagnosticsOf(search, options, start));
    }
    if (options.maxIterations !== undefined && search.nodesExpanded >= options.maxIterations) {
      return new PlanningFailure("iterationLimitReached", diagnosticsOf(search, options, start));
    }
    if (options.timeoutMs !== undefined && elapsedSince(options, start) >= options.timeoutMs) {
      return new PlanningFailure("timeoutReached", diagnosticsOf(search, options, start));
    }

    if (search.heap.size === 0) return "emptied";
    if (pass.share !== undefined && search.nodesExpanded - startedAt >= pass.share) {
      return "outOfShare";
    }

    const node = search.heap.pop();
    search.nodesExpanded++;
    options.observer?.(Object.freeze({ kind: "nodeExpanded", node: node.sequence }));

    if (node.open.length === 0) {
      const solution = extractSolution(node, goal, initial);
      if (solution.ok) {
        options.observer?.(Object.freeze({ kind: "solutionAccepted", node: node.sequence }));
        return new PlanningSuccess(
          solution.value,
          new PlanningDiagnostics(
            search.nodesExpanded,
            search.sequence,
            elapsedSince(options, start),
            [],
            planLength(node.plan),
            search.planLengthBoundPruned,
          ),
        );
      }
      // ADR-0005: an unground solution is skipped like a pruned branch; only the first is kept
      // (lowest f, then insertion order).
      first.found ??= { step: solution.error, planLength: planLength(node.plan) };
      options.observer?.(
        Object.freeze({
          kind: "solutionSkipped",
          node: node.sequence,
          ungrounded: solution.error,
        }),
      );
      continue;
    }

    // A bound that trips inside the expansion ends the call there. The node being expanded is
    // already counted, the nodes created so far stay counted, and the open list is not searched
    // for a solution node.
    const tripped = expandNode(node, initial, schemas, options, tables, search, start);
    if (tripped !== undefined) {
      return new PlanningFailure(tripped, diagnosticsOf(search, options, start));
    }
  }
}

// The push checkpoint (planner design "Performance Controls"): run before every push, the root's
// included, and only once the node has passed every other check. `search.sequence` is the number
// of nodes created so far, so the count never exceeds the limit and a rejected candidate never
// trips it.
function checkNodeLimit(search: Search, options: PlannerOptions): PlanningFailureKind | undefined {
  return options.maxNodesCreated !== undefined && search.sequence >= options.maxNodesCreated
    ? "nodeLimitReached"
    : undefined;
}

// The checkpoint inside an expansion: cancellation, then the timeout, with the clock read only
// when a timeout is set. It runs before each condition is selected and before each candidate is
// examined, so a tripped bound ends the call within the work of one candidate and no event follows
// it. The iteration cap is not rechecked here, because the count of pops cannot change inside an
// expansion.
function checkCandidate(options: PlannerOptions, start: number): PlanningFailureKind | undefined {
  if (options.signal?.aborted) return "cancelled";
  if (options.timeoutMs !== undefined && elapsedSince(options, start) >= options.timeoutMs) {
    return "timeoutReached";
  }
  return undefined;
}

// One node's expansion: select the preferred open condition(s), then branch each on RESOLVE
// (against the initial state) and REGRESS (through every schema), pushing every legal child. Then,
// unless the pass's revisit limit forbids it, regress every other open condition as an
// alternative, in canonical order (ADR-0020). An alternative has no RESOLVE move: resolving fixes
// no step order, so resolving the preferred condition first loses nothing.
//
// Returns the bound that tripped inside the expansion, if one did: cancellation or the timeout at
// the checkpoint before a condition or a candidate, or the created-node limit at a push.
/** @internal Exported for tests only. */
export function expandNode(
  node: SearchNode,
  initial: State,
  schemas: SchemaSet,
  options: PlannerOptions,
  tables: SelectionTables,
  search: Search,
  start: number,
): PlanningFailureKind | undefined {
  // The conditions to work on, as positions in `node.open`: the preferred ones first.
  const conditions = selectConditions(node.open, tables, options.branchOverTiedConditions);
  const preferredCount = conditions.length;
  if (preferredCount < node.open.length) {
    if (search.revisitLimit !== undefined && node.revisits >= search.revisitLimit) {
      search.withheld = true;
    } else {
      const preferred = new Set(conditions);
      for (const i of canonicalIndices(node.open, 0)) if (!preferred.has(i)) conditions.push(i);
    }
  }

  for (const [position, index] of conditions.entries()) {
    const tripped = checkCandidate(options, start);
    if (tripped !== undefined) return tripped;
    const alternative = position >= preferredCount;
    const condition = node.open[index];
    options.observer?.(
      Object.freeze({
        kind: "conditionSelected",
        node: node.sequence,
        condition: node.theta.applyFact(condition),
        alternative,
      }),
    );
    // No operator adds it, so it has no regress move. Stopping before the copies below keeps a node
    // with thousands of such conditions linear.
    if (alternative && !tables.added.has(conditionKey(condition))) continue;
    const openWithout = node.open.filter((_, i) => i !== index);
    // The skip rule: regressing a condition worked on earlier already gives the branches that
    // would discharge it here. The positions are in `openWithout`.
    let keepOnly: ReadonlyArray<number> = [];
    if (alternative) {
      keepOnly = conditions
        .slice(0, position)
        .map((earlier) => (earlier > index ? earlier - 1 : earlier));
    } else {
      const resolved = resolveMove(node, condition, openWithout, initial, options, search, start);
      if (resolved !== undefined) return resolved;
    }
    const regressed = regressMove(
      node,
      condition,
      openWithout,
      initial,
      schemas,
      options,
      search,
      start,
      keepOnly,
      node.revisits + (alternative ? 1 : 0),
    );
    if (regressed !== undefined) return regressed;
  }
  return undefined;
}

// Move 1: RESOLVE against the initial state; the condition moves open to protected. Returns the
// bound that tripped, if one did.
/** @internal Exported for tests only. */
export function resolveMove(
  node: SearchNode,
  condition: Fact,
  openWithout: ReadonlyArray<Fact>,
  initial: State,
  options: PlannerOptions,
  search: Search,
  start: number,
): PlanningFailureKind | undefined {
  const { observer } = options;
  // The host's ordering is the call's, or else the state's default. It decides first; the
  // canonical condition order places the facts it ranks equal, and is the whole order when the
  // host gave none. So the order never depends on how the state was built.
  const hostOrdering = options.candidateOrdering ?? initial.defaultOrdering;
  // The matches are read unordered and sorted once, here: asking the store for the host's order
  // first would run the host's comparison over the whole bucket and then again in this sort.
  const matches = [...matchesUnordered(initial, condition, node.theta)];
  // Most resolves have at most one match, which needs no order. No two matches share a fact and
  // the canonical order ranks no two distinct ground facts equal, so the combined order is total.
  if (matches.length > 1) {
    matches.sort(
      (a, b) =>
        (hostOrdering === undefined ? 0 : hostOrdering(a.fact, b.fact)) ||
        compareCanonical(a.fact, b.fact),
    );
  }
  for (const match of matches) {
    const tripped = checkCandidate(options, start);
    if (tripped !== undefined) return tripped;
    // Rule 2: a resolve records no nogood of its own, so only the parent's are walked under the
    // new substitution. A violated child is rejected before `pushNode` so it consumes no
    // sequence number.
    const onViolated =
      observer === undefined
        ? undefined
        : (fact: Fact): void =>
            reportRejection(
              observer,
              node,
              condition,
              { kind: "fact", fact: match.fact },
              { kind: "violatesConstraint", fact },
            );
    const pending =
      node.nogoods.length === 0
        ? node.nogoods
        : checkNogoods(node.nogoods, match.bindings, onViolated);
    if (pending === undefined) continue;
    const full = checkNodeLimit(search, options);
    if (full !== undefined) return full;
    pushNode(
      search,
      options,
      initial,
      {
        open: openWithout,
        protected: [...node.protected, condition],
        theta: match.bindings,
        plan: node.plan,
        g: node.g,
        nogoods: pending,
        revisits: node.revisits,
      },
      observer === undefined
        ? undefined
        : {
            parent: node.sequence,
            move: Object.freeze({
              kind: "resolved",
              condition: node.theta.applyFact(condition),
              fact: match.fact,
            }),
          },
    );
  }
  return undefined;
}

// Move 2: REGRESS through a schema whose add list achieves the condition. Per ADR-0008 a regress
// may discharge every other open condition the same instance achieves, and (design D2) every
// protected condition it re-adds. `enumerateDischarges` walks the remaining open conditions and
// then the protected ones, each in canonical order, and yields one branch at a time; each branch
// is a candidate, checked against the bounds before it is examined, and a branch the walk has not
// reached is never built. A partial branch that no completion can save is abandoned by the walk and
// is one candidate, rejected once. Each complete branch is probed against
// `(open - selected - discharged) ∪ (protected - discharged)` under its post-discharge
// substitution. Returns the bound that tripped, if one did.
/** @internal Exported for tests only. */
export function regressMove(
  node: SearchNode,
  condition: Fact,
  openWithout: ReadonlyArray<Fact>,
  initial: State,
  schemas: SchemaSet,
  options: PlannerOptions,
  search: Search,
  start: number,
  // The skip rule: positions in `openWithout` that no branch may discharge.
  keepOnly: ReadonlyArray<number> = [],
  childRevisits: number = node.revisits,
): PlanningFailureKind | undefined {
  // The walk covers `openWithout` in canonical order, then `protected` in canonical order
  // (design D2/D3). Indices address the two arrays taken as one sequence: an index at or past
  // `openWithout.length` names the protected condition at `index - openWithout.length`. The
  // order depends only on the node and selection, so it is computed once per selection.
  const openLength = openWithout.length;
  const protectedConditions = node.protected;
  const canonicalOrder = [
    ...canonicalIndices(openWithout, 0),
    ...canonicalIndices(protectedConditions, openLength),
  ];

  const { observer } = options;
  for (const schema of schemas.schemas) {
    const reject =
      observer === undefined
        ? undefined
        : (reason: RejectionReason): void =>
            reportRejection(
              observer,
              node,
              condition,
              { kind: "operator", operatorName: schema.name },
              reason,
            );

    // Standardize apart once per (node, schema); every add effect below shares the copy.
    const standardized = schema.standardizeApart();

    for (const effect of standardized.addList) {
      const thetaPrime = unifyFacts(condition, effect, node.theta);
      if (thetaPrime === undefined) continue;

      for (const branch of enumerateDischarges(
        canonicalOrder,
        standardized,
        thetaPrime,
        openWithout,
        protectedConditions,
        node.nogoods,
        keepOnly,
      )) {
        const tripped = checkCandidate(options, start);
        if (tripped !== undefined) return tripped;
        if (branch.kind === "abandoned") {
          reject?.({ kind: branch.reason, fact: branch.theta.applyFact(branch.fact) });
          continue;
        }
        const kept = openWithout.filter((_, i) => !branch.discharged.includes(i));
        // A discharged protected condition leaves `protected`: the instance supplies it, so it
        // is neither moved to `open` nor probed (design D2). In the common case nothing protected
        // was discharged, and the child shares the parent's array unchanged.
        const keptProtected = branch.discharged.some((i) => i >= openLength)
          ? protectedConditions.filter((_, i) => !branch.discharged.includes(openLength + i))
          : protectedConditions;

        // Rule 1 (the clobber probe): each delete effect against `kept ∪ keptProtected` under
        // the post-discharge θ″. A merely unifiable pair is recorded as a nogood, so the branch
        // survives under a constraint (ADR-0009). The walk abandons a branch with an identical
        // pair before it is complete, so none is left to prune here.
        const recorded = probeClobbers(standardized.deleteList, kept, keptProtected, branch.theta);

        // Rule 2 (the check): the parent's nogoods, then the new ones, under θ″, dropping the
        // settled and the duplicates. The walk has abandoned every branch that violates one of the
        // parent's, and a nogood recorded under θ″ is not identical under it, so none is violated.
        const pending =
          recorded === undefined || (node.nogoods.length === 0 && recorded.length === 0)
            ? recorded
            : checkNogoods([...node.nogoods, ...recorded], branch.theta);
        if (pending === undefined) {
          debugAssert(
            false,
            () => `Planner bug: a complete discharge branch of '${schema.name}' was ruled out late`,
          );
          continue;
        }

        // maxPlanLength prunes the branch rather than aborting the call: a plan of exactly the cap
        // is legal, so the check is on the length the child WOULD have. It follows the nogood
        // check, so the flag is set only for a branch that was otherwise valid.
        if (
          options.maxPlanLength !== undefined &&
          planLength(node.plan) + 1 > options.maxPlanLength
        ) {
          search.planLengthBoundPruned = true;
          reject?.({ kind: "planLengthLimit" });
          continue;
        }

        // The push checkpoint: the branch has passed every other check.
        const full = checkNodeLimit(search, options);
        if (full !== undefined) return full;

        pushNode(
          search,
          options,
          initial,
          {
            open: [...kept, ...standardized.preconditions],
            protected: keptProtected,
            theta: branch.theta,
            plan: { schema: standardized, next: node.plan, length: planLength(node.plan) + 1 },
            g: node.g + evaluateCost(standardized.cost, branch.theta, initial).value,
            nogoods: pending,
            revisits: childRevisits,
          },
          observer === undefined
            ? undefined
            : {
                parent: node.sequence,
                move: Object.freeze({
                  kind: "regressed",
                  condition: node.theta.applyFact(condition),
                  operatorName: schema.name,
                  operatorArguments: Object.freeze(
                    standardized.parameters.map((parameter) => branch.theta.apply(parameter)),
                  ),
                  supplied: applyAll(
                    branch.discharged.map((i) =>
                      i < openLength ? openWithout[i] : protectedConditions[i - openLength],
                    ),
                    branch.theta,
                  ),
                }),
              },
        );
      }
    }
  }
  return undefined;
}

/**
 * The outcome of probing one delete effect against one needed condition under a substitution.
 * The same probe answers recording (rule 1, with a branch's θ″) and checking (rule 2, with a
 * child's θ against an existing nogood's two facts).
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export type ClobberProbe =
  | { readonly kind: "noClobber" }
  | { readonly kind: "prune" }
  | { readonly kind: "constrain"; readonly nogood: Nogood };

const NO_CLOBBER: ClobberProbe = Object.freeze({ kind: "noClobber" });
const PRUNE: ClobberProbe = Object.freeze({ kind: "prune" });

/**
 * Probes `deleted` against `needed` under `theta`, discarding whatever substitution a successful
 * unification yields: no unifier is `noClobber` (permanent, since θ only grows); a unifier that
 * adds no binding means the facts are already identical, `prune`; otherwise they merely might
 * become identical, so `constrain` carries the nogood. `unifyFacts` returns `theta` itself
 * exactly when no binding was added, which makes the identical test a reference comparison.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function probeClobber(deleted: Fact, needed: Fact, theta: Substitution): ClobberProbe {
  const unified = unifyFacts(deleted, needed, theta);
  if (unified === undefined) return NO_CLOBBER;
  if (unified === theta) return PRUNE;
  return { kind: "constrain", nogood: { deleted, needed } };
}

// Rule 1 (recording): each delete effect against every condition the plan still depends on,
// `kept` then `protected`, in delete-list order; that order is the push order and so load-bearing
// for `nodesExpanded`. A `prune` outcome rules the whole branch out (`undefined`); the discharge walk
// abandons such a branch first, so for a complete one that is a defect.
function probeClobbers(
  deletes: ReadonlyArray<Fact>,
  kept: ReadonlyArray<Fact>,
  protectedConditions: ReadonlyArray<Fact>,
  theta: Substitution,
): Nogood[] | undefined {
  const nogoods: Nogood[] = [];
  for (const deleted of deletes) {
    for (const group of [kept, protectedConditions]) {
      for (const needed of group) {
        const probe = probeClobber(deleted, needed, theta);
        if (probe.kind === "prune") return undefined;
        if (probe.kind === "constrain") nogoods.push(probe.nogood);
      }
    }
  }
  return nogoods;
}

/**
 * Rule 2 (checking): walks `nogoods` in order under `theta`. A violated (identical) nogood makes
 * the child unpushable, reported as `undefined`; a settled (no longer unifiable) one is dropped
 * for good; the rest stay pending in walk order. The pending list keeps at most one nogood per
 * equivalence class, where two are equivalent under θ when their deleted facts walk to identical
 * terms and their needed facts do; the first in walk order wins. `onViolated` receives the fact
 * both sides of the first violated nogood denote.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function checkNogoods(
  nogoods: Iterable<Nogood>,
  theta: Substitution,
  onViolated?: (fact: Fact) => void,
): Nogood[] | undefined {
  const pending: Nogood[] = [];
  const seen = new Set<string>();
  for (const nogood of nogoods) {
    const probe = probeClobber(nogood.deleted, nogood.needed, theta);
    if (probe.kind === "prune") {
      onViolated?.(theta.applyFact(nogood.needed));
      return undefined;
    }
    if (probe.kind === "noClobber") continue;
    const walked = JSON.stringify([
      factKeyOf(theta.applyFact(nogood.deleted)),
      factKeyOf(theta.applyFact(nogood.needed)),
    ]);
    if (seen.has(walked)) continue;
    seen.add(walked);
    pending.push(nogood);
  }
  return pending;
}

/**
 * One discharge outcome: the substitution after every discharge folded into the branch, and the
 * positions it discharges (positions, not facts, so a duplicate fact elsewhere is never
 * over-removed). Positions address the remaining open conditions first and the protected
 * conditions after them.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export interface DischargeBranch {
  /** The discriminant. */
  readonly kind: "complete";
  /** The substitution after every discharge in this branch. */
  readonly theta: Substitution;
  /** Positions the instance discharged: open conditions first, then protected ones offset by the open count. */
  readonly discharged: ReadonlyArray<number>;
}

/**
 * A partial branch the walk gave up, standing for every completion of it: under `theta` the choices
 * made so far already rule all of them out (planner design "Step Reuse").
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export interface AbandonedBranch {
  /** The discriminant. */
  readonly kind: "abandoned";
  /** The substitution of the partial branch. */
  readonly theta: Substitution;
  /** Whether a delete hits a needed condition, or a constraint of the parent is violated. */
  readonly reason: "deletesNeeded" | "violatesConstraint";
  /** The needed fact, which the deleted one is identical to under `theta`. */
  readonly fact: Fact;
}

/**
 * Design D1/D2/D3 (ADR-0008 decision 1, amended): walks `canonicalOrder` over the remaining open
 * conditions and then the protected ones, carrying a substitution. Every match forks: for each
 * condition there is a branch per distinct discharging substitution, and the not-discharged
 * branch is always walked, free match or not. A free discharge relaxes the kept branch but does
 * not preserve groundability, since the kept condition is still a binding site a later instance
 * can use. Two effects yielding the same θ″ (ADR-0006 walked-resolution equality) collapse to one
 * discharging branch. Push order is load-bearing, because it assigns the tie-break sequence
 * numbers: the free discharge, then binding discharges in add-list order, then not-discharged.
 *
 * The walk is depth-first and yields one finished branch at a time (planner design "Push order"
 * step 3). A regress with `k` remaining conditions, each matched by `m` add effects, has up to
 * `(m + 1)^k` branches, and a bound has to be able to stop the regress between any two of them, so
 * the walk never holds that product: it holds the unfinished alternatives along one path, at most
 * `m + 1` for each condition, on an explicit stack. The work to produce the next branch is at most
 * one step of the walk for each remaining condition, whatever the number of branches.
 *
 * A condition in `keepOnly` is kept without a fork, whatever the add list achieves (the skip rule,
 * design "Preferred Conditions and Alternatives"): only the regress of an alternative has any.
 *
 * A partial branch is checked when the walk reaches it, and yielded as abandoned when no completion
 * of it can become a node. `nogoods` are the parent's pending constraints.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function* enumerateDischarges(
  canonicalOrder: ReadonlyArray<number>,
  standardized: OperatorSchema,
  thetaPrime: Substitution,
  openWithout: ReadonlyArray<Fact>,
  protectedConditions: ReadonlyArray<Fact>,
  nogoods: ReadonlyArray<Nogood>,
  keepOnly: ReadonlyArray<number> = [],
): Generator<DischargeBranch | AbandonedBranch, void, undefined> {
  // The add effects that may discharge the condition at `index`: none when it is keep-only.
  const suppliers = (index: number): ReadonlyArray<Fact> =>
    keepOnly.includes(index) ? [] : standardized.addList;
  // A stack: the last entry is the next partial branch to extend. `walked` is how many of the
  // conditions in `canonicalOrder` the branch has been past.
  const pending: PartialBranch[] = [
    { walked: 0, theta: thetaPrime, discharged: [], unchecked: "everything" },
  ];
  const conditions = [...openWithout, ...protectedConditions];

  for (let partial = pending.pop(); partial !== undefined; partial = pending.pop()) {
    const abandoned = findConflict(
      partial,
      canonicalOrder,
      standardized.deleteList,
      suppliers,
      conditions,
      nogoods,
    );
    if (abandoned !== undefined) {
      yield abandoned;
      continue;
    }
    if (partial.walked === canonicalOrder.length) {
      yield { kind: "complete", theta: partial.theta, discharged: partial.discharged };
      continue;
    }
    const index = canonicalOrder[partial.walked];
    const remaining = conditions[index];

    // Evaluate EVERY add effect that unifies with `remaining`; no early exit.
    let free: Substitution | undefined;
    const binding: Substitution[] = [];
    for (const effect of suppliers(index)) {
      const thetaDoublePrime = unifyFacts(remaining, effect, partial.theta);
      if (thetaDoublePrime === undefined) continue;
      if (thetaDoublePrime.equals(partial.theta)) {
        free ??= thetaDoublePrime;
      } else if (!binding.some((seen) => seen.equals(thetaDoublePrime))) {
        binding.push(thetaDoublePrime);
      }
    }

    // The order for one condition is the free discharge, the binding discharges in add-list
    // order, then not-discharged; the choice at an earlier condition is the more significant one,
    // which depth-first gives. The stack pops last-in first, so the alternatives go on in reverse.
    const walked = partial.walked + 1;
    const discharging = free === undefined ? binding : [free, ...binding];
    // Keeping a condition that no add effect may supply settles nothing new: a delete identical to
    // it was already a conflict when this substitution was checked.
    pending.push({
      walked,
      theta: partial.theta,
      discharged: partial.discharged,
      unchecked: discharging.length === 0 ? "nothing" : "lastKept",
    });
    // Most conditions are matched by no add effect, and then there is nothing to copy.
    if (discharging.length > 0) {
      const discharged = [...partial.discharged, index];
      for (let i = discharging.length - 1; i >= 0; i--) {
        const unchecked = discharging[i] === free ? "nothing" : "everything";
        pending.push({ walked, theta: discharging[i], discharged, unchecked });
      }
    }
  }
}

// A branch of the discharge walk that has been past the first `walked` conditions of the order.
// `unchecked` is what its last choice may have settled: everything when it bound a variable, the
// condition just kept when it kept one an add effect could supply, and otherwise nothing.
interface PartialBranch {
  readonly walked: number;
  readonly theta: Substitution;
  readonly discharged: ReadonlyArray<number>;
  readonly unchecked: "everything" | "lastKept" | "nothing";
}

// The first reason no completion of `partial` can become a node, if there is one. A delete effect is
// identical to a condition the branch keeps, or to one still to visit that no add effect may supply;
// or a nogood of the parent is violated. Each is permanent, because θ only grows. The order is the
// clobber probe's (delete effects, then the node's own order of `conditions`), then the nogoods'.
function findConflict(
  partial: PartialBranch,
  canonicalOrder: ReadonlyArray<number>,
  deleteList: ReadonlyArray<Fact>,
  suppliers: (index: number) => ReadonlyArray<Fact>,
  conditions: ReadonlyArray<Fact>,
  nogoods: ReadonlyArray<Nogood>,
): AbandonedBranch | undefined {
  const { theta, walked, discharged, unchecked } = partial;
  if (unchecked === "nothing") return undefined;

  if (unchecked === "lastKept") {
    const fact = conditions[canonicalOrder[walked - 1]];
    return deleteList.some((deleted) => isIdentical(deleted, fact, theta))
      ? { kind: "abandoned", theta, reason: "deletesNeeded", fact }
      : undefined;
  }

  for (const deleted of deleteList) {
    for (const [index, fact] of conditions.entries()) {
      if (!isIdentical(deleted, fact, theta)) continue;
      const needed =
        canonicalOrder.indexOf(index) < walked
          ? !discharged.includes(index)
          : !suppliers(index).some((effect) => unifyFacts(fact, effect, theta) !== undefined);
      if (needed) return { kind: "abandoned", theta, reason: "deletesNeeded", fact };
    }
  }
  for (const { deleted, needed } of nogoods) {
    if (isIdentical(deleted, needed, theta)) {
      return { kind: "abandoned", theta, reason: "violatesConstraint", fact: needed };
    }
  }
  return undefined;
}

// Whether two facts denote the same fact under `theta`: they unify and no binding is added, and then
// `unifyFacts` returns `theta` itself.
function isIdentical(a: Fact, b: Fact, theta: Substitution): boolean {
  return unifyFacts(a, b, theta) === theta;
}

/**
 * The positions of `conditions` in canonical order, each shifted by `offset` so that open and
 * protected positions can share one index space (see `regressMove`).
 */
function canonicalIndices(conditions: ReadonlyArray<Fact>, offset: number): number[] {
  return conditions
    .map((_, i) => i)
    .sort((a, b) => compareCanonical(conditions[a], conditions[b]))
    .map((i) => offset + i);
}

// --- condition selection (ADR-0008 decisions 3 and 4) ---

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
  /** The keys that some schema adds. */
  readonly added: ReadonlySet<string>;
  /** The three relations, built on first use and cached for the rest of the call. */
  relations(): Relations;
}

function conditionKey(fact: Fact | GroundFact): string {
  return `${fact.functor}/${fact.arity}`;
}

function buildRelations(schemas: SchemaSet): Relations {
  const needs = new Map<string, Set<string>>();
  const supplies = new Map<string, Set<string>>();
  const destroys = new Map<string, Set<string>>();
  const extend = (table: Map<string, Set<string>>, key: string, items: Iterable<string>): void => {
    let set = table.get(key);
    if (set === undefined) {
      set = new Set();
      table.set(key, set);
    }
    for (const item of items) set.add(item);
  };
  for (const schema of schemas.schemas) {
    const preconditionKeys = schema.preconditions.map(conditionKey);
    const addKeys = schema.addList.map(conditionKey);
    const deleteKeys = schema.deleteList.map(conditionKey);
    for (const key of new Set(addKeys)) {
      extend(needs, key, preconditionKeys);
      extend(supplies, key, addKeys);
      extend(destroys, key, deleteKeys);
    }
  }
  return { needs, supplies, destroys };
}

/**
 * Builds the selection tables for one planning call.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function buildSelectionTables(initial: State, schemas: SchemaSet): SelectionTables {
  const counts = new Map<string, number>();
  const bump = (key: string): Map<string, number> => counts.set(key, (counts.get(key) ?? 0) + 1);
  for (const fact of initial.facts()) bump(conditionKey(fact));
  const added = new Set<string>();
  for (const schema of schemas.schemas) {
    for (const add of schema.addList) {
      bump(conditionKey(add));
      added.add(conditionKey(add));
    }
  }
  let relations: Relations | undefined;
  return { counts, added, relations: () => (relations ??= buildRelations(schemas)) };
}

// Scores `index` against the rest of `pool` (by index, not key: two pool members can share a key
// and are still separate alternatives): |own[key(index)] ∩ ⋃ other[key(c')] for c' in pool \ index|.
function tieBreakScore(
  open: ReadonlyArray<Fact>,
  pool: ReadonlyArray<number>,
  index: number,
  own: Relation,
  other: Relation,
): number {
  const ownSet = own.get(conditionKey(open[index]));
  if (ownSet === undefined) return 0;
  const union = new Set<string>();
  for (const candidate of pool) {
    if (candidate === index) continue;
    for (const item of other.get(conditionKey(open[candidate])) ?? []) union.add(item);
  }
  let count = 0;
  for (const item of ownSet) if (union.has(item)) count++;
  return count;
}

// A score depends only on the key: two members that share one each still see the other, so both
// score against the same union. Each key is scored once, which matters when hundreds tie.
function narrowToBestScoring(
  open: ReadonlyArray<Fact>,
  pool: ReadonlyArray<number>,
  scoreOf: (index: number) => number,
): number[] {
  const scoreByKey = new Map<string, number>();
  const scores = pool.map((index) => {
    const key = conditionKey(open[index]);
    let score = scoreByKey.get(key);
    if (score === undefined) {
      score = scoreOf(index);
      scoreByKey.set(key, score);
    }
    return score;
  });
  let best = Number.NEGATIVE_INFINITY;
  for (const score of scores) if (score > best) best = score;
  return pool.filter((_, i) => scores[i] === best);
}

/**
 * Fewest-candidates-first, then consumer-first, then destroyers-first, then canonical order.
 * By default returns the single winner; with `branch` set, every condition tied for the fewest
 * candidates, in canonical order. A pure function of the open set, the tables, and `branch`:
 * never of the order the host wrote the goal in.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function selectConditions(
  open: ReadonlyArray<Fact>,
  tables: SelectionTables,
  branch: boolean,
): number[] {
  const counts = open.map((condition) => tables.counts.get(conditionKey(condition)) ?? 0);
  let best = Number.POSITIVE_INFINITY;
  for (const count of counts) if (count < best) best = count;
  const tied = open.map((_, i) => i).filter((i) => counts[i] === best);
  if (tied.length <= 1) return tied;

  if (branch) return tied.sort((a, b) => compareCanonical(open[a], open[b]));

  const { needs, supplies, destroys } = tables.relations();
  const consumerTied = narrowToBestScoring(open, tied, (i) =>
    tieBreakScore(open, tied, i, needs, supplies),
  );
  if (consumerTied.length === 1) return consumerTied;

  const destroyerTied = narrowToBestScoring(open, consumerTied, (i) =>
    tieBreakScore(open, consumerTied, i, destroys, needs),
  );
  const winner = destroyerTied.reduce((a, b) => (compareCanonical(open[b], open[a]) < 0 ? b : a));
  return [winner];
}

// --- solution extraction (ADR-0005) ---

// A solution node's empty open set proves every open condition was accounted for, not that every
// parameter and fact of every regressed schema resolved to a constant. Checks run parameters,
// preconditions, adds, then deletes, stopping at the first offender so the report is deterministic.
/**
 * Extracts the ground plan from a solution node, or the first {@link UngroundedStep} (ADR-0005).
 * A solution that reaches here carrying a pending nogood is an internal invariant break.
 *
 * @internal Exported for tests only.
 */
export function extractSolution(
  node: SearchNode,
  goal: Goal,
  initial: State,
): Result<Plan, UngroundedStep> {
  const steps: PlanStep[] = [];
  let total = Cost.ZERO;

  for (let link = node.plan; link !== undefined; link = link.next) {
    const schema = link.schema;
    const args: Constant[] = [];
    for (const parameter of schema.parameters) {
      const grounded = groundParameter(schema, parameter, node.theta);
      if (!grounded.ok) return grounded;
      args.push(grounded.value);
    }
    const preconditions = groundFacts(schema, schema.preconditions, node.theta);
    if (!preconditions.ok) return preconditions;
    const addList = groundFacts(schema, schema.addList, node.theta);
    if (!addList.ok) return addList;
    const deleteList = groundFacts(schema, schema.deleteList, node.theta);
    if (!deleteList.ok) return deleteList;

    // Two-phase cost: `g` accumulated the regress-time estimate; the reported step cost is
    // re-evaluated under the final, fully ground substitution.
    const cost = evaluateCost(schema.cost, node.theta, initial);
    const step = PlanStep.create({
      schemaName: schema.name,
      arguments: args,
      preconditions: preconditions.value,
      addList: addList.value,
      deleteList: deleteList.value,
      cost,
    });
    if (!step.ok) {
      throw new Error(`Planner bug: standardized schema '${schema.name}' produced an invalid step`);
    }
    total = total.add(cost);
    steps.push(step.value);
  }
  // Rule 4: a groundable solution carries no pending nogood. Every deleted fact is a step's
  // (now proven ground) delete fact and every needed fact was resolved or discharged to a ground
  // one, so a survivor means rule 2 let a violating child through: a defect, never a failure value.
  // This is a debug/test-time defect check, matching the debug-only assertions in the .NET and Rust
  // ports: it is a no-op unless PLANT_DEBUG_ASSERTIONS=1 (set by `npm run test`), so `plan` never
  // throws for a consumer.
  debugAssert(
    node.nogoods.length === 0,
    () => `Planner bug: a groundable solution carries ${node.nogoods.length} pending nogood(s)`,
  );
  return ok(Plan.create(steps, goal, total));
}

function groundParameter(
  schema: OperatorSchema,
  parameter: Variable,
  theta: Substitution,
): Result<Constant, UngroundedStep> {
  const applied = theta.apply(parameter);
  return isVariable(applied)
    ? err(new UngroundedStep(schema.name, `?${parameter.name}`))
    : ok(applied);
}

function groundFacts(
  schema: OperatorSchema,
  facts: ReadonlyArray<Fact>,
  theta: Substitution,
): Result<ReadonlyArray<GroundFact>, UngroundedStep> {
  const grounded: GroundFact[] = [];
  for (const fact of facts) {
    const ground = theta.applyFact(fact).toGround();
    if (ground === undefined) {
      return err(new UngroundedStep(schema.name, displayWithoutGeneration(fact)));
    }
    grounded.push(ground);
  }
  return ok(grounded);
}

// Renders `fact` the way a host authored it, stripping the standardize-apart generation, so the
// reported symbol is independent of the search's internal renaming.
function displayWithoutGeneration(fact: Fact): string {
  if (fact.args.length === 0) return fact.functor;
  const args = fact.args.map((arg) => (isVariable(arg) ? `?${arg.name}` : String(arg)));
  return `${fact.functor}(${args.join(", ")})`;
}

// Forward progression: the search behind the `forward` and `forwardFast` strategies, as "Forward
// Progression" in `docs/designs/planner.md` specifies it. `setup.ts` lists the ground steps,
// `estimate.ts` prices what is still to be done, `alike.ts` finds the interchangeable objects, and
// this module runs A* over the states. It knows the steps and the estimates through a `Model`:
// `listed.ts` when setup has listed every step, or `computing.ts` when some operator adds a sum and
// steps are made as the search needs them.
//
// Every order in which something is tried is part of the contract that the ports share, because it
// decides node counts.

import type { State } from "../../fact_store/state.ts";
import { compareCanonical, type Fact } from "../../unification/fact.ts";
import { isVariable } from "../../unification/term.ts";
import { checkCandidate, elapsedSince } from "../checkpoint.ts";
import { Cost } from "../cost.ts";
import type { Goal } from "../goal.ts";
import type { PlannerOptions } from "../options.ts";
import {
  PlanningDiagnostics,
  PlanningFailure,
  type PlanningFailureKind,
  type PlanningOutcome,
  PlanningSuccess,
  StrategyRefusal,
} from "../outcome.ts";
import { Plan, type PlanStep } from "../plan.ts";
import { computes, type OperatorSchema } from "../schema.ts";
import type { SchemaSet } from "../schema_set.ts";
import { unsearchedDiagnostics } from "../unsearched.ts";
import { Computing, CUT_OFF } from "./computing.ts";
import { addCapped, type Estimate } from "./estimate.ts";
import { MinHeap } from "./heap.ts";
import { Listed } from "./listed.ts";
import type { Model } from "./model.ts";
import { type Guard, groundStep, prepare, type Step, UNBOUND } from "./setup.ts";

interface Node {
  readonly state: number;
  readonly g: number;
  h: number;
  // Whether `h` has been worked out for this state, rather than carried over from the parent.
  settled: boolean;
  readonly length: number;
  // The node and the step it was reached by. A link belongs to the node: a later route to the
  // parent's state does not change it.
  readonly from: { readonly parent: number; readonly step: number } | undefined;
}

/**
 * A queue entry: `f` is `g + h`, and `node` is the node's creation number.
 *
 * @internal Exported for tests only.
 */
export interface Entry {
  readonly f: number;
  readonly h: number;
  readonly node: number;
}

/**
 * Queue order: smallest `g + h`, then smallest `h`, then the most recently created node.
 *
 * @internal Exported for tests only.
 */
export function compareEntries(a: Entry, b: Entry): number {
  if (a.f !== b.f) return a.f < b.f ? -1 : 1;
  if (a.h !== b.h) return a.h < b.h ? -1 : 1;
  return b.node - a.node;
}

interface Route {
  readonly g: number;
  readonly length: number;
}

// The expanded state with the fewest goal conditions that no fact matches, or the start state.
interface Closest {
  readonly missing: ReadonlyArray<number>;
  readonly length: number;
}

/**
 * What tests change. Planning calls use the default.
 *
 * @internal Exported for tests only.
 */
export interface Tuning {
  /** Whether interchangeable objects are grouped. */
  readonly detectAlike: boolean;
  /** How far an estimate looks in a model that computes. */
  readonly cutOff: number;
}

const DEFAULT_TUNING: Tuning = Object.freeze({ detectAlike: true, cutOff: CUT_OFF });

/**
 * Plans with forward progression, for a goal that does not already hold.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function planForward(
  initial: State,
  schemas: SchemaSet,
  goal: Goal,
  options: PlannerOptions,
  estimate: Estimate,
  start: number,
  tuning: Tuning = DEFAULT_TUNING,
): PlanningOutcome {
  const guard = { options, start };
  const sorted = (conditions: ReadonlyArray<Fact>): Fact[] =>
    [...conditions].sort(compareCanonical);
  // What a failure before the first expansion reports.
  const beforeSearch = (
    kind: PlanningFailureKind,
    groundSteps: number,
    refusal?: StrategyRefusal,
  ): PlanningFailure =>
    new PlanningFailure(
      kind,
      unsearchedDiagnostics(initial, goal, groundSteps, options, start),
      undefined,
      refusal,
    );

  const refusal = refuse(schemas.schemas, options);
  if (refusal !== undefined) return beforeSearch("strategyCannotHandleModel", 0, refusal);
  // No binding can make such a comparison true.
  const isFalse = goal.comparisons.some(
    (comparison) => comparison.variables().length === 0 && !comparison.holds(() => undefined),
  );
  if (isFalse) return beforeSearch("searchExhausted", 0);

  let model: Model;
  if (schemas.schemas.some(computes)) {
    const computing = Computing.create(
      initial,
      schemas.schemas,
      goal,
      guard,
      estimate,
      tuning.detectAlike,
      tuning.cutOff,
    );
    if (typeof computing === "string") return beforeSearch(computing, 0);
    model = computing;
  } else {
    const prepared = prepare(initial, schemas.schemas, goal, guard, tuning.detectAlike);
    if ("failure" in prepared) {
      return beforeSearch(prepared.failure.kind, prepared.failure.groundSteps);
    }
    model = new Listed(prepared.problem, estimate);
  }

  const search = new ForwardSearch(model, options);
  const outcome = search.run(estimate, guard);
  const elapsed = elapsedSince(options, start);
  if (typeof outcome === "number") {
    return new PlanningSuccess(
      search.extract(outcome, schemas.schemas, goal),
      search.diagnostics(elapsed, [], search.lengthOf(outcome)),
    );
  }
  const closest = sorted(search.closest.missing.map((i) => goal.conditions[i]));
  return new PlanningFailure(outcome, search.diagnostics(elapsed, closest, search.closest.length));
}

// The first operator in registration order with a parameter that none of its preconditions
// mentions, and its first such parameter. Nothing would say which constants to try for it.
function refuse(
  schemas: ReadonlyArray<OperatorSchema>,
  options: PlannerOptions,
): StrategyRefusal | undefined {
  for (const schema of schemas) {
    const parameter = schema.parameters.find(
      (p) =>
        !schema.preconditions.some((fact) =>
          fact.args.some((term) => isVariable(term) && term.equals(p)),
        ),
    );
    if (parameter !== undefined) {
      return new StrategyRefusal(options.strategy.kind, schema.name, {
        kind: "unboundParameter",
        parameter,
      });
    }
  }
  return undefined;
}

// Two UTF-16 units for each fact number: injective, and compact as a map key.
function keyOfState(state: ReadonlyArray<number>): string {
  let key = "";
  for (const fact of state) key += String.fromCharCode(fact & 0xffff, fact >>> 16);
  return key;
}

class ForwardSearch {
  readonly #model: Model;
  readonly #options: PlannerOptions;
  readonly #nodes: Node[] = [];
  readonly #queue = new MinHeap<Entry>(compareEntries);
  // The changeable facts of each state met, ascending.
  readonly #states: ReadonlyArray<number>[] = [];
  readonly #stateIds = new Map<string, number>();
  // The routes to each state that no other known route is as good as.
  readonly #routes: Route[][] = [];
  #nodesExpanded = 0;
  #planLengthBoundPruned = false;
  closest: Closest;

  constructor(model: Model, options: PlannerOptions) {
    this.#model = model;
    this.#options = options;
    const start = model.start();
    this.#stateId(start);
    this.closest = { missing: model.missingConditions(start), length: 0 };
  }

  lengthOf(node: number): number {
    return this.#nodes[node].length;
  }

  // Runs until a goal state is popped, and gives its node, or until something stops it.
  run(estimate: Estimate, guard: Guard): number | PlanningFailureKind {
    const options = this.#options;
    const model = this.#model;
    const startedAt = guard.start;
    const blocked = this.#push({
      state: this.#stateId(model.start()),
      g: 0,
      h: 0,
      settled: false,
      length: 0,
      from: undefined,
    });
    if (blocked !== undefined) return blocked;

    for (;;) {
      const stop = checkCandidate(options, startedAt);
      if (stop !== undefined) return stop;
      const entry = this.#queue.pop();
      if (entry === undefined) return "searchExhausted";
      const id = entry.node;
      const node = this.#nodes[id];
      if (this.#isBeaten(node)) continue;
      if (!node.settled) {
        const workedOut = model.estimate(this.#states[node.state], guard);
        if (workedOut === undefined) continue; // a dead end
        if (typeof workedOut === "string") return workedOut;
        const raised = workedOut > node.h;
        node.settled = true;
        node.h = estimate === "max" ? Math.max(node.h, workedOut) : workedOut;
        if (raised) {
          this.#enqueue(id);
          continue;
        }
      }

      const missing = model.missingConditions(this.#states[node.state]);
      if (missing.length === 0) {
        const goal = model.isGoal(this.#states[node.state], guard);
        if (goal === true) return id;
        if (goal !== false) return goal;
      }
      if (options.maxPlanLength === node.length) {
        this.#planLengthBoundPruned = true;
        continue;
      }
      if (options.maxIterations === this.#nodesExpanded) return "iterationLimitReached";
      if (this.#nodesExpanded === 0 || missing.length < this.closest.missing.length) {
        this.closest = { missing, length: node.length };
      }
      this.#nodesExpanded++;
      const tripped = this.#expand(id, guard);
      if (tripped !== undefined) return tripped;
    }
  }

  #expand(id: number, guard: Guard): PlanningFailureKind | undefined {
    const model = this.#model;
    const startedAt = guard.start;
    const { state: stateId, g, h, length } = this.#nodes[id];
    const state = this.#states[stateId];
    const stopped = model.open(state, guard);
    if (stopped !== undefined) return stopped;
    const first = model.firstInSituation(state);

    for (const position of model.applicable(state)) {
      const step = model.step(position);
      if (step.member !== UNBOUND && !first[step.member]) continue;
      const stop = checkCandidate(this.#options, startedAt);
      if (stop !== undefined) return stop;
      const child: Node = {
        state: this.#stateId(apply(state, step)),
        g: addCapped(g, step.cost),
        h: Math.max(h - step.cost, 0),
        settled: false,
        length: length + 1,
        from: { parent: id, step: position },
      };
      if (this.#hasRouteAsGoodAs(child)) continue;
      const full = this.#push(child);
      if (full !== undefined) return full;
    }
    return undefined;
  }

  #stateId(state: ReadonlyArray<number>): number {
    const key = keyOfState(state);
    let id = this.#stateIds.get(key);
    if (id === undefined) {
      id = this.#states.length;
      this.#states.push(state);
      this.#stateIds.set(key, id);
      this.#routes.push([]);
    }
    return id;
  }

  // Length counts only when a limit on it is set. Without one, a cheaper route is always better.
  #isAsGood(route: Route, g: number, length: number): boolean {
    return route.g <= g && (this.#options.maxPlanLength === undefined || route.length <= length);
  }

  #hasRouteAsGoodAs(node: Node): boolean {
    return this.#routes[node.state].some((route) => this.#isAsGood(route, node.g, node.length));
  }

  // A queued node's own route stays on the list until another as good replaces it.
  #isBeaten(node: Node): boolean {
    return !this.#routes[node.state].some(
      (route) => route.g === node.g && route.length === node.length,
    );
  }

  // The push checkpoint, then the push. The caller has made sure that no known route is as good.
  #push(node: Node): PlanningFailureKind | undefined {
    if (this.#options.maxNodesCreated === this.#nodes.length) return "nodeLimitReached";
    const route: Route = { g: node.g, length: node.length };
    const routes = this.#routes[node.state].filter(
      (known) => !this.#isAsGood(route, known.g, known.length),
    );
    routes.push(route);
    this.#routes[node.state] = routes;
    this.#nodes.push(node);
    this.#enqueue(this.#nodes.length - 1);
    return undefined;
  }

  #enqueue(id: number): void {
    const node = this.#nodes[id];
    this.#queue.push({ f: addCapped(node.g, node.h), h: node.h, node: id });
  }

  diagnostics(
    elapsedMs: number,
    closestGoalSet: ReadonlyArray<Fact>,
    closestPartialPlanLength: number,
  ): PlanningDiagnostics {
    return new PlanningDiagnostics(
      this.#nodesExpanded,
      this.#nodes.length,
      elapsedMs,
      closestGoalSet,
      closestPartialPlanLength,
      this.#planLengthBoundPruned,
      this.#model.groundSteps,
    );
  }

  // Reads the plan back through the parent links.
  extract(node: number, schemas: ReadonlyArray<OperatorSchema>, goal: Goal): Plan {
    const steps: PlanStep[] = [];
    for (let link = this.#nodes[node].from; link !== undefined; ) {
      const step = this.#model.step(link.step);
      const operator = this.#model.operator(step.schema);
      steps.push(groundStep(operator, this.#model.constants, step, schemas[step.schema]));
      link = this.#nodes[link.parent].from;
    }
    steps.reverse();
    const total = Cost.create(this.#nodes[node].g);
    if (!total.ok) throw new Error("Planner bug: a capped sum of costs is not a cost");
    return Plan.create(steps, goal, total.value);
  }
}

// `(state − deletes) ∪ adds`. All three lists are ascending, and no delete is also an add.
function apply(state: ReadonlyArray<number>, step: Step): number[] {
  const { adds, deletes } = step;
  const next: number[] = [];
  let add = 0;
  let del = 0;
  for (const fact of state) {
    while (add < adds.length && adds[add] < fact) next.push(adds[add++]);
    if (adds[add] === fact) add++;
    while (del < deletes.length && deletes[del] < fact) del++;
    if (deletes[del] !== fact) next.push(fact);
  }
  while (add < adds.length) next.push(adds[add++]);
  return next;
}

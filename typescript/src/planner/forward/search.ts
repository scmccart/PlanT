// Forward progression: the search behind the `forward` and `forwardFast` strategies, as "Forward
// Progression" in `docs/designs/planner.md` specifies it. `setup.ts` lists the ground steps,
// `estimate.ts` prices what is still to be done, `alike.ts` finds the interchangeable objects, and
// this module runs A* over the states.
//
// Every order in which something is tried is part of the contract that the ports share, because it
// decides node counts.

import type { State } from "../../fact_store/state.ts";
import { compareCanonical, type Fact } from "../../unification/fact.ts";
import { Substitution } from "../../unification/substitution.ts";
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
import type { OperatorSchema } from "../schema.ts";
import type { SchemaSet } from "../schema_set.ts";
import { addCapped, type Estimate, Estimator } from "./estimate.ts";
import { MinHeap } from "./heap.ts";
import { groundStep, isSatisfied, prepare, type Problem, type Step, UNBOUND } from "./setup.ts";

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
 * Plans with forward progression, for a goal that does not already hold. `detectAlike` is false
 * only in tests.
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
  detectAlike = true,
): PlanningOutcome {
  const guard = { options, start };
  const sorted = (conditions: ReadonlyArray<Fact>): Fact[] =>
    [...conditions].sort(compareCanonical);
  // What a failure before the first expansion reports: the start state is the closest one.
  const beforeSearch = (
    kind: PlanningFailureKind,
    groundSteps: number,
    refusal?: StrategyRefusal,
  ): PlanningFailure => {
    const closest = goal.conditions.filter(
      (condition) => initial.matches(condition, Substitution.EMPTY).next().done === true,
    );
    return new PlanningFailure(
      kind,
      new PlanningDiagnostics(
        0,
        0,
        elapsedSince(options, start),
        sorted(closest),
        0,
        false,
        groundSteps,
      ),
      undefined,
      refusal,
    );
  };

  const refusal = refuse(schemas.schemas, options);
  if (refusal !== undefined) return beforeSearch("strategyCannotHandleModel", 0, refusal);
  const prepared = prepare(initial, schemas.schemas, goal, guard, detectAlike);
  if ("failure" in prepared) {
    return beforeSearch(prepared.failure.kind, prepared.failure.groundSteps);
  }

  const search = new ForwardSearch(prepared.problem, options);
  const outcome = search.run(estimate, start);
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
  readonly #problem: Problem;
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
  // The facts of the state being looked at.
  readonly #holds: Uint8Array;

  constructor(problem: Problem, options: PlannerOptions) {
    this.#problem = problem;
    this.#options = options;
    this.#holds = new Uint8Array(problem.factCount);
    const start = this.#stateId(problem.start);
    this.closest = { missing: this.#missingConditions(start), length: 0 };
  }

  lengthOf(node: number): number {
    return this.#nodes[node].length;
  }

  // Runs until a goal state is popped, and gives its node, or until something stops it.
  run(estimate: Estimate, startedAt: number): number | PlanningFailureKind {
    const options = this.#options;
    const estimator = new Estimator(this.#problem, estimate);
    const blocked = this.#push({
      state: this.#stateId(this.#problem.start),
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
        const workedOut = estimator.of(this.#states[node.state]);
        if (workedOut === undefined) continue; // a dead end
        const raised = workedOut > node.h;
        node.settled = true;
        node.h = estimate === "max" ? Math.max(node.h, workedOut) : workedOut;
        if (raised) {
          this.#enqueue(id);
          continue;
        }
      }

      const missing = this.#missingConditions(node.state);
      if (missing.length === 0) {
        const goal = this.#isGoal(node.state, startedAt);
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
      const tripped = this.#expand(id, startedAt);
      if (tripped !== undefined) return tripped;
    }
  }

  #expand(id: number, startedAt: number): PlanningFailureKind | undefined {
    const problem = this.#problem;
    const { state: stateId, g, h, length } = this.#nodes[id];
    const state = this.#states[stateId];
    const first = problem.alike.firstInSituation(state);

    for (const position of this.#applicable(state)) {
      const step = problem.steps[position];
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

  // The steps whose preconditions all hold in `state`, in step order.
  #applicable(state: ReadonlyArray<number>): number[] {
    this.#mark(state, 1);
    const holds = this.#holds;
    const found: number[] = [];
    const { steps } = this.#problem;
    for (let position = 0; position < steps.length; position++) {
      if (steps[position].needs.every((fact) => holds[fact] === 1)) found.push(position);
    }
    this.#mark(state, 0);
    return found;
  }

  #mark(state: ReadonlyArray<number>, value: 0 | 1): void {
    for (const fact of state) this.#holds[fact] = value;
  }

  // The positions of the goal conditions that no fact of the state matches, each on its own.
  #missingConditions(state: number): number[] {
    const { conditions, conditionsOf } = this.#problem;
    const matched = conditions.map((condition) => condition.always);
    for (const fact of this.#states[state]) {
      for (const condition of conditionsOf[fact]) matched[condition] = true;
    }
    const missing: number[] = [];
    for (let i = 0; i < matched.length; i++) if (!matched[i]) missing.push(i);
    return missing;
  }

  #isGoal(state: number, startedAt: number): ReturnType<typeof isSatisfied> {
    const facts = this.#states[state];
    this.#mark(facts, 1);
    const satisfied = isSatisfied(this.#problem, this.#holds, this.#options, startedAt);
    this.#mark(facts, 0);
    return satisfied;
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
      this.#problem.groundSteps,
    );
  }

  // Reads the plan back through the parent links.
  extract(node: number, schemas: ReadonlyArray<OperatorSchema>, goal: Goal): Plan {
    const steps: PlanStep[] = [];
    for (let link = this.#nodes[node].from; link !== undefined; ) {
      const step = this.#problem.steps[link.step];
      steps.push(groundStep(this.#problem, step, schemas[step.schema]));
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

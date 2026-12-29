// The model of a planning call whose steps setup has listed: one in which no operator adds a sum.

import type { Constant } from "../../unification/term.ts";
import { type Estimate, Estimator } from "./estimate.ts";
import type { Model } from "./model.ts";
import { type Guard, isSatisfied, type Operator, type Problem, type Step } from "./setup.ts";

/** The {@link Model} over a {@link Problem}. */
export class Listed implements Model {
  readonly #problem: Problem;
  readonly #estimator: Estimator;
  // The facts of the state being looked at.
  readonly #holds: Uint8Array;

  constructor(problem: Problem, estimate: Estimate) {
    this.#problem = problem;
    this.#estimator = new Estimator(problem, estimate);
    this.#holds = new Uint8Array(problem.factCount);
  }

  start(): ReadonlyArray<number> {
    return this.#problem.start;
  }

  estimate(state: ReadonlyArray<number>): number | undefined {
    return this.#estimator.of(state);
  }

  open(): undefined {
    return undefined;
  }

  applicable(state: ReadonlyArray<number>): number[] {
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

  step(position: number): Step {
    return this.#problem.steps[position];
  }

  firstInSituation(state: ReadonlyArray<number>): boolean[] {
    return this.#problem.alike.firstInSituation(state);
  }

  missingConditions(state: ReadonlyArray<number>): number[] {
    const { conditions, conditionsOf } = this.#problem;
    const met = conditions.map((condition) => condition.always);
    for (const fact of state) {
      for (const condition of conditionsOf[fact]) met[condition] = true;
    }
    const missing: number[] = [];
    for (let i = 0; i < met.length; i++) if (!met[i]) missing.push(i);
    return missing;
  }

  isGoal(state: ReadonlyArray<number>, guard: Guard): ReturnType<typeof isSatisfied> {
    const { goal, constants, conditions } = this.#problem;
    this.#mark(state, 1);
    const satisfied = isSatisfied(goal, constants, conditions, this.#holds, guard);
    this.#mark(state, 0);
    return satisfied;
  }

  get groundSteps(): number {
    return this.#problem.groundSteps;
  }

  get constants(): ReadonlyArray<Constant> {
    return this.#problem.constants;
  }

  operator(schema: number): Operator {
    return this.#problem.operators[schema];
  }

  #mark(state: ReadonlyArray<number>, value: 0 | 1): void {
    for (const fact of state) this.#holds[fact] = value;
  }
}

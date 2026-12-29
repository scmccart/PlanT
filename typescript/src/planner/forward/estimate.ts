// The two estimates of forward progression (planner design "Forward Progression", "The
// estimates"): how much is still to be paid from a state, with deletes ignored.

import { MinHeap } from "./heap.ts";
import type { Problem, Step } from "./setup.ts";

/** How several facts together are priced: by their dearest member, or by their sum. */
export type Estimate = "max" | "sum";

/** Adds two costs. A sum that passes the largest double is the largest double. */
export function addCapped(a: number, b: number): number {
  return Math.min(a + b, Number.MAX_VALUE);
}

/** The price of several facts together, given in declared order. */
export function together(estimate: Estimate, prices: ReadonlyArray<number>): number {
  let so = 0;
  for (const price of prices) so = join(estimate, so, price);
  return so;
}

function join(estimate: Estimate, so: number, price: number): number {
  return estimate === "max" ? Math.max(so, price) : addCapped(so, price);
}

interface Priced {
  readonly price: number;
  readonly fact: number;
}

/** Works out estimates. Its lists are kept from state to state only to save allocating them. */
export class Estimator {
  readonly #problem: Problem;
  readonly #estimate: Estimate;
  // The least price found so far for each fact, or infinity. A price itself is always finite.
  readonly #prices: Float64Array;
  // How many preconditions of each step have no settled price yet.
  readonly #missing: Int32Array;
  readonly #missingAtFirst: Int32Array;
  // The steps with no changeable precondition.
  readonly #free: ReadonlyArray<Step>;
  readonly #queue = new MinHeap<Priced>((a, b) =>
    a.price < b.price ? -1 : a.price > b.price ? 1 : a.fact - b.fact,
  );

  constructor(problem: Problem, estimate: Estimate) {
    this.#problem = problem;
    this.#estimate = estimate;
    this.#prices = new Float64Array(problem.factCount);
    this.#missingAtFirst = Int32Array.from(problem.steps, (step) => step.needs.length);
    this.#missing = new Int32Array(problem.steps.length);
    this.#free = problem.steps.filter((step) => step.needs.length === 0);
  }

  /**
   * The estimate for a state, or `undefined` when the goal cannot be reached from it.
   *
   * Facts are settled cheapest first. A step costs at least as much as each fact it needs, so a
   * fact's price is final when it leaves the queue, and it is the price of a finite chain of steps
   * from the state. The work stops when every goal condition has its price.
   */
  of(state: ReadonlyArray<number>): number | undefined {
    const { conditions, conditionsOf, neededBy, steps } = this.#problem;
    this.#prices.fill(Number.POSITIVE_INFINITY);
    this.#missing.set(this.#missingAtFirst);
    this.#queue.clear();

    // -1 marks a condition with no price yet; a price is never negative.
    const goal = conditions.map((condition): number => (condition.always ? 0 : -1));
    let unpriced = goal.filter((price) => price < 0).length;

    for (const fact of state) this.#offer(fact, 0);
    for (const step of this.#free) this.#apply(step);
    while (unpriced > 0) {
      const next = this.#queue.pop();
      if (next === undefined) return undefined;
      const { price, fact } = next;
      if (price > this.#prices[fact]) continue; // a cheaper offer has already been settled
      for (const condition of conditionsOf[fact]) {
        if (goal[condition] < 0) {
          goal[condition] = price;
          unpriced--;
        }
      }
      for (const step of neededBy[fact]) {
        if (--this.#missing[step] === 0) this.#apply(steps[step]);
      }
    }
    return together(this.#estimate, goal);
  }

  // Offers the effects of a step whose preconditions all have their prices.
  #apply(step: Step): void {
    let needs = 0;
    for (const fact of step.needs) needs = join(this.#estimate, needs, this.#prices[fact]);
    const price = addCapped(needs, step.cost);
    for (const fact of step.adds) this.#offer(fact, price);
  }

  #offer(fact: number, price: number): void {
    if (price < this.#prices[fact]) {
      this.#prices[fact] = price;
      this.#queue.push({ price, fact });
    }
  }
}

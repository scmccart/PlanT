// The model of a planning call in which some operator adds a sum (planner design "Models That
// Compute"). The facts it can reach may have no end, so nothing is listed first. Steps are made as
// facts become known, and the estimate prices facts in order and can stop early.
//
// Which facts become known is part of the contract that the ports share, because it decides how
// many steps are made.

import type { State } from "../../fact_store/state.ts";
import { compareCanonical, compareConstants, type Fact } from "../../unification/fact.ts";
import type { Constant } from "../../unification/term.ts";
import type { Goal } from "../goal.ts";
import type { OperatorSchema } from "../schema.ts";
import { Alike } from "./alike.ts";
import { addCapped, type Estimate, together } from "./estimate.ts";
import { MinHeap } from "./heap.ts";
import type { Model, Stop } from "./model.ts";
import {
  comparesOrComputes,
  type Condition,
  Facts,
  Found,
  GoalTest,
  type Guard,
  instantiate,
  isSatisfied,
  Join,
  type Operator,
  price,
  type Step,
  users,
  type Users,
} from "./setup.ts";

/**
 * How many facts beyond the state's own an estimate prices before it stops. A constant that the
 * ports share, because it decides node counts.
 */
export const CUT_OFF = 1_000;

// What is kept for each fact met, known or not.
interface Entry {
  known: boolean;
  // Whether the state being looked at holds it.
  holds: boolean;
  // The goal conditions it meets, each on its own.
  readonly meets: ReadonlyArray<number>;
  // The steps that need it, ascending.
  readonly neededBy: number[];
  // Its price or the lowest offer for one, in the estimate numbered `offered`. The price is
  // settled in the estimate numbered `settled`.
  price: number;
  offered: number;
  settled: number;
  // For the canonical condition order, which breaks ties between offers.
  readonly spelled: Fact;
}

interface Offer {
  readonly price: number;
  readonly fact: number;
  readonly spelled: Fact;
}

function compareOffers(a: Offer, b: Offer): number {
  if (a.price !== b.price) return a.price < b.price ? -1 : 1;
  return a.fact === b.fact ? 0 : compareCanonical(a.spelled, b.spelled);
}

/** The {@link Model} that makes its steps as the search needs them. */
export class Computing implements Model {
  readonly #schemas: ReadonlyArray<OperatorSchema>;
  readonly #initial: State;
  readonly #estimate: Estimate;
  readonly #cutOff: number;
  readonly #guard: Guard;
  readonly #facts: Facts;
  readonly #operators: ReadonlyArray<Operator>;
  readonly #goal: GoalTest;
  readonly #alike: Alike;
  // The useful operators without a precondition.
  readonly #freeOperators: ReadonlyArray<number>;
  // The preconditions of useful operators that each functor's facts can match.
  readonly #users: Users;
  // The start facts of a predicate that a useful operator adds or deletes, and the other ones.
  readonly #start: ReadonlyArray<number>;
  readonly #fixed: ReadonlyArray<number>;
  readonly #changeable: ReadonlyArray<boolean>;
  // The price of each goal condition when only the fixed facts have one, or -1.
  readonly #goalAtFirst: number[];
  // Whether the fixed facts are known and the steps without preconditions made.
  #begun = false;
  readonly #entries: Entry[] = [];
  // Every step made, as the joins found it and as the search uses it.
  readonly #found: Found;
  readonly #steps: Step[] = [];
  // How many preconditions of each step have no price yet, in the estimate numbered beside it.
  readonly #missing: number[] = [];
  readonly #missingIn: number[] = [];
  // The steps with no changeable precondition.
  readonly #free: number[] = [];
  // The number of the last estimate.
  #estimates = 0;
  readonly #offers = new MinHeap<Offer>(compareOffers);

  private constructor(
    initial: State,
    schemas: ReadonlyArray<OperatorSchema>,
    estimate: Estimate,
    cutOff: number,
    guard: Guard,
    facts: Facts,
    operators: ReadonlyArray<Operator>,
    goal: GoalTest,
    useful: ReadonlyArray<boolean>,
    alike: Alike,
  ) {
    this.#schemas = schemas;
    this.#initial = initial;
    this.#estimate = estimate;
    this.#cutOff = cutOff;
    this.#guard = guard;
    this.#facts = facts;
    this.#operators = operators;
    this.#goal = goal;
    this.#alike = alike;
    this.#found = new Found(operators);
    const changeable = new Array<boolean>(facts.functorCount).fill(false);
    for (const [id, operator] of operators.entries()) {
      if (!useful[id]) continue;
      for (const add of operator.adds) changeable[add.functor] = true;
      for (const pattern of operator.deletes) changeable[pattern.functor] = true;
    }
    this.#changeable = changeable;
    const start: number[] = [];
    const fixed: number[] = [];
    for (let fact = 0; fact < facts.startCount; fact++) {
      (changeable[facts.functorOf(fact)] ? start : fixed).push(fact);
    }
    this.#start = start;
    this.#fixed = fixed;
    this.#freeOperators = [...operators.keys()].filter(
      (id) => useful[id] && operators[id].needs.length === 0,
    );
    this.#users = users(facts, operators, (id) => useful[id]);
    this.#enterNewFacts();
    this.#goalAtFirst = goal.patterns.map(() => -1);
    for (const fact of fixed) this.#meet(fact, 0, this.#goalAtFirst);
  }

  /** The model of a call. `cutOff` is {@link CUT_OFF}, except in tests. */
  static create(
    initial: State,
    schemas: ReadonlyArray<OperatorSchema>,
    goal: Goal,
    guard: Guard,
    estimate: Estimate,
    detectAlike: boolean,
    cutOff: number,
  ): Computing | Stop {
    const facts = Facts.startingWith(initial);
    const operators = schemas.map((schema) => facts.operator(schema));
    const test = GoalTest.create(facts, goal);
    const useful = usefulOperators(operators, test, facts.functorCount);

    // A cost function is given constants that are not known yet, so it rules out every group.
    const pricesAnObject = schemas.some(
      (schema, id) => useful[id] && schema.cost.kind === "computed" && schema.parameters.length > 0,
    );
    let alike = Alike.none();
    if (detectAlike && !pricesAnObject) {
      const numeric = comparesOrComputes(schemas, goal);
      const detected = Alike.detect(facts, operators, test.patterns, [], numeric, guard);
      if (typeof detected === "string") return detected;
      alike = detected;
    }
    return new Computing(
      initial,
      schemas,
      estimate,
      cutOff,
      guard,
      facts,
      operators,
      test,
      useful,
      alike,
    );
  }

  start(): ReadonlyArray<number> {
    return this.#start;
  }

  estimate(state: ReadonlyArray<number>): number | undefined | Stop {
    this.#estimates++;
    this.#offers.clear();
    const goal = this.#goalAtFirst.slice();
    for (const fact of state) {
      this.#settle(fact, 0);
      this.#meet(fact, 0, goal);
    }
    if (goal.every((known) => known >= 0)) return 0;

    const stop = this.open(state);
    if (stop !== undefined) return stop;
    for (const id of this.#free) this.#apply(id);
    for (const fact of state) this.#countDown(fact, this.#steps.length);

    let priced = 0;
    for (;;) {
      const offer = this.#nextOffer();
      if (offer === undefined) return undefined;
      const { fact, price: bound } = offer;
      if (priced === this.#cutOff) {
        // Prices never fall, so no price found is above this one.
        if (this.#estimate === "max") return bound;
        return together(
          this.#estimate,
          goal.map((known) => (known < 0 ? bound : known)),
        );
      }
      priced++;
      this.#settle(fact, bound);
      this.#meet(fact, bound, goal);
      if (goal.every((known) => known >= 0)) return together(this.#estimate, goal);

      const madeBefore = this.#steps.length;
      const stopped = this.#learn(fact);
      if (stopped !== undefined) return stopped;
      this.#countDown(fact, madeBefore);
      // A new step's other preconditions were known, but may have no price in this estimate.
      for (let id = madeBefore; id < this.#steps.length; id++) {
        let count = 0;
        for (const need of this.#steps[id].needs) if (!this.#isSettled(need)) count++;
        this.#missingIn[id] = this.#estimates;
        this.#missing[id] = count;
        if (count === 0) this.#apply(id);
      }
    }
  }

  open(state: ReadonlyArray<number>): Stop | undefined {
    if (!this.#begun) {
      this.#begun = true;
      for (const id of this.#freeOperators) {
        const stop = this.#join(id, 0, 0).runWithoutNeeds();
        if (stop !== undefined) return stop;
      }
      const stop = this.#makeSteps();
      if (stop !== undefined) return stop;
      for (const fact of this.#fixed) {
        const stopped = this.#learn(fact);
        if (stopped !== undefined) return stopped;
      }
    }
    for (const fact of state) {
      const stop = this.#learn(fact);
      if (stop !== undefined) return stop;
    }
    return undefined;
  }

  applicable(state: ReadonlyArray<number>): number[] {
    const entries = this.#entries;
    for (const fact of state) entries[fact].holds = true;
    const applicable = this.#free.slice();
    for (const fact of state) {
      for (const id of entries[fact].neededBy) {
        const { needs } = this.#steps[id];
        // Each step is looked at once, at its first precondition.
        if (needs[0] === fact && needs.every((need) => entries[need].holds)) applicable.push(id);
      }
    }
    for (const fact of state) entries[fact].holds = false;

    const { constants } = this.#facts;
    return applicable.sort((a, b) => {
      const first = this.#steps[a];
      const second = this.#steps[b];
      if (first.schema !== second.schema) return first.schema - second.schema;
      for (let i = 0; i < first.values.length; i++) {
        const order = compareConstants(constants[first.values[i]], constants[second.values[i]]);
        if (order !== 0) return order;
      }
      return 0;
    });
  }

  step(position: number): Step {
    return this.#steps[position];
  }

  firstInSituation(state: ReadonlyArray<number>): boolean[] {
    return this.#alike.firstInSituation(state);
  }

  missingConditions(state: ReadonlyArray<number>): number[] {
    const met = this.#goalAtFirst.slice();
    for (const fact of state) this.#meet(fact, 0, met);
    const missing: number[] = [];
    for (let i = 0; i < met.length; i++) if (met[i] < 0) missing.push(i);
    return missing;
  }

  isGoal(state: ReadonlyArray<number>, guard: Guard): boolean | Stop {
    const conditions: Condition[] = this.#goal.patterns.map((_, condition) => {
      const matches: Array<{ fact: number; args: ReadonlyArray<number> }> = [];
      for (const facts of [this.#fixed, state]) {
        for (const fact of facts) {
          if (this.#entries[fact].meets.includes(condition)) {
            matches.push({ fact: -1, args: this.#facts.argsOf(fact) });
          }
        }
      }
      return { matches, always: false };
    });
    return isSatisfied(this.#goal, this.#facts.constants, conditions, new Uint8Array(0), guard);
  }

  get groundSteps(): number {
    return this.#found.length;
  }

  get constants(): ReadonlyArray<Constant> {
    return this.#facts.constants;
  }

  operator(schema: number): Operator {
    return this.#operators[schema];
  }

  #join(id: number, newest: number, position: number): Join {
    return new Join(
      this.#facts,
      this.#operators[id],
      id,
      newest,
      position,
      this.#guard,
      this.#found,
    );
  }

  // Makes an entry for each fact that has none yet.
  #enterNewFacts(): void {
    const facts = this.#facts;
    for (let fact = this.#entries.length; fact < facts.length; fact++) {
      this.#alike.list(facts.functorOf(fact), facts.argsOf(fact));
      const meets: number[] = [];
      for (let condition = 0; condition < this.#goal.patterns.length; condition++) {
        if (this.#goal.isMetBy(condition, fact, facts)) meets.push(condition);
      }
      this.#entries.push({
        known: false,
        holds: false,
        meets,
        neededBy: [],
        price: 0,
        offered: 0,
        settled: 0,
        spelled: facts.spelled(fact),
      });
    }
  }

  // Makes the fact known, and every step whose preconditions are all known with it.
  #learn(fact: number): Stop | undefined {
    const entry = this.#entries[fact];
    if (entry.known) return undefined;
    entry.known = true;
    this.#facts.publish(fact);
    for (const [id, position] of this.#users[this.#facts.functorOf(fact)]) {
      const stop = this.#join(id, fact, position).run();
      if (stop !== undefined) return stop;
    }
    return this.#makeSteps();
  }

  // Completes the steps that joins have found since the last call.
  #makeSteps(): Stop | undefined {
    const facts = this.#facts;
    const found = this.#found;
    for (let id = this.#steps.length; id < found.length; id++) {
      const schema = found.operator[id];
      const operator = this.#operators[schema];
      const values = found.valuesOf(id);
      const cost = price(
        this.#schemas[schema],
        operator,
        values,
        facts,
        this.#initial,
        this.#guard,
      );
      if (typeof cost !== "number") return cost.stop;

      const needs = new Set<number>();
      for (const fact of found.needsOf(id)) {
        if (this.#changeable[facts.functorOf(fact)]) needs.add(fact);
      }
      const adds = ascending(operator.adds.map((add) => facts.addEffect(add, operator, values)));
      // Also one that no step has added yet: a later one may.
      const deletes = ascending(
        operator.deletes.map((pattern) => facts.add(pattern.functor, instantiate(pattern, values))),
      ).filter((fact) => !adds.includes(fact));

      const step: Step = {
        schema,
        values,
        cost,
        needs: [...needs],
        adds,
        deletes,
        member: this.#alike.memberOf(values),
      };
      this.#enterNewFacts();
      for (const fact of step.needs) this.#entries[fact].neededBy.push(id);
      if (step.needs.length === 0) this.#free.push(id);
      this.#steps.push(step);
      this.#missing.push(0);
      this.#missingIn.push(0);
    }
    return undefined;
  }

  #settle(fact: number, at: number): void {
    const entry = this.#entries[fact];
    entry.price = at;
    entry.settled = this.#estimates;
  }

  #isSettled(fact: number): boolean {
    return this.#entries[fact].settled === this.#estimates;
  }

  // Offers the effects of a step whose preconditions all have their prices.
  #apply(id: number): void {
    const step = this.#steps[id];
    const needs = step.needs.map((fact) => this.#entries[fact].price);
    const offered = addCapped(together(this.#estimate, needs), step.cost);
    for (const fact of step.adds) {
      const entry = this.#entries[fact];
      const better = entry.offered !== this.#estimates || offered < entry.price;
      if (entry.settled !== this.#estimates && better) {
        entry.price = offered;
        entry.offered = this.#estimates;
        this.#offers.push({ price: offered, fact, spelled: entry.spelled });
      }
    }
  }

  // Applies each step made before `end` for which this fact was the last without a price.
  #countDown(fact: number, end: number): void {
    for (const id of this.#entries[fact].neededBy) {
      if (id >= end) break; // the list is ascending
      if (this.#missingIn[id] !== this.#estimates) {
        this.#missingIn[id] = this.#estimates;
        this.#missing[id] = this.#steps[id].needs.length;
      }
      if (--this.#missing[id] === 0) this.#apply(id);
    }
  }

  // The unpriced fact with the lowest offer.
  #nextOffer(): Offer | undefined {
    for (;;) {
      const offer = this.#offers.pop();
      if (offer === undefined || !this.#isSettled(offer.fact)) return offer;
    }
  }

  #meet(fact: number, at: number, goal: number[]): void {
    for (const condition of this.#entries[fact].meets) {
      if (goal[condition] < 0) goal[condition] = at;
    }
  }
}

const ascending = (facts: ReadonlyArray<number>): number[] =>
  [...new Set(facts)].sort((a, b) => a - b);

// The operators that add a predicate which the goal or a useful operator reads.
function usefulOperators(
  operators: ReadonlyArray<Operator>,
  goal: GoalTest,
  functorCount: number,
): boolean[] {
  const wanted = new Array<boolean>(functorCount).fill(false);
  for (const pattern of goal.patterns) wanted[pattern.functor] = true;
  const useful = operators.map(() => false);
  for (let changed = true; changed; ) {
    changed = false;
    for (const [id, operator] of operators.entries()) {
      if (useful[id] || !operator.adds.some((add) => wanted[add.functor])) continue;
      useful[id] = true;
      changed = true;
      for (const need of operator.needs) wanted[need.functor] = true;
    }
  }
  return useful;
}

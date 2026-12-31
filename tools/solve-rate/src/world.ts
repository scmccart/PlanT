/**
 * A world the exhaustive search can judge: the pool rules of design decision 2 and world rules 1
 * and 2 of design decision 3 (openspec change `solve-rate-yardstick`). World rule 3, the limit on
 * reachable states, and world rule 4, that no reachable state breaks a limit the world states
 * (openspec change `declared-limits`), can only be found by searching, so the oracle reports them.
 *
 * A {@link World} exists only when the pool rules and world rules 1 and 2 hold, so nothing
 * downstream checks those again.
 *
 * @module
 */

import {
  type factStore,
  language,
  type planner,
  unification,
} from "../../../typescript/src/mod.ts";
import type { Comparison, Sum } from "./arithmetic.ts";
import type { WorldFault } from "./violation.ts";

/** World rule 3: the most reachable states a world may have. */
export const MAX_REACHABLE_STATES = 100_000;

/** The most pool conditions a measured goal combines. */
export const MAX_GOAL_SIZE = 3;

/**
 * The largest operator cost the tool accepts. A least cost is a sum over at most
 * {@link MAX_REACHABLE_STATES} steps, so under this bound every sum the search makes is an exact
 * whole number. World rule 2 exists to keep sums exact.
 */
export const MAX_OPERATOR_COST: number = Math.floor(
  Number.MAX_SAFE_INTEGER / (MAX_REACHABLE_STATES + 1),
);

/** One goal of a world's pool: a name and its single condition. */
export interface PoolGoal {
  /** The goal's name, as written in the world. */
  readonly name: string;
  /** The goal's one condition; it may hold variables. */
  readonly condition: unification.Fact;
}

/** A fact a step adds: a functor, and arguments that may be sums. */
export interface Addition {
  readonly functor: string;
  readonly args: readonly (unification.Term | Sum)[];
}

/** An operator of a judged world: its cost is a whole number and its preconditions bind it. */
export interface Operator {
  /** The operator's name. */
  readonly name: string;
  /** The conditions a state must hold for a step of this operator to apply. */
  readonly preconditions: readonly unification.Fact[];
  /** The comparisons that must be true as well. */
  readonly comparisons: readonly Comparison[];
  /** The facts a step adds. A step whose sums do not all give a number does not exist. */
  readonly adds: readonly Addition[];
  /** The facts a step removes, before it adds. */
  readonly deletes: readonly unification.Fact[];
  /** The cost of one step: a whole number, zero or more. */
  readonly cost: number;
}

/**
 * A limit a judged world states: for each value of the `key`, at most `count` distinct facts of
 * any reachable state match the `patterns`. The oracle checks it and answers no goal with it.
 */
export interface StatedLimit {
  /** The limit as the Planter language writes it. */
  readonly text: string;
  /** The most facts that may hold together. */
  readonly count: number;
  /** The variables whose values are counted apart; every one is in every pattern. */
  readonly key: readonly unification.Variable[];
  /** The facts that count. */
  readonly patterns: readonly unification.Fact[];
}

/** One measured goal: one to three pool goals, in pool order. */
export interface MeasuredGoal {
  /** The pool names, in pool order. This is the goal's identity. */
  readonly names: readonly string[];
  /** The conditions of those pool goals, in the same order. */
  readonly conditions: readonly unification.Fact[];
}

/**
 * Every combination of one to `maxSize` of the positions `0` to `count - 1`: by size, and within
 * one size in the order of the positions compared one by one. Three positions give `[0]`, `[1]`,
 * `[2]`, `[0, 1]`, `[0, 2]`, `[1, 2]`, `[0, 1, 2]`.
 */
export function combinations(count: number, maxSize: number = MAX_GOAL_SIZE): number[][] {
  const found: number[][] = [];
  const extend = (chosen: readonly number[], from: number, size: number): void => {
    if (chosen.length === size) {
      found.push([...chosen]);
      return;
    }
    for (let position = from; position < count; position++) {
      extend([...chosen, position], position + 1, size);
    }
  };
  for (let size = 1; size <= Math.min(maxSize, count); size++) extend([], 0, size);
  return found;
}

function variablesOf(facts: Iterable<unification.Fact>): unification.Variable[] {
  const found: unification.Variable[] = [];
  for (const fact of facts) {
    for (const term of fact.args) if (unification.isVariable(term)) found.push(term);
  }
  return found;
}

/** The pool of `document`, or every pool rule it breaks. */
function poolOf(document: language.Document): unification.Result<PoolGoal[], WorldFault[]> {
  if (document.goals.length === 0) return unification.err([{ rule: "noGoal" }]);
  const faults: WorldFault[] = [];
  const pool: PoolGoal[] = [];
  // The first pool goal each variable name was seen in, and the names already reported.
  const firstUse = new Map<string, string>();
  const reported = new Set<string>();
  for (const { name, goal } of document.goals) {
    if (name === undefined) {
      // The language lets a text with a single goal leave it unnamed; the pool cannot use it.
      faults.push({ rule: "unnamedGoal" });
      continue;
    }
    const [condition] = goal.conditions;
    if (condition === undefined || goal.conditions.length !== 1 || goal.comparisons.length > 0) {
      faults.push({
        rule: "poolGoalNotOneCondition",
        goal: name,
        conditions: goal.conditions.length,
        ...(goal.comparisons.length > 0 ? { comparisons: goal.comparisons.length } : {}),
      });
    } else {
      pool.push({ name, condition });
    }
    for (const variable of variablesOf(goal.conditions)) {
      const earlier = firstUse.get(variable.name);
      if (earlier === undefined) {
        firstUse.set(variable.name, name);
      } else if (earlier !== name && !reported.has(variable.name)) {
        reported.add(variable.name);
        faults.push({
          rule: "variableInTwoPoolGoals",
          variable: String(variable),
          goals: [earlier, name],
        });
      }
    }
  }
  return faults.length > 0 ? unification.err(faults) : unification.ok(pool);
}

/** The planner's expression as a plain value, without its arithmetic. */
function sumOf({ first, rest }: planner.Expression): Sum {
  return { first, rest: rest.map(({ sign, operand }) => ({ sign, operand })) };
}

/** The operators of `schemas`, or every break of world rules 1 and 2 among them. */
function operatorsOf(
  schemas: readonly planner.OperatorSchema[],
): unification.Result<Operator[], WorldFault[]> {
  const faults: WorldFault[] = [];
  const operators: Operator[] = [];
  for (const schema of schemas) {
    const bound = variablesOf(schema.preconditions);
    for (const parameter of schema.parameters) {
      if (bound.some((variable) => variable.equals(parameter))) continue;
      faults.push({
        rule: "parameterNotInPrecondition",
        operator: schema.name,
        parameter: String(parameter),
      });
    }
    if (schema.cost.kind !== "static") {
      // Only a host builds such a schema; the language holds static costs only.
      faults.push({
        rule: "costNotWholeNumber",
        operator: schema.name,
        cost: "computed by the host",
      });
      continue;
    }
    const cost = schema.cost.cost.value;
    if (!Number.isInteger(cost) || cost > MAX_OPERATOR_COST) {
      faults.push({
        rule: "costNotWholeNumber",
        operator: schema.name,
        cost: Number.isInteger(cost)
          ? `${schema.cost.cost}, above the largest cost that sums exactly, ${MAX_OPERATOR_COST}`
          : String(schema.cost.cost),
      });
      continue;
    }
    operators.push({
      name: schema.name,
      preconditions: schema.preconditions,
      comparisons: schema.comparisons.map(({ left, relation, right }) => ({
        left: sumOf(left),
        relation,
        right: sumOf(right),
      })),
      adds: schema.addList.map((effect) => ({
        functor: effect.functor,
        args: effect.args.map((arg) => ("rest" in arg ? sumOf(arg) : arg)),
      })),
      deletes: schema.deleteList,
      cost,
    });
  }
  return faults.length > 0 ? unification.err(faults) : unification.ok(operators);
}

/**
 * A world that keeps the pool rules and world rules 1 and 2: its start state, its operators, and
 * its goal pool. {@link World.fromDocument} and {@link World.load} are the only ways to get one.
 */
export class World {
  /** The start state: the world's facts. */
  readonly start: factStore.State;
  /** The operators, in the order they are written. */
  readonly operators: readonly Operator[];
  /** The goal pool, in the order it is written; never empty. */
  readonly pool: readonly PoolGoal[];
  /** The limits the world states, in the order they are written. */
  readonly limits: readonly StatedLimit[];
  /**
   * The world's operator schemas and limits as the planner takes them. Only the commands that plan
   * read this; the oracle works from {@link World.operators} and {@link World.limits}.
   */
  readonly schemas: planner.SchemaSet;

  /** Not callable outside this module; use {@link World.fromDocument} or {@link World.load}. */
  private constructor(
    start: factStore.State,
    operators: readonly Operator[],
    pool: readonly PoolGoal[],
    schemas: planner.SchemaSet,
  ) {
    this.start = start;
    this.operators = operators;
    this.pool = pool;
    this.limits = Object.freeze(
      schemas.limits.map((limit) => ({
        text: String(limit),
        count: limit.count,
        key: limit.key,
        patterns: limit.patterns,
      })),
    );
    this.schemas = schemas;
    Object.freeze(this);
  }

  /** Whether some operator holds a comparison or a sum, which not every strategy can plan with. */
  get usesNumbers(): boolean {
    return this.operators.some(
      ({ comparisons, adds }) =>
        comparisons.length > 0 || adds.some(({ args }) => args.some((arg) => "rest" in arg)),
    );
  }

  /**
   * Accepts a loaded document as a world, or returns every pool rule and every one of world rules
   * 1 and 2 that it breaks, pool rules first.
   */
  static fromDocument(document: language.Document): unification.Result<World, WorldFault[]> {
    const pool = poolOf(document);
    const operators = operatorsOf(document.schemas.schemas);
    if (!pool.ok || !operators.ok) {
      return unification.err([
        ...(pool.ok ? [] : pool.error),
        ...(operators.ok ? [] : operators.error),
      ]);
    }
    return unification.ok(
      new World(
        document.state,
        Object.freeze(operators.value),
        Object.freeze(pool.value),
        document.schemas,
      ),
    );
  }

  /** Loads Planter language text as a world. A text that does not load is one fault. */
  static load(text: string): unification.Result<World, WorldFault[]> {
    const loaded = language.load(text);
    if (!loaded.ok) {
      return unification.err([
        { rule: "worldDoesNotLoad", errors: loaded.error.errors.map((error) => String(error)) },
      ]);
    }
    return World.fromDocument(loaded.value);
  }

  /**
   * The world's measured goals: every combination of one to three pool goals, by size and then by
   * pool position. A pool of four gives 14.
   */
  measuredGoals(): MeasuredGoal[] {
    return combinations(this.pool.length).map((positions) => {
      const chosen = positions.map((position) => this.pool[position]);
      return {
        names: chosen.map((goal) => goal.name),
        conditions: chosen.map((goal) => goal.condition),
      };
    });
  }
}

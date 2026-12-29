import type { State } from "../fact_store/state.ts";
import { Fact } from "../unification/fact.ts";
import { Renaming } from "../unification/rename.ts";
import { err, ok, type Result } from "../unification/result.ts";
import { type Constant, isBlank, type Variable } from "../unification/term.ts";
import { Cost } from "./cost.ts";
import { type Comparison, Effect, renameComparison, renameEffect } from "./numbers.ts";

/**
 * What a {@link StepArguments} lookup finds.
 *
 * - `known`: the argument's constant.
 * - `notYetKnown`: the operator has this parameter, and the search has not found its value yet.
 *   Only the `backward` strategy asks for a price this early.
 * - `noSuchParameter`: the operator has no such parameter, which is most often a typing mistake in
 *   the cost function.
 */
export type StepArgument =
  | {
      /** Discriminant. */
      readonly kind: "known";
      /** The argument's constant. */
      readonly value: Constant;
    }
  | {
      /** Discriminant. */
      readonly kind: "notYetKnown";
    }
  | {
      /** Discriminant. */
      readonly kind: "noSuchParameter";
    };

const NOT_YET_KNOWN: StepArgument = Object.freeze({ kind: "notYetKnown" });
const NO_SUCH_PARAMETER: StepArgument = Object.freeze({ kind: "noSuchParameter" });

/**
 * The arguments of the step that a cost function prices: one for each parameter of the operator,
 * found by the parameter's name as the schema's author wrote it, or by position.
 */
export class StepArguments {
  readonly #arguments: ReadonlyArray<readonly [Variable, Constant | undefined]>;

  private constructor(args: ReadonlyArray<readonly [Variable, Constant | undefined]>) {
    this.#arguments = args;
    Object.freeze(this);
  }

  /**
   * The arguments of a step, in parameter order, each with its value if that is known. The planner
   * builds these itself. A host needs this only to test a cost function on its own.
   */
  static of(args: Iterable<readonly [Variable, Constant | undefined]>): StepArguments {
    return new StepArguments([...args]);
  }

  /** The argument of the parameter with this name, given without the leading `?`. */
  get(parameter: string): StepArgument {
    return this.at(this.#arguments.findIndex(([variable]) => variable.name === parameter));
  }

  /** The argument at this position, counting from zero. */
  at(position: number): StepArgument {
    const found = this.#arguments[position];
    if (found === undefined) return NO_SUCH_PARAMETER;
    const value = found[1];
    return value === undefined ? NOT_YET_KNOWN : Object.freeze({ kind: "known", value });
  }

  /** How many parameters the operator has. */
  get length(): number {
    return this.#arguments.length;
  }
}

/**
 * Cost specification for an {@link OperatorSchema}: a fixed {@link Cost}, or a host function of
 * the step's arguments and the start state.
 *
 * # When a cost function is called
 *
 * The state is always the start state of the call. The function must give the same answer whenever
 * it is asked about the same arguments and state (see `docs/designs/planner.md`).
 *
 * - A **forward** strategy asks once for each step that could be useful, before it searches, with
 *   every argument known. It asks about steps the plan does not use.
 * - The **backward** strategy asks when a step enters a partial plan, and an argument may then be
 *   `notYetKnown`. The function should return the least the step could cost, for the best search
 *   order. It asks again for each step of a solution, with every argument known, and the plan
 *   reports that price.
 *
 * A `static` cost is always the same value. Costs must be non-negative, which the {@link Cost} type
 * guarantees.
 *
 * The planner calls a `computed` function synchronously and does not catch exceptions; one thrown
 * by the host function propagates out of the planning call.
 *
 * `ActionCost` has no equality: a function's identity is not structurally meaningful, and
 * {@link OperatorSchema} equality excludes `cost`.
 */
export type ActionCost =
  | {
      /** Discriminant: a fixed cost. */
      readonly kind: "static";
      /** The fixed cost, the same for every step and in every state. */
      readonly cost: Cost;
    }
  | {
      /** Discriminant: a cost computed by a host function. */
      readonly kind: "computed";
      /** The host function computing the cost from the step's arguments and the start state. */
      readonly evaluate: (args: StepArguments, state: State) => Cost;
    };

/** Factories for {@link ActionCost}. */
export const ActionCost: {
  /** A fixed cost, independent of arguments and state. */
  static(cost: Cost): ActionCost;
  /** A host function computing cost, called as documented on {@link ActionCost}. */
  computed(evaluate: (args: StepArguments, state: State) => Cost): ActionCost;
} = Object.freeze({
  static(cost: Cost): ActionCost {
    return Object.freeze({ kind: "static", cost });
  },
  computed(evaluate: (args: StepArguments, state: State) => Cost): ActionCost {
    return Object.freeze({ kind: "computed", evaluate });
  },
});

/**
 * A construction-contract violation for {@link OperatorSchema}, returned as the `error` of a
 * failed {@link Result}; a value to inspect, so it does not extend `Error`.
 */
export class SchemaShapeError {
  /** Which rule was violated; the name was empty or whitespace-only. */
  readonly kind = "emptyName";
  /** The rejected name, verbatim. */
  readonly value: string;
  /** A human-readable message naming the rejected value and the rule. */
  readonly message: string;

  /** Builds an error for the rejected `value`. */
  constructor(value: string) {
    this.value = value;
    this.message = `operator schema name must not be empty or whitespace; got ${JSON.stringify(
      value,
    )}`;
    Object.freeze(this);
  }

  /** The message. */
  toString(): string {
    return this.message;
  }
}

/** The inputs to {@link OperatorSchema.create}; every field but `name` is optional. */
export interface OperatorSchemaOptions {
  /** The schema name; must not be empty or whitespace-only. */
  readonly name: string;
  /** The formal parameters, in declaration order. Defaults to none. */
  readonly parameters?: ReadonlyArray<Variable>;
  /** Conditions that must hold for the operator to apply. Defaults to none. */
  readonly preconditions?: ReadonlyArray<Fact>;
  /**
   * Comparisons that must also be true for the operator to apply. Every variable they use must
   * occur in a precondition, which registration checks. Defaults to none. Only the forward
   * strategies plan with a schema that compares numbers.
   */
  readonly comparisons?: ReadonlyArray<Comparison>;
  /**
   * Facts the operator asserts true when applied, some of them perhaps with a computed number,
   * such as `hp(?e, ?h - 3)`. Each variable of a sum must occur in a precondition, which
   * registration checks. Defaults to none.
   */
  readonly addList?: ReadonlyArray<Effect>;
  /** Facts the operator asserts false when applied. Defaults to none. */
  readonly deleteList?: ReadonlyArray<Fact>;
  /** The cost of applying the operator. Defaults to a static cost of 1. */
  readonly cost?: ActionCost;
}

const DEFAULT_COST: ActionCost = ActionCost.static(unitCost());

function unitCost(): Cost {
  const one = Cost.create(1);
  if (!one.ok) throw new Error("Planner bug: 1 is not a valid cost");
  return one.value;
}

let readPlainAdds: (schema: OperatorSchema) => ReadonlyArray<Fact>;

// The effects without a sum: `addList` itself when none holds one, so that a copy can share it.
function plainOf(addList: ReadonlyArray<Effect>): ReadonlyArray<Fact> {
  const plain = addList.filter((effect) => effect instanceof Fact);
  return plain.length === addList.length ? (addList as ReadonlyArray<Fact>) : Object.freeze(plain);
}

/**
 * The effects of `schema`'s add list that hold no sum, as the facts that `backward` unifies. It
 * refuses a model with a sum, so there these are all of them.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function plainAdds(schema: OperatorSchema): ReadonlyArray<Fact> {
  return readPlainAdds(schema);
}

/**
 * Whether an effect of `schema` holds a sum.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function computes(schema: OperatorSchema): boolean {
  return readPlainAdds(schema).length < schema.addList.length;
}

/**
 * One lifted STRIPS action definition: a name, its parameters, the preconditions and add/delete
 * lists over those parameters (and any other variables), its comparisons, and the cost of
 * applying it.
 *
 * {@link OperatorSchema.create} validates only local shape (a non-empty name); the cross-schema
 * semantic checks belong to `SchemaSet`.
 */
export class OperatorSchema {
  /** The name; with the parameter count it identifies the registration signature. */
  readonly name: string;
  /** The formal parameters, in declaration order. */
  readonly parameters: ReadonlyArray<Variable>;
  /** The conditions that must hold for the operator to apply. */
  readonly preconditions: ReadonlyArray<Fact>;
  /** The comparisons that must be true for the operator to apply, beside the preconditions. */
  readonly comparisons: ReadonlyArray<Comparison>;
  /**
   * What the operator asserts true when applied, some of it perhaps with a number that is
   * computed when the step is made.
   */
  readonly addList: ReadonlyArray<Effect>;
  /** The facts the operator asserts false when applied. */
  readonly deleteList: ReadonlyArray<Fact>;
  /** The cost of applying the operator; excluded from {@link OperatorSchema.equals}. */
  readonly cost: ActionCost;
  readonly #plainAdds: ReadonlyArray<Fact>;

  static {
    readPlainAdds = (schema: OperatorSchema): ReadonlyArray<Fact> => schema.#plainAdds;
  }

  /** Takes already-frozen arrays as given. */
  private constructor(
    name: string,
    parameters: ReadonlyArray<Variable>,
    preconditions: ReadonlyArray<Fact>,
    comparisons: ReadonlyArray<Comparison>,
    addList: ReadonlyArray<Effect>,
    plainAdds: ReadonlyArray<Fact>,
    deleteList: ReadonlyArray<Fact>,
    cost: ActionCost,
  ) {
    this.name = name;
    this.parameters = parameters;
    this.preconditions = preconditions;
    this.comparisons = comparisons;
    this.addList = addList;
    this.deleteList = deleteList;
    this.cost = cost;
    this.#plainAdds = plainAdds;
    Object.freeze(this);
  }

  /** Builds a schema, validating local shape only; copies and freezes every sequence. */
  static create(options: OperatorSchemaOptions): Result<OperatorSchema, SchemaShapeError> {
    if (isBlank(options.name)) return err(new SchemaShapeError(options.name));
    const addList = Object.freeze([...(options.addList ?? [])]);
    return ok(
      new OperatorSchema(
        options.name,
        Object.freeze([...(options.parameters ?? [])]),
        Object.freeze([...(options.preconditions ?? [])]),
        Object.freeze([...(options.comparisons ?? [])]),
        addList,
        plainOf(addList),
        Object.freeze([...(options.deleteList ?? [])]),
        options.cost ?? DEFAULT_COST,
      ),
    );
  }

  /**
   * A fresh-variable copy: one {@link Renaming} applied across the parameters, the three lists
   * and the comparisons, so a variable shared between a precondition and an effect renames to the same fresh
   * variable within the copy, while nothing is shared with this schema or any other copy. The
   * cost transfers unchanged: a renamed parameter keeps its name, by which a computed cost finds
   * its argument.
   */
  standardizeApart(): OperatorSchema {
    const renaming = Renaming.fresh();
    const facts = (list: ReadonlyArray<Fact>): readonly Fact[] =>
      Object.freeze(list.map((f) => renaming.applyFact(f)));
    const parameters = Object.freeze(this.parameters.map((p) => renaming.rename(p)));
    const preconditions = facts(this.preconditions);
    // Backward search makes a copy for every operator it tries, so one without numbers does no work
    // for them.
    const comparisons =
      this.comparisons.length === 0
        ? this.comparisons
        : Object.freeze(this.comparisons.map((c) => renameComparison(c, renaming)));
    const plain = this.#plainAdds === this.addList ? facts(this.#plainAdds) : undefined;
    const addList =
      plain ?? Object.freeze(this.addList.map((effect) => renameEffect(effect, renaming)));
    return new OperatorSchema(
      this.name,
      parameters,
      preconditions,
      comparisons,
      addList,
      plain ?? plainOf(addList),
      facts(this.deleteList),
      this.cost,
    );
  }

  /** Structural equality over the name and the five sequences, in order; cost is excluded. */
  equals(other: OperatorSchema): boolean {
    return (
      this.name === other.name &&
      sameSequence(this.parameters, other.parameters) &&
      sameSequence(this.preconditions, other.preconditions) &&
      sameSequence(this.comparisons, other.comparisons) &&
      this.addList.length === other.addList.length &&
      this.addList.every((effect, i) => Effect.equals(effect, other.addList[i])) &&
      sameSequence(this.deleteList, other.deleteList)
    );
  }
}

function sameSequence<T extends { equals(other: T): boolean }>(
  a: ReadonlyArray<T>,
  b: ReadonlyArray<T>,
): boolean {
  return a.length === b.length && a.every((item, i) => item.equals(b[i]));
}

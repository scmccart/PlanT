import type { State } from "../fact_store/state.ts";
import type { Fact } from "../unification/fact.ts";
import { Renaming } from "../unification/rename.ts";
import { err, ok, type Result } from "../unification/result.ts";
import type { Substitution } from "../unification/substitution.ts";
import { isBlank, type Variable } from "../unification/term.ts";
import { Cost } from "./cost.ts";

/**
 * Cost specification for an {@link OperatorSchema}: a fixed {@link Cost}, or a host function
 * computed from the accumulated bindings and the initial state.
 *
 * # Two-phase evaluation contract
 *
 * A `computed` cost is evaluated in two phases (see `docs/designs/planner.md`):
 *
 * 1. **At instantiation time**, when regression may not yet have bound every parameter. The host
 *    function should return a lower-bound estimate for unbound variables; that value is the
 *    step's `g` contribution and guides the search.
 * 2. **At solution extraction**, under the final ground bindings, so the plan reports the true
 *    cost of the steps it contains.
 *
 * A `static` cost is unaffected: it is the same value either time. Costs must be non-negative,
 * which the {@link Cost} type guarantees; A*'s optimality guarantee depends on it.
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
      /** The fixed cost, the same at every binding and in every state. */
      readonly cost: Cost;
    }
  | {
      /** Discriminant: a cost computed by a host function. */
      readonly kind: "computed";
      /** The host function computing the cost from the bindings and the state. */
      readonly evaluate: (bindings: Substitution, state: State) => Cost;
    };

/** Factories for {@link ActionCost}. */
export const ActionCost: {
  /** A fixed cost, independent of bindings or state. */
  static(cost: Cost): ActionCost;
  /** A host function computing cost, evaluated under the two-phase contract on {@link ActionCost}. */
  computed(evaluate: (bindings: Substitution, state: State) => Cost): ActionCost;
} = Object.freeze({
  static(cost: Cost): ActionCost {
    return Object.freeze({ kind: "static", cost });
  },
  computed(evaluate: (bindings: Substitution, state: State) => Cost): ActionCost {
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
  /** Facts the operator asserts true when applied. Defaults to none. */
  readonly addList?: ReadonlyArray<Fact>;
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

/**
 * One lifted STRIPS action definition: a name, its parameters, the preconditions and add/delete
 * lists over those parameters (and any other variables), and the cost of applying it.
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
  /** The facts the operator asserts true when applied. */
  readonly addList: ReadonlyArray<Fact>;
  /** The facts the operator asserts false when applied. */
  readonly deleteList: ReadonlyArray<Fact>;
  /** The cost of applying the operator; excluded from {@link OperatorSchema.equals}. */
  readonly cost: ActionCost;

  /** Takes already-frozen arrays as given. */
  private constructor(
    name: string,
    parameters: ReadonlyArray<Variable>,
    preconditions: ReadonlyArray<Fact>,
    addList: ReadonlyArray<Fact>,
    deleteList: ReadonlyArray<Fact>,
    cost: ActionCost,
  ) {
    this.name = name;
    this.parameters = parameters;
    this.preconditions = preconditions;
    this.addList = addList;
    this.deleteList = deleteList;
    this.cost = cost;
    Object.freeze(this);
  }

  /** Builds a schema, validating local shape only; copies and freezes every sequence. */
  static create(options: OperatorSchemaOptions): Result<OperatorSchema, SchemaShapeError> {
    if (isBlank(options.name)) return err(new SchemaShapeError(options.name));
    return ok(
      new OperatorSchema(
        options.name,
        Object.freeze([...(options.parameters ?? [])]),
        Object.freeze([...(options.preconditions ?? [])]),
        Object.freeze([...(options.addList ?? [])]),
        Object.freeze([...(options.deleteList ?? [])]),
        options.cost ?? DEFAULT_COST,
      ),
    );
  }

  /**
   * A fresh-variable copy: one {@link Renaming} applied across the parameters and all three
   * lists, so a variable shared between a precondition and an effect renames to the same fresh
   * variable within the copy, while nothing is shared with this schema or any other copy. The
   * cost transfers unchanged, since a computed cost receives the accumulated substitution at
   * evaluation time, which by then binds the renamed variables.
   */
  standardizeApart(): OperatorSchema {
    const renaming = Renaming.fresh();
    const facts = (list: ReadonlyArray<Fact>): readonly Fact[] =>
      Object.freeze(list.map((f) => renaming.applyFact(f)));
    return new OperatorSchema(
      this.name,
      Object.freeze(this.parameters.map((p) => renaming.rename(p))),
      facts(this.preconditions),
      facts(this.addList),
      facts(this.deleteList),
      this.cost,
    );
  }

  /** Structural equality over the name and the four sequences, in order; cost is excluded. */
  equals(other: OperatorSchema): boolean {
    return (
      this.name === other.name &&
      sameSequence(this.parameters, other.parameters) &&
      sameSequence(this.preconditions, other.preconditions) &&
      sameSequence(this.addList, other.addList) &&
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

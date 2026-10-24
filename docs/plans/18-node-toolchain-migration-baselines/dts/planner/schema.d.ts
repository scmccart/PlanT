import type { State } from "../fact_store/state.js";
import { Fact } from "../unification/fact.js";
import { type Result } from "../unification/result.js";
import type { Substitution } from "../unification/substitution.js";
import { type Variable } from "../unification/term.js";
import { Cost } from "./cost.js";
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
export type ActionCost = {
    readonly kind: "static";
    readonly cost: Cost;
} | {
    readonly kind: "computed";
    readonly evaluate: (bindings: Substitution, state: State) => Cost;
};
/** Factories for {@link ActionCost}. */
export declare const ActionCost: {
    /** A fixed cost, independent of bindings or state. */
    static(cost: Cost): ActionCost;
    /** A host function computing cost, evaluated under the two-phase contract on {@link ActionCost}. */
    computed(evaluate: (bindings: Substitution, state: State) => Cost): ActionCost;
};
/**
 * A construction-contract violation for {@link OperatorSchema}, returned as the `error` of a
 * failed {@link Result}; a value to inspect, so it does not extend `Error`.
 */
export declare class SchemaShapeError {
    /** Which rule was violated; the name was empty or whitespace-only. */
    readonly kind = "emptyName";
    /** The rejected name, verbatim. */
    readonly value: string;
    /** A human-readable message naming the rejected value and the rule. */
    readonly message: string;
    /** Builds an error for the rejected `value`. */
    constructor(value: string);
    /** The message. */
    toString(): string;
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
/**
 * One lifted STRIPS action definition: a name, its parameters, the preconditions and add/delete
 * lists over those parameters (and any other variables), and the cost of applying it.
 *
 * {@link OperatorSchema.create} validates only local shape (a non-empty name); the cross-schema
 * semantic checks belong to `SchemaSet`.
 */
export declare class OperatorSchema {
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
    private constructor();
    /** Builds a schema, validating local shape only; copies and freezes every sequence. */
    static create(options: OperatorSchemaOptions): Result<OperatorSchema, SchemaShapeError>;
    /**
     * A fresh-variable copy: one {@link Renaming} applied across the parameters and all three
     * lists, so a variable shared between a precondition and an effect renames to the same fresh
     * variable within the copy, while nothing is shared with this schema or any other copy. The
     * cost transfers unchanged, since a computed cost receives the accumulated substitution at
     * evaluation time, which by then binds the renamed variables.
     */
    standardizeApart(): OperatorSchema;
    /** Structural equality over the name and the four sequences, in order; cost is excluded. */
    equals(other: OperatorSchema): boolean;
}

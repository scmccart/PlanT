import { type Result } from "../unification/result.js";
import type { OperatorSchema } from "./schema.js";
/**
 * The registration-time rules {@link SchemaSet.create} checks across a whole collection of
 * schemas. Closed by design (ADR-0004, ADR-0005): the corpus matches these names verbatim.
 */
export type SchemaValidationErrorKind = "unboundEffectVariable" | "duplicateSchemaSignature" | "unusedParameter" | "unbindableParameter";
/**
 * One registration-time finding: the offending schema, the rule broken, the offending symbol (a
 * variable's or a signature's display form), and a message that ends with a concrete fix.
 */
export declare class SchemaValidationError {
    /** The name of the schema that broke the rule. */
    readonly schemaName: string;
    /** Which rule was broken. */
    readonly kind: SchemaValidationErrorKind;
    /** The offending variable's display form, or `name/arity` for a duplicate signature. */
    readonly offendingSymbol: string;
    /** A human-readable message that always ends with a concrete suggested fix. */
    readonly message: string;
    /** Not callable outside this module; only `SchemaSet.create` produces findings. */
    private constructor();
    /** The message. */
    toString(): string;
}
/**
 * Every {@link SchemaValidationError} from one {@link SchemaSet.create} call; always non-empty,
 * since a call with no violations returns a `SchemaSet` instead.
 */
export declare class SchemaValidationErrors implements Iterable<SchemaValidationError> {
    /** The findings, in collection order; never empty. */
    readonly errors: ReadonlyArray<SchemaValidationError>;
    private constructor();
    /** Iterates the findings in order. */
    [Symbol.iterator](): Iterator<SchemaValidationError>;
    /** The messages joined with `"; "`. */
    toString(): string;
}
/**
 * A validated, immutable collection of {@link OperatorSchema}s. {@link SchemaSet.create} is the
 * only way to obtain one, so holding a `SchemaSet` certifies bindable effect variables, unique
 * name/arity signatures, no unused parameters, and no unbindable parameters.
 */
export declare class SchemaSet {
    /** Every registered schema, in registration order. */
    readonly schemas: ReadonlyArray<OperatorSchema>;
    private readonly bySignature;
    private constructor();
    /**
     * Collects **every** violation of the four rules before returning, never failing fast. Per
     * schema, in order: unbound effect variable, unused parameter, unbindable parameter; then
     * duplicate signatures across the whole collection. Empty input is valid.
     */
    static create(schemas: Iterable<OperatorSchema>): Result<SchemaSet, SchemaValidationErrors>;
    /**
     * Looks up a schema by registration signature; same-name schemas of different arity (parameter
     * count) are distinct. `undefined` when none was registered.
     */
    get(name: string, arity: number): OperatorSchema | undefined;
}

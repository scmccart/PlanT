import type { Fact } from "../unification/fact.ts";
import { err, ok, type Result } from "../unification/result.ts";
import { isVariable, keyOf, type Variable } from "../unification/term.ts";
import { Limit } from "./limit.ts";
import type { OperatorSchema } from "./schema.ts";

/**
 * The registration-time rules {@link SchemaSet.create} checks across a whole collection of
 * schemas. Closed by design (ADR-0004, ADR-0005): the corpus matches these names verbatim.
 */
export type SchemaValidationErrorKind =
  | "unboundEffectVariable"
  | "duplicateSchemaSignature"
  | "unusedParameter"
  | "unbindableParameter"
  | "limitCountOutOfRange"
  | "limitWithoutPattern"
  | "limitKeyNotInPattern"
  | "limitVariableShared";

let makeError: (
  schemaName: string,
  kind: SchemaValidationErrorKind,
  offendingSymbol: string,
  message: string,
) => SchemaValidationError;
let makeErrors: (errors: ReadonlyArray<SchemaValidationError>) => SchemaValidationErrors;

/**
 * One registration-time finding: the offending schema, the rule broken, the offending symbol (a
 * variable's or a signature's display form), and a message that ends with a concrete fix.
 */
export class SchemaValidationError {
  /** The name of the schema that broke the rule, or the display form of the limit that did. */
  readonly schemaName: string;
  /** Which rule was broken. */
  readonly kind: SchemaValidationErrorKind;
  /**
   * The offending variable's display form, or `name/arity` for a duplicate signature. For a
   * limit's count it is the count, and for a limit without a pattern the limit.
   */
  readonly offendingSymbol: string;
  /** A human-readable message that always ends with a concrete suggested fix. */
  readonly message: string;

  /** Not callable outside this module; only `SchemaSet.create` produces findings. */
  private constructor(
    schemaName: string,
    kind: SchemaValidationErrorKind,
    offendingSymbol: string,
    message: string,
  ) {
    this.schemaName = schemaName;
    this.kind = kind;
    this.offendingSymbol = offendingSymbol;
    this.message = message;
    Object.freeze(this);
  }

  static {
    makeError = (
      schemaName: string,
      kind: SchemaValidationErrorKind,
      offendingSymbol: string,
      message: string,
    ): SchemaValidationError =>
      new SchemaValidationError(schemaName, kind, offendingSymbol, message);
  }

  /** The message. */
  toString(): string {
    return this.message;
  }
}

/**
 * Every {@link SchemaValidationError} from one {@link SchemaSet.create} call; always non-empty,
 * since a call with no violations returns a `SchemaSet` instead.
 */
export class SchemaValidationErrors implements Iterable<SchemaValidationError> {
  /** The findings, in collection order; never empty. */
  readonly errors: ReadonlyArray<SchemaValidationError>;

  private constructor(errors: ReadonlyArray<SchemaValidationError>) {
    this.errors = errors;
    Object.freeze(this);
  }

  static {
    makeErrors = (errors: ReadonlyArray<SchemaValidationError>): SchemaValidationErrors => {
      if (errors.length === 0) {
        throw new Error("Planner bug: SchemaValidationErrors must not be constructed empty");
      }
      return new SchemaValidationErrors(Object.freeze([...errors]));
    };
  }

  /** Iterates the findings in order. */
  [Symbol.iterator](): Iterator<SchemaValidationError> {
    return this.errors[Symbol.iterator]();
  }

  /** The messages joined with `"; "`. */
  toString(): string {
    return this.errors.map((e) => e.message).join("; ");
  }
}

/**
 * A validated, immutable collection of {@link OperatorSchema}s and the {@link Limit}s of their
 * world. {@link SchemaSet.create} is the only way to obtain one, so holding a `SchemaSet` certifies
 * bindable effect variables, unique name/arity signatures, no unused parameters, no unbindable
 * parameters, and well-formed limits.
 */
export class SchemaSet {
  /** Every registered schema, in registration order. */
  readonly schemas: ReadonlyArray<OperatorSchema>;
  /** The limits the model states, in registration order. */
  readonly limits: ReadonlyArray<Limit>;
  private readonly bySignature: ReadonlyMap<string, OperatorSchema>;

  private constructor(
    schemas: ReadonlyArray<OperatorSchema>,
    limits: ReadonlyArray<Limit>,
    bySignature: ReadonlyMap<string, OperatorSchema>,
  ) {
    this.schemas = schemas;
    this.limits = limits;
    this.bySignature = bySignature;
    Object.freeze(this);
  }

  /**
   * Collects **every** violation of the four rules before returning, never failing fast. Per
   * schema, in order: unbound effect variable, unused parameter, unbindable parameter; then
   * duplicate signatures across the whole collection; then each limit by itself, in order. Empty
   * input is valid.
   *
   * `limits` is what the model states about its own world. Every planning call with the set uses
   * them, and none checks them against the schemas (see {@link Limit}).
   */
  static create(
    schemas: Iterable<OperatorSchema>,
    limits: Iterable<Limit> = [],
  ): Result<SchemaSet, SchemaValidationErrors> {
    const held = Object.freeze([...schemas]);
    const heldLimits = Object.freeze([...limits]);
    const errors: SchemaValidationError[] = [];

    for (const schema of held) {
      validateUnboundEffectVariables(schema, errors);
      validateUnusedParameters(schema, errors);
      validateUnbindableParameters(schema, errors);
    }
    validateDuplicateSignatures(held, errors);
    for (const limit of heldLimits) validateLimit(limit, errors);

    if (errors.length > 0) return err(makeErrors(errors));

    const bySignature = new Map<string, OperatorSchema>();
    for (const schema of held) bySignature.set(signatureOf(schema), schema);
    return ok(new SchemaSet(held, heldLimits, bySignature));
  }

  /**
   * Structural equality: the schemas and the limits pairwise equal, in order. As for a single
   * {@link OperatorSchema}, a difference in cost alone does not count.
   */
  equals(other: SchemaSet): boolean {
    return (
      this === other ||
      (this.schemas.length === other.schemas.length &&
        this.schemas.every((schema, i) => schema.equals(other.schemas[i])) &&
        this.limits.length === other.limits.length &&
        this.limits.every((limit, i) => limit.equals(other.limits[i])))
    );
  }

  /**
   * Looks up a schema by registration signature; same-name schemas of different arity (parameter
   * count) are distinct. `undefined` when none was registered.
   */
  get(name: string, arity: number): OperatorSchema | undefined {
    return this.bySignature.get(`${name}/${arity}`);
  }
}

function signatureOf(schema: OperatorSchema): string {
  return `${schema.name}/${schema.parameters.length}`;
}

function variablesOf(facts: Iterable<Fact>): Map<string, Variable> {
  const found = new Map<string, Variable>();
  for (const fact of facts) {
    for (const term of fact.args) if (isVariable(term)) found.set(keyOf(term), term);
  }
  return found;
}

function validateUnboundEffectVariables(
  schema: OperatorSchema,
  errors: SchemaValidationError[],
): void {
  const bound = variablesOf(schema.preconditions);
  for (const p of schema.parameters) bound.set(keyOf(p), p);

  const reported = new Set<string>();
  for (const fact of [...schema.addList, ...schema.deleteList]) {
    for (const term of fact.args) {
      if (!isVariable(term)) continue;
      const key = keyOf(term);
      if (bound.has(key) || reported.has(key)) continue;
      reported.add(key);
      errors.push(
        makeError(
          schema.name,
          "unboundEffectVariable",
          term.toString(),
          `Schema '${schema.name}': effect variable '${term}' appears in no parameter or ` +
            "precondition; add it to the parameters or constrain it in a precondition.",
        ),
      );
    }
  }
}

function validateUnusedParameters(schema: OperatorSchema, errors: SchemaValidationError[]): void {
  const used = variablesOf([...schema.preconditions, ...schema.addList, ...schema.deleteList]);
  for (const parameter of schema.parameters) {
    if (used.has(keyOf(parameter))) continue;
    errors.push(
      makeError(
        schema.name,
        "unusedParameter",
        parameter.toString(),
        `Schema '${schema.name}': parameter '${parameter}' appears in no precondition or ` +
          "effect; remove the parameter or use it — it can only ever reach a plan step unbound.",
      ),
    );
  }
}

// Regression binds a parameter only by unifying a precondition against the initial state or an
// add-list fact against an open goal condition; delete-list variables never bind (ADR-0005).
function validateUnbindableParameters(
  schema: OperatorSchema,
  errors: SchemaValidationError[],
): void {
  const bindable = variablesOf([...schema.preconditions, ...schema.addList]);
  for (const parameter of schema.parameters) {
    if (bindable.has(keyOf(parameter))) continue;
    errors.push(
      makeError(
        schema.name,
        "unbindableParameter",
        parameter.toString(),
        `Schema '${schema.name}': parameter '${parameter}' appears in no precondition and no ` +
          "add effect; nothing can bind it — add it to a precondition, move it into an add " +
          "effect, or drop the parameter.",
      ),
    );
  }
}

function validateDuplicateSignatures(
  schemas: ReadonlyArray<OperatorSchema>,
  errors: SchemaValidationError[],
): void {
  const seen = new Set<string>();
  for (const schema of schemas) {
    const signature = signatureOf(schema);
    if (!seen.has(signature)) {
      seen.add(signature);
      continue;
    }
    errors.push(
      makeError(
        schema.name,
        "duplicateSchemaSignature",
        signature,
        `Schema '${schema.name}': signature '${signature}' is already registered by another ` +
          "schema; plan steps are identified by name/arity, so rename one or change its " +
          "parameters.",
      ),
    );
  }
}

function uses(pattern: Fact, variable: Variable): boolean {
  return pattern.args.some((term) => isVariable(term) && term.equals(variable));
}

// A limit's findings: its count, its patterns, then each key variable and each other variable once,
// in the order the limit gives them.
function validateLimit(limit: Limit, errors: SchemaValidationError[]): void {
  const report = (kind: SchemaValidationErrorKind, symbol: string, problem: string): void => {
    errors.push(makeError(String(limit), kind, symbol, `Limit '${limit}': ${problem}`));
  };

  if (!Number.isInteger(limit.count) || limit.count < 1 || limit.count > Limit.MAX_COUNT) {
    report(
      "limitCountOutOfRange",
      String(limit.count),
      `a limit allows from 1 to ${Limit.MAX_COUNT} facts; give a count in that range.`,
    );
  }
  if (limit.patterns.length === 0) {
    report(
      "limitWithoutPattern",
      String(limit),
      "it has no pattern, so it counts no fact; add the facts it speaks of.",
    );
    return;
  }

  for (const variable of limit.key) {
    const pattern = limit.patterns.find((p) => !uses(p, variable));
    if (pattern === undefined) continue;
    report(
      "limitKeyNotInPattern",
      String(variable),
      `key variable '${variable}' is not in pattern '${pattern}', so that pattern's facts have ` +
        "no key; add it to the pattern or take it out of the key.",
    );
  }

  const seen = new Set(limit.key.map(keyOf));
  for (const term of limit.patterns.flatMap((pattern) => pattern.args)) {
    if (!isVariable(term) || seen.has(keyOf(term))) continue;
    seen.add(keyOf(term));
    if (limit.patterns.filter((p) => uses(p, term)).length > 1) {
      report(
        "limitVariableShared",
        String(term),
        `variable '${term}' is in two patterns but not in the key, so all its values count ` +
          `together; write 'per ${term}' to count each value apart, or use two names.`,
      );
    }
  }
}

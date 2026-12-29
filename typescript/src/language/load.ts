import { State } from "../fact_store/state.ts";
import type { Limit } from "../planner/limit.ts";
import {
  SchemaSet,
  type SchemaValidationError,
  type SchemaValidationErrorKind,
} from "../planner/schema_set.ts";
import { err, ok, type Result } from "../unification/result.ts";
import { Document, type DocumentError, goalNamingViolations, NamedGoal } from "./document.ts";
import { LoadError, type LoadErrorKind, type LoadErrors, loadError, loadErrors } from "./error.ts";
import {
  type GoalClause,
  type LimitClause,
  type OperatorClause,
  type ParsedText,
  parse,
} from "./parser.ts";

/**
 * Loads `text` into a {@link Document}: a pure computation with no IO that never throws, for any
 * string at all.
 *
 * Loading runs in two phases (`docs/designs/language.md`, "Loading"). The syntax phase lexes and
 * parses the whole text and stops at the first error. Only if it succeeds does the semantic phase
 * run: it checks the goal-naming rule and registers each operator schema and each limit,
 * collecting every error. If neither phase finds an error, the facts become the document's initial
 * state, the schemas and limits are registered together into its schema set, each in clause order,
 * and the goals keep their written order.
 *
 * The failure is a {@link LoadErrors} holding the single first syntax error, or every semantic
 * error sorted by line, column, and kind name with exact duplicates removed. Each error's column
 * counts Unicode code points, so a character outside the Basic Multilingual Plane is one column.
 *
 * @example
 * ```ts
 * const loaded = language.load("axeAvailable.\noperator GetAxe needs axeAvailable adds hasAxe.\n?- hasAxe.");
 * if (loaded.ok) {
 *   const { state, schemas, goals } = loaded.value;
 *   planner.plan(state, schemas, goals[0].goal);
 * } else {
 *   for (const error of loaded.error) console.log(`${error.line}:${error.column} ${error.kind}`);
 * }
 * ```
 */
export function load(text: string): Result<Document, LoadErrors> {
  const parsed = parse(text);
  if (parsed instanceof LoadError) return err(loadErrors("syntax", [parsed]));
  return semanticPhase(parsed);
}

function semanticPhase(parsed: ParsedText): Result<Document, LoadErrors> {
  const errors = goalNamingErrors(parsed.goals);
  for (const limit of parsed.limits) errors.push(...limitErrors(limit));
  for (const operator of parsed.operators) errors.push(...registrationErrors(operator));
  errors.push(...duplicateSignatureErrors(parsed.operators));
  const goals: NamedGoal[] = [];
  for (const { name, goal, line, column } of parsed.goals) {
    if (!goal.ok) {
      errors.push(loadError(goal.error.kind, line, column, goal.error.message));
    } else if (name === undefined) {
      goals.push(NamedGoal.anonymous(goal.value));
    } else {
      const named = NamedGoal.named(name, goal.value);
      // A name the parser read is an identifier, so this error is never seen, only never thrown.
      if (named.ok) goals.push(named.value);
      else errors.push(loadError("unexpectedToken", line, column, named.error.message));
    }
  }
  if (errors.length > 0) return err(loadErrors("semantic", sortAndDeduplicate(errors)));

  // Each schema and limit registered alone and no signature repeated, so registering them
  // together succeeds; its errors are still mapped rather than thrown, so loading cannot throw.
  const limits: Limit[] = parsed.limits.map((clause) => clause.limit);
  const schemas = SchemaSet.create(
    parsed.operators.map((operator) => operator.schema),
    limits,
  );
  if (!schemas.ok) {
    const failures = schemas.error.errors.map((failure) =>
      registrationFailure(
        failure,
        parsed.operators.find((operator) => operator.schema.name === failure.schemaName),
      ),
    );
    return err(loadErrors("semantic", sortAndDeduplicate(failures)));
  }

  const document = Document.create(State.fromFacts(parsed.facts), schemas.value, goals);
  if (!document.ok) {
    return err(loadErrors("semantic", [goalNamingError(document.error, parsed.goals)]));
  }
  return ok(document.value);
}

/** Sorts by line, then column, then kind name (ordinal), and removes exact duplicates. */
function sortAndDeduplicate(errors: ReadonlyArray<LoadError>): LoadError[] {
  const sorted = [...errors].sort(
    (a, b) =>
      a.line - b.line || a.column - b.column || (a.kind < b.kind ? -1 : a.kind > b.kind ? 1 : 0),
  );
  return sorted.filter(
    (error, i) =>
      i === 0 ||
      error.kind !== sorted[i - 1].kind ||
      error.line !== sorted[i - 1].line ||
      error.column !== sorted[i - 1].column,
  );
}

/**
 * `unnamedGoal` at each anonymous goal's `?-` and `duplicateGoalName` at each repeated name, when
 * the text has two or more goals.
 */
function goalNamingErrors(goals: ReadonlyArray<GoalClause>): LoadError[] {
  return goalNamingViolations(goals.map((goal) => goal.name)).map((violation) =>
    goalNamingError(violation, goals),
  );
}

function goalNamingError(violation: DocumentError, goals: ReadonlyArray<GoalClause>): LoadError {
  const clause = goals[violation.index];
  const message =
    violation.kind === "unnamedGoal"
      ? "a text with two or more goals must name every goal"
      : `the goal name '${violation.name}' is already used by an earlier goal`;
  return loadError(violation.kind, clause?.line ?? 1, clause?.column ?? 1, message);
}

/**
 * Registers `operator`'s schema **alone**, so each per-schema error belongs to this clause
 * unambiguously, and positions every error at the clause's name.
 */
function registrationErrors(operator: OperatorClause): LoadError[] {
  const registered = SchemaSet.create([operator.schema]);
  if (registered.ok) return [];
  return registered.error.errors.map((failure) => registrationFailure(failure, operator));
}

/** Registers `limit` alone, for the same reason, and positions every error at the word `limit`. */
function limitErrors(clause: LimitClause): LoadError[] {
  const registered = SchemaSet.create([], [clause.limit]);
  if (registered.ok) return [];
  return registered.error.errors.map((failure) => registrationFailure(failure, clause));
}

/** A registration finding as a load error at the position of its clause. */
function registrationFailure(
  failure: SchemaValidationError,
  at: { readonly line: number; readonly column: number } | undefined,
): LoadError {
  return loadError(registrationKind(failure.kind), at?.line ?? 1, at?.column ?? 1, failure.message);
}

/** The load kind of a registration finding. */
function registrationKind(kind: SchemaValidationErrorKind): LoadErrorKind {
  switch (kind) {
    case "unboundEffectVariable":
    case "duplicateSchemaSignature":
    case "unusedParameter":
    case "unbindableParameter":
    case "unboundNumericVariable":
    case "limitKeyNotInPattern":
    case "limitVariableShared":
      return kind;
    // The syntax phase lets neither through. They are still mapped, so loading cannot throw.
    case "limitCountOutOfRange":
    case "limitWithoutPattern":
      return "invalidLimit";
  }
}

/**
 * One `duplicateSchemaSignature` at the name of each operator clause after the first with the
 * same name and parameter count. Computed here, not by registration, so each error has one clause
 * to point at.
 */
function duplicateSignatureErrors(operators: ReadonlyArray<OperatorClause>): LoadError[] {
  const seen = new Set<string>();
  const errors: LoadError[] = [];
  for (const operator of operators) {
    const { name, parameters } = operator.schema;
    const signature = JSON.stringify([name, parameters.length]);
    if (!seen.has(signature)) {
      seen.add(signature);
      continue;
    }
    const plural = parameters.length === 1 ? "" : "s";
    errors.push(
      loadError(
        "duplicateSchemaSignature",
        operator.line,
        operator.column,
        `an earlier operator already has the name '${name}' and ${parameters.length} parameter${plural}`,
      ),
    );
  }
  return errors;
}

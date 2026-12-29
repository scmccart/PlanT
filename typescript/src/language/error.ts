/**
 * The kind of a load error: the fixed list of `docs/designs/language.md`, "Error kinds", spelled
 * exactly as there. Closed by design (ADR-0011): every implementation reports the same kinds, so
 * adding one is a design change, not an incremental extension.
 *
 * The first nineteen are syntax-phase kinds; `unnamedGoal`, `duplicateGoalName`,
 * `unboundEffectVariable`, `duplicateSchemaSignature`, `unusedParameter`, `unbindableParameter`,
 * `unboundNumericVariable`, `limitKeyNotInPattern`, and `limitVariableShared` are semantic-phase
 * kinds.
 */
export type LoadErrorKind =
  | "unexpectedCharacter"
  | "unexpectedToken"
  | "unexpectedEndOfText"
  | "unterminatedString"
  | "invalidEscape"
  | "blankString"
  | "malformedNumber"
  | "integerOutOfRange"
  | "numberOutOfRange"
  | "reservedWord"
  | "rulesNotSupported"
  | "nestedTerm"
  | "emptyArguments"
  | "nonGroundFact"
  | "parameterNotVariable"
  | "duplicateSection"
  | "invalidCost"
  | "invalidLimit"
  | "expressionNotAllowed"
  | "unnamedGoal"
  | "duplicateGoalName"
  | "unboundEffectVariable"
  | "duplicateSchemaSignature"
  | "unusedParameter"
  | "unbindableParameter"
  | "unboundNumericVariable"
  | "limitKeyNotInPattern"
  | "limitVariableShared";

/**
 * Which loading phase reports an error, and so which error policy applies: the `syntax` phase
 * stops at the first error, and the `semantic` phase collects every error.
 */
export type LoadPhase = "syntax" | "semantic";

const SEMANTIC_KINDS: ReadonlySet<LoadErrorKind> = new Set<LoadErrorKind>([
  "unnamedGoal",
  "duplicateGoalName",
  "unboundEffectVariable",
  "duplicateSchemaSignature",
  "unusedParameter",
  "unbindableParameter",
  "unboundNumericVariable",
  "limitKeyNotInPattern",
  "limitVariableShared",
]);

function phaseOf(kind: LoadErrorKind): LoadPhase {
  return SEMANTIC_KINDS.has(kind) ? "semantic" : "syntax";
}

let makeLoadError: (
  kind: LoadErrorKind,
  line: number,
  column: number,
  message: string,
) => LoadError;
let makeLoadErrors: (phase: LoadPhase, errors: ReadonlyArray<LoadError>) => LoadErrors;

/**
 * Builds a load error. Only the loader reports load errors.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export function loadError(
  kind: LoadErrorKind,
  line: number,
  column: number,
  message: string,
): LoadError {
  return makeLoadError(kind, line, column, message);
}

/**
 * Builds the failure value of one load: a single syntax error, or a non-empty, sorted,
 * de-duplicated list of semantic errors.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export function loadErrors(phase: LoadPhase, errors: ReadonlyArray<LoadError>): LoadErrors {
  return makeLoadErrors(phase, errors);
}

/**
 * One load error: its kind, its 1-based position, and a human-readable message. The kind and
 * position are the contract every implementation shares; the message wording is not, and may
 * change. A value to inspect, so it deliberately does not extend `Error`.
 */
export class LoadError {
  /** Which rule the text broke. */
  readonly kind: LoadErrorKind;
  /** The phase that reports {@link LoadError.kind}. */
  readonly phase: LoadPhase;
  /** The 1-based line. A line feed (U+000A) ends a line; nothing else does. */
  readonly line: number;
  /**
   * The 1-based column, counted in Unicode code points (not UTF-16 code units): a character
   * outside the Basic Multilingual Plane is one column, and so is a carriage return or a tab.
   */
  readonly column: number;
  /** A human-readable description. Its wording is not part of the contract. */
  readonly message: string;

  /** Not callable outside this module; only the loader reports load errors. */
  private constructor(kind: LoadErrorKind, line: number, column: number, message: string) {
    this.kind = kind;
    this.phase = phaseOf(kind);
    this.line = line;
    this.column = column;
    this.message = message;
    Object.freeze(this);
  }

  static {
    makeLoadError = (
      kind: LoadErrorKind,
      line: number,
      column: number,
      message: string,
    ): LoadError => new LoadError(kind, line, column, message);
  }

  /** `kind at line:column: message`. */
  toString(): string {
    return `${this.kind} at ${this.line}:${this.column}: ${this.message}`;
  }
}

/**
 * The failure side of `load`: every error one load reported, all from one phase, never empty. A
 * syntax failure holds exactly one error, the first in the text. A semantic failure holds every
 * semantic error, sorted by line, then column, then kind name, with exact duplicates (the same
 * kind at the same position) removed.
 */
export class LoadErrors implements Iterable<LoadError> {
  /** The phase that failed. */
  readonly phase: LoadPhase;
  /** The errors, in reporting order; never empty. */
  readonly errors: ReadonlyArray<LoadError>;

  /** Not callable outside this module; only the loader reports load errors. */
  private constructor(phase: LoadPhase, errors: ReadonlyArray<LoadError>) {
    this.phase = phase;
    this.errors = errors;
    Object.freeze(this);
  }

  static {
    makeLoadErrors = (phase: LoadPhase, errors: ReadonlyArray<LoadError>): LoadErrors => {
      if (errors.length === 0) {
        throw new Error("Planner bug: LoadErrors must not be constructed empty");
      }
      return new LoadErrors(phase, Object.freeze([...errors]));
    };
  }

  /** Iterates the errors in reporting order. */
  [Symbol.iterator](): Iterator<LoadError> {
    return this.errors[Symbol.iterator]();
  }

  /** `syntax error: …` or `semantic errors: …; …`. */
  toString(): string {
    const noun = this.errors.length === 1 ? "error" : "errors";
    return `${this.phase} ${noun}: ${this.errors.map(String).join("; ")}`;
  }
}

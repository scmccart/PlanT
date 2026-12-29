import type { State } from "../fact_store/state.ts";
import type { Goal } from "../planner/goal.ts";
import type { ActionCost } from "../planner/schema.ts";
import type { SchemaSet } from "../planner/schema_set.ts";
import { err, ok, type Result } from "../unification/result.ts";
import { isBlank, TermError } from "../unification/term.ts";

/** A goal with an optional name, as a {@link Document} lists it. */
export class NamedGoal {
  /** The goal's name, or `undefined` for an anonymous goal; never empty or whitespace-only. */
  readonly name: string | undefined;
  /** The goal itself. */
  readonly goal: Goal;

  /** Not callable outside this module; use {@link NamedGoal.anonymous} or {@link NamedGoal.named}. */
  private constructor(name: string | undefined, goal: Goal) {
    this.name = name;
    this.goal = goal;
    Object.freeze(this);
  }

  /** An unnamed goal. A document may hold one only when it holds no other goal. */
  static anonymous(goal: Goal): NamedGoal {
    return new NamedGoal(undefined, goal);
  }

  /** A goal named `name`; rejects an empty or whitespace-only name, as every symbol does. */
  static named(name: string, goal: Goal): Result<NamedGoal, TermError> {
    if (isBlank(name)) return err(TermError.emptySymbol(name));
    return ok(new NamedGoal(name, goal));
  }

  /** Structural equality: the same name (or both anonymous) and equal goals. */
  equals(other: NamedGoal): boolean {
    return this.name === other.name && this.goal.equals(other.goal);
  }
}

/** The two ways a list of goals can break the goal-naming rule. */
export type DocumentErrorKind = "unnamedGoal" | "duplicateGoalName";

let makeDocumentError: (
  kind: DocumentErrorKind,
  index: number,
  name: string | undefined,
) => DocumentError;

/**
 * Why {@link Document.create} rejected a list of goals: the goal-naming rule says that with two or
 * more goals, every goal is named and the names are distinct. A value to inspect, so it does not
 * extend `Error`.
 */
export class DocumentError {
  /** Which half of the rule was broken. */
  readonly kind: DocumentErrorKind;
  /** The offending goal's 0-based index in the document's goal list. */
  readonly index: number;
  /** The repeated name; present only when {@link DocumentError.kind} is `duplicateGoalName`. */
  readonly name: string | undefined;
  /** A human-readable message naming the goal and the rule. */
  readonly message: string;

  /** Not callable outside this module; only the goal-naming check reports violations. */
  private constructor(kind: DocumentErrorKind, index: number, name: string | undefined) {
    this.kind = kind;
    this.index = index;
    this.name = name;
    this.message =
      kind === "unnamedGoal"
        ? `goal ${index} is unnamed, but a document with two or more goals must name every goal`
        : `goal ${index} repeats the name '${name}' of an earlier goal; goal names must be distinct`;
    Object.freeze(this);
  }

  static {
    makeDocumentError = (
      kind: DocumentErrorKind,
      index: number,
      name: string | undefined,
    ): DocumentError => new DocumentError(kind, index, name);
  }

  /** The message. */
  toString(): string {
    return this.message;
  }
}

/**
 * Every goal-naming violation in `names` (each goal's name, in document order), in that order.
 * One function serves both the document constructor and the loader's semantic phase, so the two
 * can never disagree about the rule.
 *
 * @internal Not re-exported from the package barrel; for use inside the language layer only.
 */
export function goalNamingViolations(names: ReadonlyArray<string | undefined>): DocumentError[] {
  if (names.length < 2) return [];
  const seen = new Set<string>();
  const violations: DocumentError[] = [];
  names.forEach((name, index) => {
    if (name === undefined) {
      violations.push(makeDocumentError("unnamedGoal", index, undefined));
    } else if (seen.has(name)) {
      violations.push(makeDocumentError("duplicateGoalName", index, name));
    } else {
      seen.add(name);
    }
  });
  return violations;
}

/**
 * A planning domain and problem: the initial state, the validated operator schemas, and the goals
 * in order, each with an optional name. It is what `load` returns and what `write` takes, and it
 * holds exactly what the planner's `plan` takes: pass `state`, `schemas`, and one goal's `goal`.
 *
 * Construction enforces the goal-naming rule, so a document that breaks it cannot exist and the
 * writer never re-checks it. A host may build one from values through {@link Document.create} as
 * well as load one.
 */
export class Document {
  /** The initial state: the text's facts. */
  readonly state: State;
  /** The validated operator schemas and limits, each in clause order. */
  readonly schemas: SchemaSet;
  /** The goals, in clause order. */
  readonly goals: ReadonlyArray<NamedGoal>;

  /** Not callable outside this module; use {@link Document.create}. */
  private constructor(state: State, schemas: SchemaSet, goals: ReadonlyArray<NamedGoal>) {
    this.state = state;
    this.schemas = schemas;
    this.goals = goals;
    Object.freeze(this);
  }

  /**
   * Builds a document from its initial state, its schema set, and its goals in order (none by
   * default). Copies `goals`. Fails with the first goal-naming violation, in goal order, when
   * there are two or more goals and one is unnamed or repeats an earlier goal's name.
   */
  static create(
    state: State,
    schemas: SchemaSet,
    goals: Iterable<NamedGoal> = [],
  ): Result<Document, DocumentError> {
    const held = Object.freeze([...goals]);
    const [violation] = goalNamingViolations(held.map((goal) => goal.name));
    if (violation !== undefined) return err(violation);
    return ok(new Document(state, schemas, held));
  }

  /**
   * Structural equality: equal states, limits pairwise equal in order, operator schemas pairwise
   * equal in order **with equal costs**, and goals pairwise equal in order with equal names. `OperatorSchema.equals` ignores
   * the cost, so this compares it too: two static costs are equal when their values are, and a
   * host-computed cost is equal only to the same function.
   */
  equals(other: Document): boolean {
    if (this === other) return true;
    const mine = this.schemas.schemas;
    const theirs = other.schemas.schemas;
    return (
      this.state.equals(other.state) &&
      this.schemas.limits.length === other.schemas.limits.length &&
      this.schemas.limits.every((limit, i) => limit.equals(other.schemas.limits[i])) &&
      mine.length === theirs.length &&
      mine.every(
        (schema, i) => schema.equals(theirs[i]) && sameCost(schema.cost, theirs[i].cost),
      ) &&
      this.goals.length === other.goals.length &&
      this.goals.every((goal, i) => goal.equals(other.goals[i]))
    );
  }
}

function sameCost(a: ActionCost, b: ActionCost): boolean {
  if (a.kind === "static") return b.kind === "static" && a.cost.equals(b.cost);
  return b.kind === "computed" && a.evaluate === b.evaluate;
}

import type { Limit } from "../planner/limit.ts";
import { type Comparison, type Effect, Expression, type Operand } from "../planner/numbers.ts";
import type { OperatorSchema } from "../planner/schema.ts";
import { compareCanonical, Fact, type GroundFact } from "../unification/fact.ts";
import { renderDouble } from "../unification/render.ts";
import { err, ok, type Result } from "../unification/result.ts";
import { type Constant, isVariable, type Term, type Variable } from "../unification/term.ts";
import type { Document, NamedGoal } from "./document.ts";
import { isReservedWord } from "./lexer.ts";

/**
 * The kind of a write failure: what the document holds that the language cannot express. Closed
 * by design, like the load error kinds: the list is a contract every implementation shares.
 *
 * - `unwritableName`: a functor, operator name, or goal name that is not an identifier or is a
 *   reserved word.
 * - `unwritableVariable`: a variable whose name is not an identifier or is a reserved word, or
 *   that carries a standardize-apart generation.
 * - `unwritableCost`: an operator whose cost is computed by the host.
 *
 * Every string constant has a written form, so there is no kind for one.
 */
export type WriteErrorKind = "unwritableName" | "unwritableVariable" | "unwritableCost";

let makeWriteError: (kind: WriteErrorKind, message: string) => WriteError;

/**
 * The failure side of `write`: the first thing, in writing order, that the language cannot
 * express. A value to inspect, so it does not extend `Error`.
 */
export class WriteError {
  /** What kind of thing could not be written. */
  readonly kind: WriteErrorKind;
  /** A human-readable description naming the unwritable item. Its wording is not part of the contract. */
  readonly message: string;

  /** Not callable outside this module; only the writer reports write failures. */
  private constructor(kind: WriteErrorKind, message: string) {
    this.kind = kind;
    this.message = message;
    Object.freeze(this);
  }

  static {
    makeWriteError = (kind: WriteErrorKind, message: string): WriteError =>
      new WriteError(kind, message);
  }

  /** `kind: message`. */
  toString(): string {
    return `${this.kind}: ${this.message}`;
  }
}

/**
 * Writes `document` as canonical text: a pure computation that never throws.
 *
 * The facts come first, in the planner design's canonical condition order, then the limits and
 * then the operators in schema-set order, then the goals in document order, the four groups
 * separated by one blank line (`docs/designs/language.md`, "Canonical layout"). A non-empty text ends with one line feed;
 * the empty document writes the empty text. Loading the text gives a document equal to
 * `document`, with the same static costs, and writing that document again gives the same text.
 *
 * The failure is the first {@link WriteError} in writing order (the facts in canonical order, then
 * each limit's key and patterns, then each operator's name, parameters, cost, `needs`, `adds`, and `drops`, then each goal's name and
 * conditions): a name or variable that is not an identifier or is a reserved word, a variable
 * with a standardize-apart generation, or a host-computed cost.
 *
 * Strings are written bare when they are identifiers and not reserved words, and quoted
 * otherwise, so the written form, unlike a fact's `toString()`, reads back as the same value. In a
 * quoted string a quote is written `\"`, a backslash `\\`, and a line feed `\n`; every other code
 * point is written as itself, so every string closes on the line it opens on.
 */
export function write(document: Document): Result<string, WriteError> {
  const groups: string[] = [];

  let facts = "";
  for (const fact of [...document.state.facts()].sort(compareCanonical)) {
    const written = groundFact(fact);
    if (written instanceof WriteError) return err(written);
    facts += `${written}.\n`;
  }
  if (facts !== "") groups.push(facts);

  let limits = "";
  for (const held of document.schemas.limits) {
    const written = limit(held);
    if (written instanceof WriteError) return err(written);
    limits += written;
  }
  if (limits !== "") groups.push(limits);

  const operators: string[] = [];
  for (const schema of document.schemas.schemas) {
    const written = operator(schema);
    if (written instanceof WriteError) return err(written);
    operators.push(written);
  }
  if (operators.length > 0) groups.push(operators.join("\n"));

  let goals = "";
  for (const named of document.goals) {
    const written = goal(named);
    if (written instanceof WriteError) return err(written);
    goals += written;
  }
  if (goals !== "") groups.push(goals);

  return ok(groups.join("\n"));
}

function groundFact(fact: GroundFact): string | WriteError {
  const functor = name(fact.functor, "functor");
  if (functor instanceof WriteError) return functor;
  if (fact.args.length === 0) return functor;
  const args = list(fact.args, constant);
  if (args instanceof WriteError) return args;
  return `${functor}(${args})`;
}

function limit(held: Limit): string | WriteError {
  let text = `limit ${held.count}`;
  if (held.key.length > 0) {
    const key = list(held.key, variable);
    if (key instanceof WriteError) return key;
    text += ` per ${key}`;
  }
  const patterns = list(held.patterns, term);
  if (patterns instanceof WriteError) return patterns;
  return `${text} ${patterns}.\n`;
}

function operator(schema: OperatorSchema): string | WriteError {
  const head = name(schema.name, "operator name");
  if (head instanceof WriteError) return head;
  let text = `operator ${head}`;
  if (schema.parameters.length > 0) {
    const parameters = list(schema.parameters, variable);
    if (parameters instanceof WriteError) return parameters;
    text += `(${parameters})`;
  }
  if (schema.cost.kind === "computed") {
    return makeWriteError(
      "unwritableCost",
      `the operator '${schema.name}' has a cost computed by the host, which the language ` +
        "cannot express",
    );
  }
  if (schema.cost.cost.value !== 1) text += ` cost ${schema.cost.cost}`;
  const sections: ReadonlyArray<[string, () => string | WriteError]> = [
    ["needs", (): string | WriteError => conditions(schema.preconditions, schema.comparisons)],
    ["adds", (): string | WriteError => list(schema.addList, effect)],
    ["drops", (): string | WriteError => list(schema.deleteList, term)],
  ];
  for (const [word, section] of sections) {
    const written = section();
    if (written instanceof WriteError) return written;
    if (written !== "") text += `\n    ${word} ${written}`;
  }
  return `${text}.\n`;
}

/** The terms, then the comparisons. */
function conditions(
  terms: ReadonlyArray<Fact>,
  comparisons: ReadonlyArray<Comparison>,
): string | WriteError {
  return list<Fact | Comparison>([...terms, ...comparisons], (item) =>
    item instanceof Fact ? term(item) : comparison(item),
  );
}

function comparison(held: Comparison): string | WriteError {
  const left = expression(held.left);
  if (left instanceof WriteError) return left;
  const right = expression(held.right);
  if (right instanceof WriteError) return right;
  return `${left} ${held.relation} ${right}`;
}

function expression(held: Expression): string | WriteError {
  let text = operand(held.first);
  for (const next of held.rest) {
    if (text instanceof WriteError) return text;
    const written = operand(next.operand);
    if (written instanceof WriteError) return written;
    text = `${text} ${next.sign} ${written}`;
  }
  return text;
}

function operand(held: Operand): string | WriteError {
  return isVariable(held) ? variable(held) : constant(held);
}

function effect(held: Effect): string | WriteError {
  if (held instanceof Fact) return term(held);
  const functor = name(held.functor, "functor");
  if (functor instanceof WriteError) return functor;
  const args = list(held.args, (arg) =>
    arg instanceof Expression ? expression(arg) : argument(arg),
  );
  if (args instanceof WriteError) return args;
  return `${functor}(${args})`;
}

function goal(named: NamedGoal): string | WriteError {
  let text = "";
  if (named.name !== undefined) {
    const written = name(named.name, "goal name");
    if (written instanceof WriteError) return written;
    text = `${written} `;
  }
  const written = conditions(named.goal.conditions, named.goal.comparisons);
  if (written instanceof WriteError) return written;
  return `${text}?- ${written}.\n`;
}

/** The items written and separated by a comma and one space, or the first failure. */
function list<T>(
  items: ReadonlyArray<T>,
  writeItem: (item: T) => string | WriteError,
): string | WriteError {
  const written: string[] = [];
  for (const item of items) {
    const text = writeItem(item);
    if (text instanceof WriteError) return text;
    written.push(text);
  }
  return written.join(", ");
}

/** A term in a section or a goal: its functor, then its arguments, if any. */
function term(fact: Fact): string | WriteError {
  const functor = name(fact.functor, "functor");
  if (functor instanceof WriteError) return functor;
  if (fact.args.length === 0) return functor;
  const args = list(fact.args, argument);
  if (args instanceof WriteError) return args;
  return `${functor}(${args})`;
}

function argument(arg: Term): string | WriteError {
  return isVariable(arg) ? variable(arg) : constant(arg);
}

function name(text: string, role: string): string | WriteError {
  if (!isIdentifier(text)) {
    return makeWriteError(
      "unwritableName",
      `the ${role} ${JSON.stringify(text)} is not an identifier, so it has no written form`,
    );
  }
  if (isReservedWord(text)) {
    return makeWriteError(
      "unwritableName",
      `the ${role} '${text}' is a reserved word, so it has no written form`,
    );
  }
  return text;
}

function variable(v: Variable): string | WriteError {
  if (v.generation !== 0) {
    return makeWriteError(
      "unwritableVariable",
      `the variable '${v}' carries a standardize-apart generation, which '?${v.name}' cannot ` +
        "express",
    );
  }
  if (!isIdentifier(v.name) || isReservedWord(v.name)) {
    return makeWriteError(
      "unwritableVariable",
      `the variable name ${JSON.stringify(v.name)} is not an identifier or is a reserved word, ` +
        "so it has no written form",
    );
  }
  return `?${v.name}`;
}

/**
 * Every constant has a written form: a string is quoted when it must be, with a line feed written
 * as `\n`, and a double keeps a `.` or an `E` so it reads back as a double.
 */
function constant(c: Constant): string | WriteError {
  switch (c.kind) {
    case "string":
      if (isIdentifier(c.value) && !isReservedWord(c.value)) return c.value;
      return `"${c.value.replace(/["\\\n]/g, (ch) => (ch === "\n" ? "\\n" : `\\${ch}`))}"`;
    case "long":
      return c.value.toString();
    case "double": {
      // `DoubleConstant` has already normalized `-0` to `0`, which renders `0` here.
      const rendered = renderDouble(c.value);
      return rendered.includes(".") || rendered.includes("E") ? rendered : `${rendered}.0`;
    }
    case "bool":
      return c.value ? "true" : "false";
  }
}

/** An ASCII letter followed by ASCII letters, ASCII digits, or `_`. */
function isIdentifier(text: string): boolean {
  return /^[A-Za-z][A-Za-z0-9_]*$/.test(text);
}

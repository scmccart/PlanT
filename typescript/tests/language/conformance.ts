// The language conformance runner's machinery, shared by `conformance_test.ts` (one test per case
// under the root-level `fixtures/language/`) and `conformance_hardening_test.ts` (malformed cases
// fail loudly). It follows `fixtures/language/README.md`; the Rust runner is
// `rust/crates/planter-language/tests/conformance.rs`.
//
// A check returns `undefined` on success or a failure message naming the case file. A file the
// runner cannot read or does not understand is a failure, never a skip. The case decoding throws
// a private `Malformed` value inside this module only, and every public function catches it.

import { readdirSync, readFileSync, statSync } from "node:fs";
import { join } from "node:path";
import { State } from "../../src/fact_store/mod.ts";
import {
  Document,
  type LoadErrorKind,
  type LoadPhase,
  load,
  NamedGoal,
  type WriteErrorKind,
  write,
} from "../../src/language/mod.ts";
import {
  ActionCost,
  Comparison,
  Cost,
  Effect,
  Expression,
  Goal,
  Limit,
  type Operand,
  OperatorSchema,
  SchemaSet,
} from "../../src/planner/mod.ts";
import {
  Constant,
  Fact,
  type GroundFact,
  Renaming,
  type Term,
  Variable,
} from "../../src/unification/mod.ts";
import { type Json, parseJson } from "../corpus/model.ts";

// --- The contract's vocabularies, restated here so the cases judge the code ------------------

/** Every load error kind of `docs/designs/language.md`, "Error kinds", with its phase. */
const LOAD_KIND_PHASES: ReadonlyMap<string, LoadPhase> = new Map<LoadErrorKind, LoadPhase>([
  ["unexpectedCharacter", "syntax"],
  ["unexpectedToken", "syntax"],
  ["unexpectedEndOfText", "syntax"],
  ["unterminatedString", "syntax"],
  ["invalidEscape", "syntax"],
  ["blankString", "syntax"],
  ["malformedNumber", "syntax"],
  ["integerOutOfRange", "syntax"],
  ["numberOutOfRange", "syntax"],
  ["reservedWord", "syntax"],
  ["rulesNotSupported", "syntax"],
  ["nestedTerm", "syntax"],
  ["emptyArguments", "syntax"],
  ["nonGroundFact", "syntax"],
  ["parameterNotVariable", "syntax"],
  ["duplicateSection", "syntax"],
  ["invalidCost", "syntax"],
  ["invalidLimit", "syntax"],
  ["expressionNotAllowed", "syntax"],
  ["unnamedGoal", "semantic"],
  ["duplicateGoalName", "semantic"],
  ["unboundEffectVariable", "semantic"],
  ["duplicateSchemaSignature", "semantic"],
  ["unusedParameter", "semantic"],
  ["unbindableParameter", "semantic"],
  ["unboundNumericVariable", "semantic"],
  ["limitKeyNotInPattern", "semantic"],
  ["limitVariableShared", "semantic"],
]);

const WRITE_KINDS: ReadonlySet<string> = new Set<WriteErrorKind>([
  "unwritableName",
  "unwritableVariable",
  "unwritableCost",
]);

// --- Discovery ----------------------------------------------------------------------------

/** A file the runner cannot pair into a case, or cannot read: it fails the run by name. */
export interface Problem {
  readonly file: string;
  readonly detail: string;
}

/** A load case: its name and the paths of its two or three files. */
export interface LoadCaseFiles {
  readonly name: string;
  readonly json: string;
  readonly plant: string;
  readonly canonical: string | undefined;
}

/** A write case: its name and the path of its file. */
export interface WriteCaseFile {
  readonly name: string;
  readonly path: string;
}

/** A directory entry as discovery sees it. */
export interface Entry {
  readonly name: string;
  readonly isDirectory: boolean;
}

/** Everything under a conformance root: the cases, and the files that fail the run. */
export interface Discovery {
  readonly loadCases: ReadonlyArray<LoadCaseFiles>;
  readonly writeCases: ReadonlyArray<WriteCaseFile>;
  readonly problems: ReadonlyArray<Problem>;
}

function ordinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/** Pairs the entries of `load/` into case families; anything else is a problem. */
export function classifyLoadEntries(
  dir: string,
  entries: ReadonlyArray<Entry>,
): { readonly cases: LoadCaseFiles[]; readonly problems: Problem[] } {
  const problems: Problem[] = [];
  const families = new Map<string, { json: boolean; plant: boolean; canonical: boolean }>();
  const family = (name: string): { json: boolean; plant: boolean; canonical: boolean } => {
    let found = families.get(name);
    if (found === undefined) {
      found = { json: false, plant: false, canonical: false };
      families.set(name, found);
    }
    return found;
  };
  for (const entry of [...entries].sort((a, b) => ordinal(a.name, b.name))) {
    const file = entry.name;
    if (entry.isDirectory) {
      problems.push({ file: `load/${file}`, detail: "a directory where only case files belong" });
    } else if (file.endsWith(".canonical.plant")) {
      family(file.slice(0, -".canonical.plant".length)).canonical = true;
    } else if (file.endsWith(".plant")) {
      family(file.slice(0, -".plant".length)).plant = true;
    } else if (file.endsWith(".json")) {
      family(file.slice(0, -".json".length)).json = true;
    } else {
      problems.push({
        file: `load/${file}`,
        detail: "not a .json, .plant, or .canonical.plant file",
      });
    }
  }
  const cases: LoadCaseFiles[] = [];
  for (const [name, { json, plant, canonical }] of [...families].sort((a, b) =>
    ordinal(a[0], b[0]),
  )) {
    if (json && plant) {
      cases.push({
        name,
        json: join(dir, `${name}.json`),
        plant: join(dir, `${name}.plant`),
        canonical: canonical ? join(dir, `${name}.canonical.plant`) : undefined,
      });
    } else if (json) {
      problems.push({
        file: `load/${name}.json`,
        detail: `there is no load/${name}.plant beside it`,
      });
    } else if (plant) {
      problems.push({
        file: `load/${name}.plant`,
        detail: `there is no load/${name}.json beside it`,
      });
    } else {
      problems.push({
        file: `load/${name}.canonical.plant`,
        detail: `there is no load/${name}.json or load/${name}.plant beside it`,
      });
    }
  }
  return { cases, problems };
}

/** The entries of `write/`: each must be a `.json` file. */
export function classifyWriteEntries(
  dir: string,
  entries: ReadonlyArray<Entry>,
): { readonly cases: WriteCaseFile[]; readonly problems: Problem[] } {
  const cases: WriteCaseFile[] = [];
  const problems: Problem[] = [];
  for (const entry of [...entries].sort((a, b) => ordinal(a.name, b.name))) {
    if (!entry.isDirectory && entry.name.endsWith(".json")) {
      cases.push({ name: entry.name.slice(0, -".json".length), path: join(dir, entry.name) });
    } else {
      problems.push({ file: `write/${entry.name}`, detail: "not a .json file" });
    }
  }
  return { cases, problems };
}

function listEntries(dir: string, label: string): Entry[] | Problem {
  try {
    // Follow symbolic links, as the Rust runner's `Path::is_dir` does.
    return readdirSync(dir).map((name) => ({
      name,
      isDirectory: statSync(join(dir, name)).isDirectory(),
    }));
  } catch (e) {
    return { file: label, detail: `cannot read the directory: ${String(e)}` };
  }
}

/** Discovers every case under `root` (the `fixtures/language/` folder). */
export function discover(root: string): Discovery {
  const problems: Problem[] = [];
  let loadCases: LoadCaseFiles[] = [];
  let writeCases: WriteCaseFile[] = [];
  const loadDir = join(root, "load");
  const loadEntries = listEntries(loadDir, "load/");
  if (Array.isArray(loadEntries)) {
    const found = classifyLoadEntries(loadDir, loadEntries);
    loadCases = found.cases;
    problems.push(...found.problems);
  } else {
    problems.push(loadEntries);
  }
  const writeDir = join(root, "write");
  const writeEntries = listEntries(writeDir, "write/");
  if (Array.isArray(writeEntries)) {
    const found = classifyWriteEntries(writeDir, writeEntries);
    writeCases = found.cases;
    problems.push(...found.problems);
  } else {
    problems.push(writeEntries);
  }
  return { loadCases, writeCases, problems };
}

// --- Reading files ------------------------------------------------------------------------

/** Thrown inside this module only, and always caught by the exported checks. */
class Malformed {
  readonly detail: string;

  constructor(detail: string) {
    this.detail = detail;
  }
}

function malformed(detail: string): never {
  throw new Malformed(`malformed: ${detail}`);
}

// `ignoreBOM: true` keeps a leading U+FEFF for the loader (skipping it is the loader's job, and
// `leading-bom` tests it); `fatal: true` rejects bytes that are not UTF-8 instead of replacing them.
const UTF8 = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });

/** A `.plant` file's bytes decoded as UTF-8, with any byte order mark kept. */
export function readPlant(path: string): string {
  let bytes: Uint8Array;
  try {
    bytes = readFileSync(path);
  } catch (e) {
    return malformed(`cannot read '${path}': ${String(e)}`);
  }
  try {
    return UTF8.decode(bytes);
  } catch {
    return malformed(`'${path}' is not UTF-8`);
  }
}

function readText(path: string): string {
  try {
    return readFileSync(path, "utf8");
  } catch (e) {
    return malformed(`cannot read '${path}': ${String(e)}`);
  }
}

// --- Decoding the case vocabulary -------------------------------------------------------------

function describe(json: Json): string {
  return json.kind === "number" ? `number ${json.raw}` : json.kind;
}

/** The object's entries, after checking it has every required and no unknown property. */
function fields(
  json: Json,
  where: string,
  required: ReadonlyArray<string>,
  optional: ReadonlyArray<string> = [],
): ReadonlyMap<string, Json> {
  if (json.kind !== "object") malformed(`${where}: expected an object, found ${describe(json)}`);
  for (const key of json.entries.keys()) {
    if (!required.includes(key) && !optional.includes(key)) {
      malformed(`${where}: unknown property '${key}'`);
    }
  }
  for (const key of required) {
    if (!json.entries.has(key)) malformed(`${where}: missing required property '${key}'`);
  }
  return json.entries;
}

function field(entries: ReadonlyMap<string, Json>, key: string): Json {
  const value = entries.get(key);
  if (value === undefined) return malformed(`missing required property '${key}'`);
  return value;
}

function string(json: Json, where: string): string {
  if (json.kind !== "string") malformed(`${where}: expected a string, found ${describe(json)}`);
  return json.value;
}

function array(json: Json, where: string): ReadonlyArray<Json> {
  if (json.kind !== "array") malformed(`${where}: expected an array, found ${describe(json)}`);
  return json.items;
}

function positiveInteger(json: Json, where: string): number {
  if (json.kind !== "number" || !/^[0-9]+$/.test(json.raw)) {
    malformed(`${where}: expected a whole number, found ${describe(json)}`);
  }
  const value = Number(json.raw);
  if (!Number.isSafeInteger(value) || value < 1) {
    malformed(`${where}: lines and columns start at 1, got ${json.raw}`);
  }
  return value;
}

function finiteNumber(json: Json, where: string): number {
  if (json.kind !== "number") malformed(`${where}: expected a number, found ${describe(json)}`);
  const value = Number(json.raw);
  if (!Number.isFinite(value)) malformed(`${where}: ${json.raw} is not a finite double`);
  return value;
}

/** `description` is optional, but when present it must be a string. */
function checkDescription(entries: ReadonlyMap<string, Json>, where: string): void {
  const description = entries.get("description");
  if (description !== undefined) string(description, `${where}.description`);
}

function checkName(entries: ReadonlyMap<string, Json>, expected: string): void {
  const name = string(field(entries, "name"), "name");
  if (name !== expected) {
    malformed(
      `the case's name is ${JSON.stringify(name)} but its file's base name is ` +
        JSON.stringify(expected),
    );
  }
}

const I64_MIN = -(2n ** 63n);
const I64_MAX = 2n ** 63n - 1n;

/** Turns term objects into terms; a write case holds the one renaming `renamedVariable` uses. */
class TermBuilder {
  readonly #renaming: Renaming | undefined;

  constructor(renaming: Renaming | undefined) {
    this.#renaming = renaming;
  }

  term(json: Json, where: string): Term {
    if (json.kind !== "object" || json.entries.size !== 1) {
      return malformed(`${where}: a term is an object with exactly one key`);
    }
    const [[key, value]] = json.entries;
    switch (key) {
      case "variable":
        return variable(string(value, `${where}.variable`), where);
      case "renamedVariable": {
        if (this.#renaming === undefined) {
          return malformed(`${where}: renamedVariable appears only in write cases`);
        }
        return this.#renaming.rename(variable(string(value, `${where}.renamedVariable`), where));
      }
      case "string": {
        const text = string(value, `${where}.string`);
        const constant = Constant.string(text);
        if (!constant.ok) return malformed(`${where}: ${constant.error.message}`);
        return constant.value;
      }
      case "long": {
        const text = string(value, `${where}.long`);
        if (!/^-?[0-9]+$/.test(text)) {
          return malformed(`${where}: long ${JSON.stringify(text)} is not a decimal integer`);
        }
        const long = BigInt(text);
        if (long < I64_MIN || long > I64_MAX) {
          return malformed(`${where}: long ${text} does not fit in 64 signed bits`);
        }
        return Constant.long(long);
      }
      case "double": {
        const constant = Constant.double(finiteNumber(value, `${where}.double`));
        if (!constant.ok) return malformed(`${where}: ${constant.error.message}`);
        return constant.value;
      }
      case "bool":
        if (value.kind !== "bool") {
          return malformed(`${where}.bool: expected a boolean, found ${describe(value)}`);
        }
        return Constant.bool(value.value);
      case "sum":
        return malformed(`${where}: a sum appears only in adds and in a comparison`);
      default:
        return malformed(`${where}: unknown term key '${key}'`);
    }
  }

  #operand(json: Json, where: string): Operand {
    const term = this.term(json, where);
    if (term instanceof Variable || term.kind === "long" || term.kind === "double") return term;
    return malformed(`${where}: the operand ${term} is not a number`);
  }

  /** An operand alone, or a sum. */
  expression(json: Json, where: string): Expression {
    if (!isSum(json)) return Expression.of(this.#operand(json, where));
    if (json.entries.size !== 1) malformed(`${where}: a term is an object with exactly one key`);
    const at = `${where}.sum`;
    const sum = fields(field(json.entries, "sum"), at, ["first", "rest"]);
    const rest = array(field(sum, "rest"), `${at}.rest`);
    if (rest.length === 0) malformed(`${at}: a sum has at least two operands`);
    return rest.reduce<Expression>(
      (expression, next, i) => {
        const nextAt = `${at}.rest[${i}]`;
        const entries = fields(next, nextAt, ["sign", "operand"]);
        const sign = string(field(entries, "sign"), `${nextAt}.sign`);
        if (sign !== "+" && sign !== "-") {
          return malformed(`${nextAt}: unknown sign ${JSON.stringify(sign)}`);
        }
        return expression.append(
          sign,
          this.#operand(field(entries, "operand"), `${nextAt}.operand`),
        );
      },
      Expression.of(this.#operand(field(sum, "first"), `${at}.first`)),
    );
  }

  /** The comparisons of an operator or a goal, which may leave the property out. */
  comparisons(json: Json | undefined, where: string): Comparison[] {
    if (json === undefined) return [];
    return array(json, where).map((item, i) => {
      const at = `${where}[${i}]`;
      const entries = fields(item, at, ["left", "relation", "right"]);
      const relation = string(field(entries, "relation"), `${at}.relation`);
      if (relation !== "<" && relation !== "<=" && relation !== ">" && relation !== ">=") {
        return malformed(`${at}: unknown relation ${JSON.stringify(relation)}`);
      }
      return Comparison.of(
        this.expression(field(entries, "left"), `${at}.left`),
        relation,
        this.expression(field(entries, "right"), `${at}.right`),
      );
    });
  }

  /** The facts of `adds`, whose arguments may be sums. */
  effects(json: Json, where: string): Effect[] {
    return array(json, where).map((item, i) => {
      const at = `${where}[${i}]`;
      const entries = fields(item, at, ["functor", "args"]);
      const functor = string(field(entries, "functor"), `${at}.functor`);
      const args = array(field(entries, "args"), `${at}.args`).map((arg, k) => {
        const argAt = `${at}.args[${k}]`;
        return isSum(arg) ? this.expression(arg, argAt) : this.term(arg, argAt);
      });
      const effect = Effect.create(functor, args);
      if (!effect.ok) return malformed(`${at}: functor ${JSON.stringify(functor)}`);
      return effect.value;
    });
  }

  fact(json: Json, where: string): Fact {
    const entries = fields(json, where, ["functor", "args"]);
    const functor = string(field(entries, "functor"), `${where}.functor`);
    const args = array(field(entries, "args"), `${where}.args`).map((arg, i) =>
      this.term(arg, `${where}.args[${i}]`),
    );
    const fact = Fact.create(functor, args);
    if (!fact.ok) return malformed(`${where}: functor ${JSON.stringify(functor)}: ${fact.error}`);
    return fact.value;
  }

  facts(json: Json, where: string): Fact[] {
    return array(json, where).map((item, i) => this.fact(item, `${where}[${i}]`));
  }

  /** The facts of an initial state: ground, and none listed twice. */
  groundFacts(json: Json, where: string): GroundFact[] {
    const seen = new Set<string>();
    return this.facts(json, where).map((fact, i) => {
      const ground = fact.toGround();
      if (ground === undefined) return malformed(`${where}[${i}]: the fact ${fact} is not ground`);
      const key = renderExact(fact);
      if (seen.has(key)) malformed(`${where}[${i}]: the fact ${fact} is listed twice`);
      seen.add(key);
      return ground;
    });
  }

  /** The limits of a case, which may leave the property out. */
  limits(json: Json | undefined, where: string): Limit[] {
    if (json === undefined) return [];
    return array(json, where).map((item, i) => {
      const at = `${where}[${i}]`;
      const entries = fields(item, at, ["count", "key", "patterns"]);
      const count = field(entries, "count");
      if (count.kind !== "number" || !/^[0-9]+$/.test(count.raw)) {
        return malformed(`${at}.count: expected a whole number, found ${describe(count)}`);
      }
      const key = array(field(entries, "key"), `${at}.key`).map((name, k) =>
        variable(string(name, `${at}.key[${k}]`), `${at}.key[${k}]`),
      );
      return Limit.of(
        Number(count.raw),
        key,
        this.facts(field(entries, "patterns"), `${at}.patterns`),
      );
    });
  }

  goal(json: Json, where: string): { name: string | undefined; goal: Goal } {
    const entries = fields(json, where, ["name", "conditions"], ["comparisons"]);
    const name = field(entries, "name");
    const goal = Goal.withComparisons(
      this.facts(field(entries, "conditions"), `${where}.conditions`),
      this.comparisons(entries.get("comparisons"), `${where}.comparisons`),
    );
    return {
      name: name.kind === "null" ? undefined : string(name, `${where}.name`),
      goal: must(goal),
    };
  }
}

/** Whether a term object is a sum, which only `adds` and comparisons may hold. */
function isSum(json: Json): json is Extract<Json, { kind: "object" }> {
  return json.kind === "object" && json.entries.has("sum");
}

function variable(name: string, where: string): Variable {
  const created = Variable.create(name);
  if (!created.ok) return malformed(`${where}: variable ${JSON.stringify(name)}: ${created.error}`);
  return created.value;
}

/** An exact, kind-tagged rendering of a fact, for failure messages and duplicate detection. */
function renderExact(fact: Fact): string {
  const arg = (term: Term): string => {
    if (term instanceof Variable) return `?${term.name}#${term.generation}`;
    return term.kind === "string"
      ? JSON.stringify(term.value)
      : `${term.value}:${term.kind === "long" ? "long" : term.kind}`;
  };
  return `${fact.functor}(${fact.args.map(arg).join(", ")})`;
}

function renderEffect(effect: Effect): string {
  return effect instanceof Fact ? renderExact(effect) : String(effect);
}

/** An operator as the case describes it. */
interface ExpectedOperator {
  readonly name: string;
  readonly parameters: ReadonlyArray<Variable>;
  readonly cost: number | "host";
  readonly needs: ReadonlyArray<Fact>;
  readonly comparisons: ReadonlyArray<Comparison>;
  readonly adds: ReadonlyArray<Effect>;
  readonly drops: ReadonlyArray<Fact>;
}

function operatorFrom(json: Json, where: string, terms: TermBuilder): ExpectedOperator {
  const entries = fields(
    json,
    where,
    ["name", "parameters", "cost", "needs", "adds", "drops"],
    ["comparisons"],
  );
  const costJson = field(entries, "cost");
  let cost: number | "host";
  if (costJson.kind === "number") {
    cost = finiteNumber(costJson, `${where}.cost`);
  } else {
    const flag = fields(costJson, `${where}.cost`, ["host"]).get("host");
    if (flag?.kind !== "bool" || !flag.value) {
      malformed(`${where}.cost: a host cost is written { "host": true }`);
    }
    cost = "host";
  }
  return {
    name: string(field(entries, "name"), `${where}.name`),
    parameters: array(field(entries, "parameters"), `${where}.parameters`).map((p, i) =>
      variable(string(p, `${where}.parameters[${i}]`), `${where}.parameters[${i}]`),
    ),
    cost,
    needs: terms.facts(field(entries, "needs"), `${where}.needs`),
    comparisons: terms.comparisons(entries.get("comparisons"), `${where}.comparisons`),
    adds: terms.effects(field(entries, "adds"), `${where}.adds`),
    drops: terms.facts(field(entries, "drops"), `${where}.drops`),
  };
}

function staticCost(value: number, where: string): Cost {
  const cost = Cost.create(value);
  if (!cost.ok) return malformed(`${where}: ${cost.error.message}`);
  return cost.value;
}

function sameList<T extends { equals(other: T): boolean }>(
  a: ReadonlyArray<T>,
  b: ReadonlyArray<T>,
): boolean {
  return a.length === b.length && a.every((item, i) => item.equals(b[i]));
}

function describeOperator(schema: OperatorSchema): string {
  const cost = schema.cost.kind === "static" ? String(schema.cost.cost) : "host";
  const facts = (list: ReadonlyArray<Fact>): string => `[${list.map(renderExact).join(", ")}]`;
  return (
    `${schema.name} params [${schema.parameters.map(String).join(", ")}] cost ${cost} ` +
    `needs ${facts(schema.preconditions)} comparisons [${schema.comparisons.join(", ")}] ` +
    `adds [${schema.addList.map(renderEffect).join(", ")}] drops ${facts(schema.deleteList)}`
  );
}

// --- Load cases ---------------------------------------------------------------------------

function located(errors: Iterable<{ kind: string; line: number; column: number }>): string {
  return `[${[...errors].map((e) => `${e.kind}@${e.line}:${e.column}`).join(", ")}]`;
}

/**
 * Runs one load case from its texts: the `.json`, the `.plant` source, and the optional
 * `.canonical.plant`. Returns `undefined` when it passes, else a failure message.
 */
export function checkLoadCaseText(
  name: string,
  json: string,
  source: string,
  canonical?: string,
): string | undefined {
  try {
    runLoadCase(name, json, source, canonical);
    return undefined;
  } catch (e) {
    if (e instanceof Malformed) return `load/${name}.json: ${e.detail}`;
    if (e instanceof Failure) return `load/${name}.json: ${e.detail}`;
    throw e;
  }
}

/** Runs one discovered load case, reading its files. */
export function checkLoadCase(files: LoadCaseFiles): string | undefined {
  let json: string;
  let source: string;
  let canonical: string | undefined;
  try {
    json = readText(files.json);
    source = readPlant(files.plant);
    canonical = files.canonical === undefined ? undefined : readPlant(files.canonical);
  } catch (e) {
    if (e instanceof Malformed) return `load/${files.name}.json: ${e.detail}`;
    throw e;
  }
  return checkLoadCaseText(files.name, json, source, canonical);
}

/** An expectation the implementation did not meet (as opposed to a malformed case). */
class Failure {
  readonly detail: string;

  constructor(detail: string) {
    this.detail = detail;
  }
}

function fail(detail: string): never {
  throw new Failure(detail);
}

function decode(text: string): Json {
  const parsed = parseJson(text);
  if (!parsed.ok) return malformed(parsed.error);
  return parsed.value;
}

function runLoadCase(
  name: string,
  json: string,
  source: string,
  canonical: string | undefined,
): void {
  const root = fields(decode(json), "case", ["name", "expect"], ["description"]);
  checkName(root, name);
  checkDescription(root, "case");
  const expect = field(root, "expect");
  const kind = expect.kind === "object" ? expect.entries.get("kind") : undefined;
  const kindName = kind === undefined ? undefined : string(kind, "expect.kind");
  if (kindName === "document") {
    const entries = fields(expect, "expect", ["kind", "facts", "operators", "goals"], ["limits"]);
    runDocumentCase(entries, source, canonical, name);
  } else if (kindName === "errors") {
    const entries = fields(expect, "expect", ["kind", "phase", "errors"]);
    if (canonical !== undefined) malformed("an errors case has a .canonical.plant");
    runErrorsCase(entries, source);
  } else {
    malformed(`expect.kind must be "document" or "errors", found ${JSON.stringify(kindName)}`);
  }
}

function runDocumentCase(
  entries: ReadonlyMap<string, Json>,
  source: string,
  canonical: string | undefined,
  name: string,
): void {
  if (canonical === source) {
    malformed("the .canonical.plant matches the source byte for byte; delete it");
  }
  const terms = new TermBuilder(undefined);
  const facts = terms.groundFacts(field(entries, "facts"), "expect.facts");
  const limits = terms.limits(entries.get("limits"), "expect.limits");
  const operators = array(field(entries, "operators"), "expect.operators").map((op, i) => {
    const operator = operatorFrom(op, `expect.operators[${i}]`, terms);
    if (operator.cost === "host")
      malformed(`expect.operators[${i}]: a host cost appears only in write cases`);
    return { ...operator, cost: staticCost(operator.cost, `expect.operators[${i}].cost`) };
  });
  const goals = array(field(entries, "goals"), "expect.goals").map((goal, i) =>
    terms.goal(goal, `expect.goals[${i}]`),
  );

  const loaded = load(source);
  if (!loaded.ok) fail(`expected a document, but loading failed: ${loaded.error}`);
  const document = loaded.value;

  // Facts compare as a set.
  const expectedState = State.fromFacts(facts);
  if (!document.state.equals(expectedState)) {
    const missing = facts.filter((f) => !document.state.contains(f)).map(String);
    const extra = [...document.state.facts()].filter((f) => !expectedState.contains(f)).map(String);
    fail(
      `the initial state differs: missing ${JSON.stringify(missing)}, unexpected ` +
        JSON.stringify(extra),
    );
  }

  if (!sameList(document.schemas.limits, limits)) {
    fail(
      `the limits differ\nexpected: ${JSON.stringify(limits.map(String))}\n     got: ` +
        JSON.stringify(document.schemas.limits.map(String)),
    );
  }

  // Operators compare in order, field by field (schema equality excludes the cost).
  const schemas = document.schemas.schemas;
  if (schemas.length !== operators.length) {
    fail(`expected ${operators.length} operators, got ${schemas.length}`);
  }
  operators.forEach((expected, i) => {
    const schema = schemas[i];
    const matches =
      schema.name === expected.name &&
      sameList(schema.parameters, expected.parameters) &&
      schema.cost.kind === "static" &&
      schema.cost.cost.equals(expected.cost) &&
      sameList(schema.preconditions, expected.needs) &&
      sameList(schema.comparisons, expected.comparisons) &&
      schema.addList.length === expected.adds.length &&
      schema.addList.every((effect, k) => Effect.equals(effect, expected.adds[k])) &&
      sameList(schema.deleteList, expected.drops);
    if (!matches) {
      const want = must(
        OperatorSchema.create({
          name: expected.name,
          parameters: expected.parameters,
          preconditions: expected.needs,
          comparisons: expected.comparisons,
          addList: expected.adds,
          deleteList: expected.drops,
          cost: ActionCost.static(expected.cost),
        }),
      );
      fail(
        `operator ${i} differs\nexpected: ${describeOperator(want)}\n     got: ` +
          describeOperator(schema),
      );
    }
  });

  // Goals compare in order, with their names.
  if (document.goals.length !== goals.length) {
    fail(`expected ${goals.length} goals, got ${document.goals.length}`);
  }
  goals.forEach((expected, i) => {
    const actual = document.goals[i];
    if (actual.name !== expected.name || !actual.goal.equals(expected.goal)) {
      const describeGoal = (name: string | undefined, { conditions, comparisons }: Goal): string =>
        `${name ?? "(anonymous)"} ?- ` +
        [...conditions.map(renderExact), ...comparisons.map(String)].join(", ");
      fail(
        `goal ${i} differs\nexpected: ${describeGoal(expected.name, expected.goal)}\n     got: ` +
          describeGoal(actual.name, actual.goal),
      );
    }
  });

  // The writer: the loaded document writes to the canonical text, which loads back equal.
  const written = write(document);
  if (!written.ok) fail(`writing the loaded document failed: ${written.error}`);
  const expectedText = canonical ?? source;
  if (written.value !== expectedText) {
    const against =
      canonical === undefined ? `the source ${name}.plant` : `${name}.canonical.plant`;
    fail(
      `the written text differs from ${against}\nexpected: ${JSON.stringify(expectedText)}\n` +
        `     got: ${JSON.stringify(written.value)}`,
    );
  }
  const reloaded = load(written.value);
  if (!reloaded.ok) fail(`the written text failed to load: ${reloaded.error}`);
  if (!reloaded.value.equals(document)) {
    fail(
      "the written text loads to another document (states, limits, schemas, costs, or goals " +
        "differ)",
    );
  }
}

function runErrorsCase(entries: ReadonlyMap<string, Json>, source: string): void {
  const phase = string(field(entries, "phase"), "expect.phase");
  if (phase !== "syntax" && phase !== "semantic") {
    malformed(`unknown phase ${JSON.stringify(phase)}`);
  }
  const expected = array(field(entries, "errors"), "expect.errors").map((item, i) => {
    const where = `expect.errors[${i}]`;
    const error = fields(item, where, ["kind", "line", "column"]);
    const kind = string(field(error, "kind"), `${where}.kind`);
    const kindPhase = LOAD_KIND_PHASES.get(kind);
    if (kindPhase === undefined) malformed(`${where}: unknown error kind ${JSON.stringify(kind)}`);
    if (kindPhase !== phase)
      malformed(`${where}: ${kind} is a ${kindPhase} kind in a ${phase} case`);
    return {
      kind,
      line: positiveInteger(field(error, "line"), `${where}.line`),
      column: positiveInteger(field(error, "column"), `${where}.column`),
    };
  });
  if (phase === "syntax" && expected.length !== 1) {
    malformed(`a syntax case lists exactly one error, this one lists ${expected.length}`);
  }
  if (phase === "semantic" && expected.length === 0) {
    malformed("a semantic case lists at least one error");
  }
  for (let i = 1; i < expected.length; i++) {
    const [a, b] = [expected[i - 1], expected[i]];
    const order = a.line - b.line || a.column - b.column || ordinal(a.kind, b.kind);
    if (order >= 0) {
      malformed("the errors are not sorted by line, column, and kind name (or repeat one)");
    }
  }

  const loaded = load(source);
  if (loaded.ok) fail(`expected ${phase} errors, but loading succeeded`);
  const actual = loaded.error.errors.map((e) => ({ kind: e.kind, line: e.line, column: e.column }));
  if (loaded.error.phase !== phase || located(actual) !== located(expected)) {
    fail(
      `expected ${phase} errors ${located(expected)}\n     got ${loaded.error.phase} errors ` +
        `${located(actual)}\n(messages: ${loaded.error})`,
    );
  }
}

// --- Write cases --------------------------------------------------------------------------

/** Runs one write case from its JSON text. */
export function checkWriteCaseText(name: string, json: string): string | undefined {
  try {
    runWriteCase(name, json);
    return undefined;
  } catch (e) {
    if (e instanceof Malformed) return `write/${name}.json: ${e.detail}`;
    if (e instanceof Failure) return `write/${name}.json: ${e.detail}`;
    throw e;
  }
}

/** Runs one discovered write case, reading its file. */
export function checkWriteCase(file: WriteCaseFile): string | undefined {
  let json: string;
  try {
    json = readText(file.path);
  } catch (e) {
    if (e instanceof Malformed) return `write/${file.name}.json: ${e.detail}`;
    throw e;
  }
  return checkWriteCaseText(file.name, json);
}

function must<T, E>(result: { ok: true; value: T } | { ok: false; error: E }): T {
  if (!result.ok) return malformed(`the API rejects the case: ${String(result.error)}`);
  return result.value;
}

/** A host cost function; any will do, since the writer must refuse every one. */
const HOST_COST = ActionCost.computed((): Cost => Cost.ZERO);

/**
 * Builds a write case's document through the public API. A document it rejects is malformed,
 * unless `terms` records the README's one exception.
 */
function buildDocument(json: Json, terms: TermBuilder): Document {
  const entries = fields(json, "document", ["facts", "operators", "goals"], ["limits"]);
  const facts = terms.groundFacts(field(entries, "facts"), "document.facts");
  const limits = terms.limits(entries.get("limits"), "document.limits");
  const schemas = array(field(entries, "operators"), "document.operators").map((op, i) => {
    const where = `document.operators[${i}]`;
    const operator = operatorFrom(op, where, terms);
    const cost =
      operator.cost === "host"
        ? HOST_COST
        : ActionCost.static(staticCost(operator.cost, `${where}.cost`));
    return must(
      OperatorSchema.create({
        name: operator.name,
        parameters: operator.parameters,
        preconditions: operator.needs,
        comparisons: operator.comparisons,
        addList: operator.adds,
        deleteList: operator.drops,
        cost,
      }),
    );
  });
  const goals = array(field(entries, "goals"), "document.goals").map((goal, i) => {
    const { name, goal: conditions } = terms.goal(goal, `document.goals[${i}]`);
    return name === undefined
      ? NamedGoal.anonymous(conditions)
      : must(NamedGoal.named(name, conditions));
  });
  const set = must(SchemaSet.create(schemas, limits));
  return must(Document.create(State.fromFacts(facts), set, goals));
}

function runWriteCase(name: string, json: string): void {
  const root = fields(decode(json), "case", ["name", "document", "expect"], ["description"]);
  checkName(root, name);
  checkDescription(root, "case");
  const expect = field(root, "expect");
  const kind = expect.kind === "object" ? expect.entries.get("kind") : undefined;
  const kindName = kind === undefined ? undefined : string(kind, "expect.kind");
  let expected: { text: string } | { errorKind: string };
  if (kindName === "text") {
    const entries = fields(expect, "expect", ["kind", "text"]);
    expected = { text: string(field(entries, "text"), "expect.text") };
  } else if (kindName === "writeError") {
    const entries = fields(expect, "expect", ["kind", "errorKind"]);
    const errorKind = string(field(entries, "errorKind"), "expect.errorKind");
    if (!WRITE_KINDS.has(errorKind)) {
      malformed(`unknown write error kind ${JSON.stringify(errorKind)}`);
    }
    expected = { errorKind };
  } else {
    malformed(`expect.kind must be "text" or "writeError", found ${JSON.stringify(kindName)}`);
  }
  const terms = new TermBuilder(Renaming.fresh());
  const document = buildDocument(field(root, "document"), terms);

  const written = write(document);
  if ("errorKind" in expected) {
    if (written.ok)
      fail(
        `expected ${expected.errorKind}, but writing succeeded: ${JSON.stringify(written.value)}`,
      );
    if (written.error.kind !== expected.errorKind) {
      fail(`expected ${expected.errorKind}, got ${written.error}`);
    }
    return;
  }
  if (!written.ok) fail(`expected text, but writing failed: ${written.error}`);
  if (written.value !== expected.text) {
    fail(
      `the written text differs\nexpected: ${JSON.stringify(expected.text)}\n     got: ` +
        JSON.stringify(written.value),
    );
  }
  const loaded = load(written.value);
  if (!loaded.ok) fail(`the written text failed to load: ${loaded.error}`);
  if (!loaded.value.equals(document)) {
    fail(
      "the written text loads to another document (states, limits, schemas, costs, or goals " +
        "differ)",
    );
  }
}

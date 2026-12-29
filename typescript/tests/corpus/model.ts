// The corpus scenario model: a strict JSON reader, the DTOs mirroring the JSON shape in
// `corpus/FORMAT.md`, the hand-written decoder into them, and the validated domain types
// (`Scenario`, `Expectation`) that `validate.ts` builds from them.
//
// `JSON.parse` is deliberately not used. The corpus contract rejects duplicate properties
// (never last-wins), reads integers without precision loss, and rejects numbers that overflow
// to infinity; `JSON.parse` does none of that. Numbers are therefore kept as their source text
// until a typed decoder asks for an integer or a float.
//
// DTOs are deliberately "dumb": a required field that is missing (or explicit `null`) is just
// `undefined` here, so `validate.ts` can report it with a precise message. An explicit `null`
// is treated as omitted for every optional field, at every level; a `null` entry inside a list
// is preserved as `null` so validation can reject it.

import type { Cost } from "../../src/planner/cost.ts";
import type { Goal } from "../../src/planner/goal.ts";
import type { Limit } from "../../src/planner/limit.ts";
import type { OperatorSchema } from "../../src/planner/schema.ts";
import type { PlanningStrategyName } from "../../src/planner/strategy.ts";
import type { GroundFact } from "../../src/unification/mod.ts";
import { err, ok, type Result } from "../../src/unification/mod.ts";

// ---------------------------------------------------------------------------------------------
// Strict JSON reader
// ---------------------------------------------------------------------------------------------

/** A parsed JSON value; numbers keep their exact source text. */
export type Json =
  | { readonly kind: "null" }
  | { readonly kind: "bool"; readonly value: boolean }
  | { readonly kind: "string"; readonly value: string }
  | { readonly kind: "number"; readonly raw: string }
  | { readonly kind: "array"; readonly items: ReadonlyArray<Json> }
  | { readonly kind: "object"; readonly entries: ReadonlyMap<string, Json> };

const JSON_NUMBER = /^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?/;

/** Thrown inside this module only, and always caught at the public `decodeScenario` boundary. */
class DecodeFailure {
  readonly detail: string;

  constructor(detail: string) {
    this.detail = detail;
  }
}

function fail(detail: string): never {
  throw new DecodeFailure(`malformed JSON: ${detail}`);
}

class JsonReader {
  #index = 0;
  readonly #text: string;

  constructor(text: string) {
    this.#text = text;
  }

  document(): Json {
    const value = this.#value();
    this.#skipSpace();
    if (this.#index < this.#text.length) fail(`trailing characters at offset ${this.#index}`);
    return value;
  }

  #skipSpace(): void {
    while (" \t\n\r".includes(this.#text[this.#index] ?? "x")) this.#index++;
  }

  #value(): Json {
    this.#skipSpace();
    const c = this.#text[this.#index];
    if (c === undefined) fail("unexpected end of input");
    if (c === "{") return this.#object();
    if (c === "[") return this.#array();
    if (c === '"') return { kind: "string", value: this.#string() };
    for (const [word, value] of [
      ["true", { kind: "bool", value: true }],
      ["false", { kind: "bool", value: false }],
      ["null", { kind: "null" }],
    ] as const) {
      if (this.#text.startsWith(word, this.#index)) {
        this.#index += word.length;
        return value;
      }
    }
    const number = JSON_NUMBER.exec(this.#text.slice(this.#index));
    if (number === null) fail(`unexpected character '${c}' at offset ${this.#index}`);
    this.#index += number[0].length;
    return { kind: "number", raw: number[0] };
  }

  #expect(c: string): void {
    this.#skipSpace();
    if (this.#text[this.#index] !== c) {
      fail(`expected '${c}' at offset ${this.#index}`);
    }
    this.#index++;
  }

  #object(): Json {
    this.#index++; // '{'
    const entries = new Map<string, Json>();
    this.#skipSpace();
    if (this.#text[this.#index] === "}") {
      this.#index++;
      return { kind: "object", entries };
    }
    for (;;) {
      this.#skipSpace();
      if (this.#text[this.#index] !== '"') {
        fail(`expected a property name at offset ${this.#index}`);
      }
      const key = this.#string();
      if (entries.has(key)) fail(`duplicate field \`${key}\``);
      this.#expect(":");
      entries.set(key, this.#value());
      this.#skipSpace();
      const next = this.#text[this.#index++];
      if (next === "}") return { kind: "object", entries };
      if (next !== ",") fail(`expected ',' or '}' at offset ${this.#index - 1}`);
    }
  }

  #array(): Json {
    this.#index++; // '['
    const items: Json[] = [];
    this.#skipSpace();
    if (this.#text[this.#index] === "]") {
      this.#index++;
      return { kind: "array", items };
    }
    for (;;) {
      items.push(this.#value());
      this.#skipSpace();
      const next = this.#text[this.#index++];
      if (next === "]") return { kind: "array", items };
      if (next !== ",") fail(`expected ',' or ']' at offset ${this.#index - 1}`);
    }
  }

  #hex4(): number {
    const hex = this.#text.slice(this.#index, this.#index + 4);
    if (!/^[0-9a-fA-F]{4}$/.test(hex)) fail(`bad unicode escape at offset ${this.#index}`);
    this.#index += 4;
    return parseInt(hex, 16);
  }

  #string(): string {
    this.#index++; // opening quote
    let out = "";
    for (;;) {
      const c = this.#text[this.#index++];
      if (c === undefined) fail("unterminated string");
      if (c === '"') return out;
      if (c < " ") fail(`control character in string at offset ${this.#index - 1}`);
      if (c !== "\\") {
        out += c;
        continue;
      }
      const e = this.#text[this.#index++];
      const simple: Record<string, string> = {
        '"': '"',
        "\\": "\\",
        "/": "/",
        b: "\b",
        f: "\f",
        n: "\n",
        r: "\r",
        t: "\t",
      };
      if (e !== undefined && e in simple) out += simple[e];
      else if (e === "u") {
        const unit = this.#hex4();
        if (unit >= 0xdc00 && unit <= 0xdfff) {
          fail(`lone low surrogate escape at offset ${this.#index - 6}`);
        }
        out += String.fromCharCode(unit);
        if (unit >= 0xd800 && unit <= 0xdbff) {
          const at = this.#index;
          if (this.#text[at] !== "\\" || this.#text[at + 1] !== "u") {
            fail(`lone high surrogate escape at offset ${at - 6}`);
          }
          this.#index += 2;
          const low = this.#hex4();
          if (low < 0xdc00 || low > 0xdfff) fail(`lone high surrogate escape at offset ${at - 6}`);
          out += String.fromCharCode(low);
        }
      } else fail(`bad escape at offset ${this.#index - 1}`);
    }
  }
}

/**
 * Parses JSON text with the strict reader: duplicate properties, trailing text, and malformed
 * syntax fail with a detail starting `malformed JSON:`; numbers keep their source text. Shared
 * with the language conformance runner, whose case files follow the same rules.
 */
export function parseJson(text: string): Result<Json, string> {
  try {
    return ok(new JsonReader(text).document());
  } catch (e) {
    if (e instanceof DecodeFailure) return err(e.detail);
    throw e;
  }
}

// ---------------------------------------------------------------------------------------------
// DTOs
// ---------------------------------------------------------------------------------------------

/** The top-level scenario JSON shape (`corpus/FORMAT.md`, "Scenario shape"). */
export interface ScenarioDto {
  readonly name: string | undefined;
  readonly description: string | undefined;
  readonly facts: ReadonlyArray<string | null>;
  readonly schemas: ReadonlyArray<SchemaDto | null>;
  readonly limits: ReadonlyArray<LimitDto | null>;
  readonly goal: ReadonlyArray<string | null>;
  readonly options: OptionsDto | undefined;
  readonly expect: ExpectDto | undefined;
}

/** A limit entry (`corpus/FORMAT.md`, "Limit shape"). */
export interface LimitDto {
  readonly count: number | undefined;
  readonly key: ReadonlyArray<string | null>;
  readonly patterns: ReadonlyArray<string | null>;
}

/** A schema entry (`corpus/FORMAT.md`, "Schema shape"). */
export interface SchemaDto {
  readonly name: string | undefined;
  readonly parameters: ReadonlyArray<string | null>;
  readonly preconditions: ReadonlyArray<string | null>;
  readonly add: ReadonlyArray<string | null>;
  readonly delete: ReadonlyArray<string | null>;
  readonly cost: CostDto | undefined;
}

/** A schema's `cost`: a plain number, or an object naming a registry function. */
export type CostDto =
  | { readonly kind: "number"; readonly value: number }
  | { readonly kind: "function"; readonly function: CostFunctionDto };

/** The `cost` object shape naming a registry function: the fields of both functions together. */
export interface CostFunctionDto {
  readonly fn: string | undefined;
  readonly parameter: string | undefined;
  readonly unknown: number | undefined;
  readonly known: number | undefined;
  readonly prices: ReadonlyArray<readonly [string, number]> | undefined;
  readonly otherwise: number | undefined;
}

/** The `options` object (`corpus/FORMAT.md`, "Options"). Integers may still be negative here. */
export interface OptionsDto {
  readonly strategy: string | undefined;
  readonly maxGroundSteps: number | undefined;
  readonly maxIterations: number | undefined;
  readonly maxNodesCreated: number | undefined;
  readonly timeoutMs: number | undefined;
  readonly maxPlanLength: number | undefined;
  readonly maxSelectionRevisits: number | undefined;
  readonly branchOverTiedConditions: boolean | undefined;
}

/** The `expect` object, before `kind` discriminates its shape. */
export interface ExpectDto {
  readonly kind: string | undefined;
  readonly steps: ReadonlyArray<string | null> | undefined;
  readonly length: number | undefined;
  readonly totalCost: number | undefined;
  readonly maxTotalCost: number | undefined;
  readonly failureKind: string | undefined;
  readonly ungroundedSchema: string | undefined;
  readonly ungroundedSymbol: string | undefined;
  readonly refusedOperator: string | undefined;
  readonly refusedParameter: string | undefined;
  readonly refusedGoal: boolean | undefined;
  readonly brokenLimit: number | undefined;
  readonly brokenAtStep: number | undefined;
  readonly errorKinds: ReadonlyArray<string | null> | undefined;
  readonly nodesExpanded: number | undefined;
}

// ---------------------------------------------------------------------------------------------
// Decoder
// ---------------------------------------------------------------------------------------------

type Fields = ReadonlyMap<string, Json>;

function describe(value: Json): string {
  return value.kind === "number" ? `number ${value.raw}` : value.kind;
}

/** An object's known fields, with explicit `null` dropped (treated as omitted). */
function fields(value: Json, where: string, allowed: ReadonlyArray<string>): Fields {
  if (value.kind !== "object") fail(`${where}: expected an object, found ${describe(value)}`);
  const out = new Map<string, Json>();
  for (const [key, entry] of value.entries) {
    if (!allowed.includes(key)) fail(`${where}: unknown field \`${key}\``);
    if (entry.kind !== "null") out.set(key, entry);
  }
  return out;
}

function str(f: Fields, key: string, where: string): string | undefined {
  const v = f.get(key);
  if (v === undefined) return undefined;
  if (v.kind !== "string") fail(`${where}.${key}: expected a string, found ${describe(v)}`);
  return v.value;
}

function bool(f: Fields, key: string, where: string): boolean | undefined {
  const v = f.get(key);
  if (v === undefined) return undefined;
  if (v.kind !== "bool") fail(`${where}.${key}: expected a boolean, found ${describe(v)}`);
  return v.value;
}

function float(f: Fields, key: string, where: string): number | undefined {
  const v = f.get(key);
  return v === undefined ? undefined : floatValue(v, `${where}.${key}`);
}

function floatValue(v: Json, where: string): number {
  if (v.kind !== "number") fail(`${where}: expected a number, found ${describe(v)}`);
  const n = Number(v.raw);
  if (!Number.isFinite(n)) fail(`${where}: number ${v.raw} is out of range`);
  return n;
}

/** An integer-syntax JSON number within the exactly representable range; sign is kept. */
function integer(f: Fields, key: string, where: string): number | undefined {
  const v = f.get(key);
  if (v === undefined) return undefined;
  const label = `${where}.${key}`;
  if (v.kind !== "number") fail(`${label}: expected an integer, found ${describe(v)}`);
  if (!/^-?[0-9]+$/.test(v.raw)) fail(`${label}: expected an integer, found number ${v.raw}`);
  const n = BigInt(v.raw);
  if (n > BigInt(Number.MAX_SAFE_INTEGER) || n < -BigInt(Number.MAX_SAFE_INTEGER)) {
    fail(`${label}: integer ${v.raw} exceeds Number.MAX_SAFE_INTEGER`);
  }
  return Number(n);
}

/** A string list; a missing/null list is empty; a `null` entry is preserved for validation. */
function strings(f: Fields, key: string, where: string): Array<string | null> {
  const v = f.get(key);
  return v === undefined ? [] : stringItems(v, `${where}.${key}`);
}

function optionalStrings(f: Fields, key: string, where: string): Array<string | null> | undefined {
  const v = f.get(key);
  return v === undefined ? undefined : stringItems(v, `${where}.${key}`);
}

function stringItems(v: Json, label: string): Array<string | null> {
  if (v.kind !== "array") fail(`${label}: expected an array, found ${describe(v)}`);
  return v.items.map((item, i) => {
    if (item.kind === "null") return null;
    if (item.kind !== "string") fail(`${label}[${i}]: expected a string, found ${describe(item)}`);
    return item.value;
  });
}

function decodeCost(v: Json, where: string): CostDto {
  if (v.kind === "number") return { kind: "number", value: floatValue(v, where) };
  if (v.kind !== "object") {
    fail(
      `${where}: invalid type for cost: expected a number or a cost function object, found ${describe(
        v,
      )}`,
    );
  }
  const f = fields(v, where, ["fn", "parameter", "unknown", "known", "prices", "otherwise"]);
  return {
    kind: "function",
    function: {
      fn: str(f, "fn", where),
      parameter: str(f, "parameter", where),
      unknown: float(f, "unknown", where),
      known: float(f, "known", where),
      prices: prices(f, where),
      otherwise: float(f, "otherwise", where),
    },
  };
}

/** The `prices` list: each entry is a term string and its cost. */
function prices(f: Fields, where: string): Array<[string, number]> | undefined {
  const v = f.get("prices");
  if (v === undefined) return undefined;
  const label = `${where}.prices`;
  if (v.kind !== "array") fail(`${label}: expected an array, found ${describe(v)}`);
  return v.items.map((item, i) => {
    const at = `${label}[${i}]`;
    if (item.kind !== "array" || item.items.length !== 2) {
      fail(`${at}: expected a term string and a cost`);
    }
    const [token, price] = item.items;
    if (token.kind !== "string") fail(`${at}[0]: expected a string, found ${describe(token)}`);
    return [token.value, floatValue(price, `${at}[1]`)];
  });
}

function decodeSchema(v: Json, where: string): SchemaDto {
  const f = fields(v, where, ["name", "parameters", "preconditions", "add", "delete", "cost"]);
  const cost = f.get("cost");
  return {
    name: str(f, "name", where),
    parameters: strings(f, "parameters", where),
    preconditions: strings(f, "preconditions", where),
    add: strings(f, "add", where),
    delete: strings(f, "delete", where),
    cost: cost === undefined ? undefined : decodeCost(cost, `${where}.cost`),
  };
}

function decodeLimit(v: Json, where: string): LimitDto {
  const f = fields(v, where, ["count", "key", "patterns"]);
  return {
    count: integer(f, "count", where),
    key: strings(f, "key", where),
    patterns: strings(f, "patterns", where),
  };
}

function decodeOptions(v: Json): OptionsDto {
  const f = fields(v, "options", [
    "strategy",
    "maxGroundSteps",
    "maxIterations",
    "maxNodesCreated",
    "timeoutMs",
    "maxPlanLength",
    "maxSelectionRevisits",
    "branchOverTiedConditions",
  ]);
  return {
    strategy: str(f, "strategy", "options"),
    maxGroundSteps: integer(f, "maxGroundSteps", "options"),
    maxIterations: integer(f, "maxIterations", "options"),
    maxNodesCreated: integer(f, "maxNodesCreated", "options"),
    timeoutMs: integer(f, "timeoutMs", "options"),
    maxPlanLength: integer(f, "maxPlanLength", "options"),
    maxSelectionRevisits: integer(f, "maxSelectionRevisits", "options"),
    branchOverTiedConditions: bool(f, "branchOverTiedConditions", "options"),
  };
}

function decodeExpect(v: Json): ExpectDto {
  const f = fields(v, "expect", [
    "kind",
    "steps",
    "length",
    "totalCost",
    "maxTotalCost",
    "failureKind",
    "ungroundedSchema",
    "ungroundedSymbol",
    "refusedOperator",
    "refusedParameter",
    "refusedGoal",
    "brokenLimit",
    "brokenAtStep",
    "errorKinds",
    "nodesExpanded",
  ]);
  return {
    kind: str(f, "kind", "expect"),
    steps: optionalStrings(f, "steps", "expect"),
    length: integer(f, "length", "expect"),
    totalCost: float(f, "totalCost", "expect"),
    maxTotalCost: float(f, "maxTotalCost", "expect"),
    failureKind: str(f, "failureKind", "expect"),
    ungroundedSchema: str(f, "ungroundedSchema", "expect"),
    ungroundedSymbol: str(f, "ungroundedSymbol", "expect"),
    refusedOperator: str(f, "refusedOperator", "expect"),
    refusedParameter: str(f, "refusedParameter", "expect"),
    refusedGoal: bool(f, "refusedGoal", "expect"),
    brokenLimit: integer(f, "brokenLimit", "expect"),
    brokenAtStep: integer(f, "brokenAtStep", "expect"),
    errorKinds: optionalStrings(f, "errorKinds", "expect"),
    nodesExpanded: integer(f, "nodesExpanded", "expect"),
  };
}

/**
 * Decodes scenario JSON text into a {@link ScenarioDto}. Rejects syntax errors, duplicate
 * properties, unknown properties at every level, and wrongly typed values; every failure detail
 * starts with `malformed JSON:`.
 */
export function decodeScenario(text: string): Result<ScenarioDto, string> {
  try {
    const root = new JsonReader(text).document();
    const f = fields(root, "scenario", [
      "name",
      "description",
      "facts",
      "schemas",
      "limits",
      "goal",
      "options",
      "expect",
    ]);
    const schemas = f.get("schemas");
    if (schemas !== undefined && schemas.kind !== "array") {
      fail(`schemas: expected an array, found ${describe(schemas)}`);
    }
    const limits = f.get("limits");
    if (limits !== undefined && limits.kind !== "array") {
      fail(`limits: expected an array, found ${describe(limits)}`);
    }
    const options = f.get("options");
    const expect = f.get("expect");
    return ok({
      name: str(f, "name", "scenario"),
      description: str(f, "description", "scenario"),
      facts: strings(f, "facts", "scenario"),
      schemas:
        schemas === undefined || schemas.kind !== "array"
          ? []
          : schemas.items.map((item, i) =>
              item.kind === "null" ? null : decodeSchema(item, `schemas[${i}]`),
            ),
      limits:
        limits === undefined || limits.kind !== "array"
          ? []
          : limits.items.map((item, i) =>
              item.kind === "null" ? null : decodeLimit(item, `limits[${i}]`),
            ),
      goal: strings(f, "goal", "scenario"),
      options: options === undefined ? undefined : decodeOptions(options),
      expect: expect === undefined ? undefined : decodeExpect(expect),
    });
  } catch (e) {
    if (e instanceof DecodeFailure) return err(e.detail);
    throw e;
  }
}

// ---------------------------------------------------------------------------------------------
// Validated domain model
// ---------------------------------------------------------------------------------------------

/** The `PlanningFailureKind`s a `failure` expectation can name (`cancelled` has no mapping). */
export type ExpectedFailureKind =
  | "searchExhausted"
  | "limitBroken"
  | "iterationLimitReached"
  | "nodeLimitReached"
  | "timeoutReached"
  | "ungroundPlanStep"
  | "strategyCannotHandleModel"
  | "groundStepLimitReached";

/** The schema-validation error kinds a `schemaRejection` expectation can name. */
export type ExpectedSchemaErrorKind =
  | "unboundEffectVariable"
  | "duplicateSchemaSignature"
  | "unusedParameter"
  | "unbindableParameter"
  | "unboundNumericVariable"
  | "limitCountOutOfRange"
  | "limitWithoutPattern"
  | "limitKeyNotInPattern"
  | "limitVariableShared";

/**
 * The scenario's planner options as plain data; `undefined` means "use the library default".
 * `timeoutMs`, `maxIterations`, `maxNodesCreated`, `maxPlanLength` and `maxSelectionRevisits` are
 * non-negative safe integers. `strategy` is `"backward"` when a `schemaRejection` scenario, which
 * calls no planner, names none.
 */
export interface ScenarioOptions {
  readonly strategy: PlanningStrategyName;
  readonly maxGroundSteps: number | undefined;
  readonly maxIterations: number | undefined;
  readonly maxNodesCreated: number | undefined;
  readonly timeoutMs: number | undefined;
  readonly maxPlanLength: number | undefined;
  readonly maxSelectionRevisits: number | undefined;
  readonly branchOverTiedConditions: boolean | undefined;
}

/**
 * What a refusal must name (`corpus/FORMAT.md`, "Expectation kinds"). With a `parameter`, the
 * operator and its parameter that no precondition binds. Without one, a model with numbers: the
 * operator, or with no `operator` the goal.
 */
export interface Refusal {
  readonly operator: string | undefined;
  readonly parameter: string | undefined;
}

/** A scenario's expected outcome, discriminated on `kind`. */
export type Expectation =
  | {
      readonly kind: "plan";
      /** Exact, ordered, ground plan-step facts, when pinned. */
      readonly steps: ReadonlyArray<GroundFact> | undefined;
      readonly length: number | undefined;
      readonly totalCost: Cost | undefined;
      readonly maxTotalCost: Cost | undefined;
      readonly nodesExpanded: number | undefined;
    }
  | { readonly kind: "alreadySatisfied" }
  | {
      readonly kind: "failure";
      readonly failureKind: ExpectedFailureKind;
      readonly ungroundedSchema: string | undefined;
      readonly ungroundedSymbol: string | undefined;
      /** Present exactly alongside `strategyCannotHandleModel`. */
      readonly refusal: Refusal | undefined;
      /**
       * The position in the scenario's `limits` of the limit that the failure must name;
       * `undefined` says that it must name none.
       */
      readonly brokenLimit: number | undefined;
      /**
       * The position in the plan of the step after which the limit broke; `undefined` alongside
       * `limitBroken` says that the start facts break it.
       */
      readonly brokenAtStep: number | undefined;
      readonly nodesExpanded: number | undefined;
    }
  | {
      readonly kind: "schemaRejection";
      /** Non-empty. */
      readonly errorKinds: ReadonlyArray<ExpectedSchemaErrorKind>;
    };

/**
 * One fully parsed and validated scenario file. `schemas` are raw, unregistered
 * {@link OperatorSchema} values: registering them (`SchemaSet.create`) is the runner's job, so a
 * `schemaRejection` scenario's broken schemas still load as data. `initialFacts` keeps the
 * file's order (the runner builds the `State` and derives the candidate orderings from it).
 */
export interface Scenario {
  readonly name: string;
  readonly description: string | undefined;
  readonly initialFacts: ReadonlyArray<GroundFact>;
  readonly schemas: ReadonlyArray<OperatorSchema>;
  /** As raw as `schemas`: a malformed limit is a `schemaRejection` too. */
  readonly limits: ReadonlyArray<Limit>;
  /** The goal: its conditions and its comparisons, each in file order. */
  readonly goal: Goal;
  readonly options: ScenarioOptions;
  readonly expectation: Expectation;
}

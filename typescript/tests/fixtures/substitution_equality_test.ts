import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import type { Result } from "../../src/unification/result.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import {
  Constant,
  keyOf,
  type Term,
  type TermError,
  Variable,
} from "../../src/unification/term.ts";
import { unifyTerms } from "../../src/unification/unify.ts";

const REQUIRED_CASES = [
  "different-shape-same-resolution",
  "same-bindings-different-order",
  "different-variable-sets",
  "unbound-terminals-differ",
  "bound-versus-empty",
  "long-chain-different-shapes",
  "different-constants",
];

interface Entry {
  readonly variable: string;
  readonly term: Record<string, unknown>;
}

interface Case {
  readonly name: string;
  readonly left: ReadonlyArray<Entry>;
  readonly right: ReadonlyArray<Entry>;
  readonly equal: boolean;
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

/** Rejects any property outside `allowed`, so a typo in the fixture cannot pass silently. */
function exactKeys(where: string, value: Record<string, unknown>, allowed: string[]): void {
  for (const key of Object.keys(value)) {
    if (!allowed.includes(key)) throw new Error(`${where}: unknown property '${key}'`);
  }
}

function parseEntries(where: string, value: unknown): Entry[] {
  if (!Array.isArray(value)) throw new Error(`${where}: expected an array`);
  return value.map((raw, index) => {
    const at = `${where}[${index}]`;
    if (!isObject(raw)) throw new Error(`${at}: expected an object`);
    exactKeys(at, raw, ["variable", "term"]);
    if (typeof raw.variable !== "string") throw new Error(`${at}: 'variable' must be a string`);
    if (!isObject(raw.term)) throw new Error(`${at}: 'term' must be an object`);
    return { variable: raw.variable, term: raw.term };
  });
}

function parseFixture(text: string): Case[] {
  const root: unknown = JSON.parse(text);
  if (!isObject(root)) throw new Error("fixture: expected an object");
  exactKeys("fixture", root, ["cases"]);
  if (!Array.isArray(root.cases)) throw new Error("fixture: 'cases' must be an array");
  return root.cases.map((raw, index) => {
    const at = `cases[${index}]`;
    if (!isObject(raw)) throw new Error(`${at}: expected an object`);
    exactKeys(at, raw, ["name", "left", "right", "equal"]);
    if (typeof raw.name !== "string") throw new Error(`${at}: 'name' must be a string`);
    if (typeof raw.equal !== "boolean") throw new Error(`${at}: 'equal' must be a boolean`);
    return {
      name: raw.name,
      left: parseEntries(`${at}.left`, raw.left),
      right: parseEntries(`${at}.right`, raw.right),
      equal: raw.equal,
    };
  });
}

function unwrap<T>(where: string, r: Result<T, TermError>): T {
  if (!r.ok) throw new Error(`${where}: ${r.error.message}`);
  return r.value;
}

function variableFrom(where: string, name: string): Variable {
  return unwrap(where, Variable.create(name));
}

/** Builds a term from the explicitly typed form: exactly one of five keys. */
function termFrom(where: string, term: Record<string, unknown>): Term {
  const keys = Object.keys(term);
  if (keys.length !== 1) throw new Error(`${where}: a term needs exactly one key, got ${keys}`);
  const [key] = keys;
  const value = term[key];
  switch (key) {
    case "variable":
      if (typeof value !== "string") break;
      return variableFrom(where, value);
    case "string":
      if (typeof value !== "string") break;
      return unwrap(where, Constant.string(value));
    case "long":
      if (typeof value !== "number" || !Number.isInteger(value)) break;
      if (!Number.isSafeInteger(value)) {
        throw new Error(
          `${where}: long ${value} is not exactly representable as a JSON number (beyond 2^53)`,
        );
      }
      return Constant.long(BigInt(value));
    case "double":
      if (typeof value !== "number") break;
      return unwrap(where, Constant.double(value));
    case "bool":
      if (typeof value !== "boolean") break;
      return Constant.bool(value);
    default:
      throw new Error(`${where}: unknown term key '${key}'`);
  }
  throw new Error(`${where}: invalid value for term key '${key}'`);
}

/** Builds one side by unifying its entries in order; a failure is a fixture error. */
function buildSide(name: string, side: string, entries: ReadonlyArray<Entry>): Substitution {
  let theta = Substitution.EMPTY;
  entries.forEach((entry, index) => {
    const where = `case '${name}', ${side}[${index}]`;
    const variable = variableFrom(where, entry.variable);
    const term = termFrom(where, entry.term);
    const next = unifyTerms(variable, term, theta);
    if (next === undefined) {
      throw new Error(
        `${where}: unifying ${variable} with ${term} under ${theta} failed; the fixture is malformed`,
      );
    }
    assert.ok(
      keyOf(next.apply(variable)) === keyOf(next.apply(term)),
      `${where}: MGU post-condition violated unifying ${variable} with ${term}`,
    );
    theta = next;
  });
  return theta;
}

const path = `${import.meta.dirname}/../../../fixtures/unification/substitution-equality.json`;
const cases = parseFixture(readFileSync(path, "utf8"));

test("substitution-equality fixture: required cases are present and names are unique", () => {
  assert.ok(cases.length > 0, "the fixture has no cases");
  const names = cases.map((c) => c.name);
  assert.equal(new Set(names).size, names.length, "duplicate case name");
  const missing = REQUIRED_CASES.filter((name) => !names.includes(name));
  assert.deepEqual(missing, [], `fixture is missing required cases ${missing}`);
});

test("substitution-equality fixture: unknown properties are rejected", () => {
  assert.throws(() => parseFixture('{"cases":[],"extra":1}'), /unknown property 'extra'/);
  assert.throws(
    () => parseFixture('{"cases":[{"name":"n","left":[],"right":[],"equal":true,"x":1}]}'),
    /unknown property 'x'/,
  );
  assert.throws(
    () =>
      parseFixture(
        '{"cases":[{"name":"n","left":[{"variable":"x","term":{"string":"a"},"y":1}],' +
          '"right":[],"equal":true}]}',
      ),
    /unknown property 'y'/,
  );
});

test("substitution-equality fixture: term-level problems are fixture errors", () => {
  assert.throws(() => termFrom("w", { string: "a", y: 1 }), /exactly one key/);
  assert.throws(() => termFrom("w", { y: 1 }), /unknown term key 'y'/);
  assert.throws(
    () => termFrom("case 'c'", { long: Number("9007199254740993") }),
    /case 'c': long .*beyond/,
  );
  assert.throws(() => termFrom("w", { long: 1e300 }), /beyond 2\^53/);
});

test("substitution-equality fixture: a malformed side is a fixture error naming the case", () => {
  const bad: Case = {
    name: "malformed",
    left: [
      { variable: "x", term: { string: "a" } },
      { variable: "x", term: { string: "b" } },
    ],
    right: [],
    equal: false,
  };
  assert.throws(() => buildSide(bad.name, "left", bad.left), /case 'malformed', left\[1\]/);
});

test("substitution-equality fixture: every case matches its verdict", async (t) => {
  for (const c of cases) {
    await t.test(c.name, () => {
      const left = buildSide(c.name, "left", c.left);
      const right = buildSide(c.name, "right", c.right);
      assert.equal(
        left.equals(right),
        c.equal,
        `case '${c.name}': expected left ${c.equal ? "==" : "!="} right, ` +
          `but left = ${left} and right = ${right}`,
      );
    });
  }
});

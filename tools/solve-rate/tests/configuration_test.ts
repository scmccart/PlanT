/**
 * `bounds.json` and `configurations.json` (openspec change `solve-rate-yardstick`, design
 * decisions 6 and 14, and `fixtures/solve-rate/README.md`): what is read, what is rejected, and
 * that nothing is planned or written when either breaks a rule. Also that the field names of the
 * real `bounds.json` are option names of `corpus/FORMAT.md`.
 */

import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { test } from "node:test";
import { baselineFixture } from "../src/baseline.ts";
import { parseBounds, parseConfigurations } from "../src/configuration.ts";
import type { FixtureSnapshot } from "../src/fixture.ts";
import { describe, type Violation } from "../src/violation.ts";
import {
  configurationsText,
  DEFAULT_ONLY,
  entry,
  measured,
  WIDE_BOUNDS,
} from "./baseline_support.ts";
import { runOver, snapshotOf } from "./support.ts";

const encoder = new TextEncoder();
/** Bytes that are not UTF-8 text. */
const NOT_UTF8 = Uint8Array.of(0x7b, 0xff, 0xfe, 0x7d);

/** The measured fixture with the top file `name` holding `bytes`, or gone when `undefined`. */
function withFile(name: string, bytes: Uint8Array | string | undefined): FixtureSnapshot {
  const snapshot = snapshotOf(measured());
  const files = snapshot.files.filter((file) => file.name !== name);
  if (bytes !== undefined) {
    files.push({ name, bytes: typeof bytes === "string" ? encoder.encode(bytes) : bytes });
  }
  return { ...snapshot, files };
}

/**
 * Asserts that `baseline` over `snapshot` plans nothing, writes nothing, and exits 1 with one line
 * for each broken rule, each starting as `expected` says.
 */
function assertRejected(snapshot: FixtureSnapshot, expected: readonly string[]): void {
  const result = baselineFixture(snapshot);
  assert.deepEqual(result.runs, []);
  assert.deepEqual(result.writes, []);
  const lines = result.violations.map((violation: Violation) => describe(violation));
  assert.equal(lines.length, expected.length, lines.join("\n"));
  for (const [at, start] of expected.entries()) {
    assert.ok(lines[at].startsWith(start), `${lines[at]}\n  does not start with\n${start}`);
  }
  const ran = runOver(["baseline"], snapshot);
  assert.equal(ran.code, 1);
  assert.deepEqual(ran.writes, []);
  assert.deepEqual(ran.lines.slice(0, -1), lines);
}

test("the sound files are accepted, so each rejection below is for what it changes", () => {
  assert.deepEqual(baselineFixture(snapshotOf(measured())).violations, []);
  assert.deepEqual(parseBounds(encoder.encode(WIDE_BOUNDS)), {
    ok: true,
    value: { maxIterations: 1000, maxNodesCreated: 100000 },
  });
  assert.equal(parseBounds(encoder.encode('{"maxNodesCreated":0,"maxIterations":0}')).ok, true);
  assert.deepEqual(parseConfigurations(encoder.encode(DEFAULT_ONLY)), {
    ok: true,
    value: [{ name: "default", options: {} }],
  });
});

test("the configurations are read in the recorded order with their options", () => {
  const read = parseConfigurations(
    encoder.encode(
      configurationsText(
        entry("default"),
        entry("zed-2", '{ "branchOverTiedConditions": true, "strategy": "backward" }'),
        entry("a", '{ "maxPlanLength": 0 }'),
      ),
    ),
  );
  assert.deepEqual(read, {
    ok: true,
    value: [
      { name: "default", options: {} },
      { name: "zed-2", options: { strategy: "backward", branchOverTiedConditions: true } },
      { name: "a", options: { maxPlanLength: 0 } },
    ],
  });
});

test("a bounds.json that breaks a rule is rejected, and nothing is planned", async (t) => {
  const whole = (field: string): string =>
    `bounds.json: bounds.json: '${field}' is not a whole number of 0 or more`;
  const unknown = "bounds.json: bounds.json holds the property";
  const notObject = "bounds.json: bounds.json is not an object";
  const cases: readonly (readonly [string, Uint8Array | string | undefined, string])[] = [
    ["missing", undefined, "bounds.json: bounds.json is missing"],
    ["not UTF-8", NOT_UTF8, "bounds.json: bounds.json is not UTF-8 text"],
    ["empty", "", "bounds.json: bounds.json does not parse as JSON"],
    ["not JSON", "maxIterations: 1", "bounds.json: bounds.json does not parse as JSON"],
    ["a byte order mark", `\ufeff${WIDE_BOUNDS}`, "bounds.json: bounds.json does not parse"],
    ["a list", "[]", notObject],
    ["a number", "1000", notObject],
    ["null", "null", notObject],
    ["no maxIterations", '{ "maxNodesCreated": 1 }', whole("maxIterations")],
    ["no maxNodesCreated", '{ "maxIterations": 1 }', whole("maxNodesCreated")],
    ["an unknown field", '{ "maxIterations": 1, "maxNodesCreated": 1, "timeoutMs": 1 }', unknown],
    ["a misspelt field", '{ "maxIteration": 1, "maxNodesCreated": 1 }', unknown],
    ["negative", '{ "maxIterations": -1, "maxNodesCreated": 1 }', whole("maxIterations")],
    ["fractional", '{ "maxIterations": 1, "maxNodesCreated": 1.5 }', whole("maxNodesCreated")],
    ["a string", '{ "maxIterations": "1", "maxNodesCreated": 1 }', whole("maxIterations")],
    ["null limit", '{ "maxIterations": 1, "maxNodesCreated": null }', whole("maxNodesCreated")],
    ["too large", '{ "maxIterations": 1e300, "maxNodesCreated": 1 }', whole("maxIterations")],
  ];
  for (const [name, bytes, expected] of cases) {
    await t.test(name, () => assertRejected(withFile("bounds.json", bytes), [expected]));
  }
});

test("a configurations.json that cannot be read is rejected, and nothing is planned", async (t) => {
  const at = "configurations.json: configurations.json";
  const cases: readonly (readonly [string, Uint8Array | string | undefined, string])[] = [
    ["missing", undefined, `${at} is missing`],
    ["not UTF-8", NOT_UTF8, `${at} is not UTF-8 text`],
    ["not JSON", "{", `${at} does not parse as JSON`],
    ["a list", "[]", `${at} is not an object`],
    ["an unknown property", '{ "configurations": [], "x": 1 }', `${at} holds the property 'x'`],
    ["no list", "{}", `${at}: 'configurations' is not a list`],
    ["an entry that is no object", configurationsText("1"), `${at}: entry 1 is not an object`],
    [
      "an unknown entry property",
      configurationsText('{ "name": "default", "options": {}, "x": 1 }'),
      `${at}: entry 1 holds the property 'x'`,
    ],
    ["no name", configurationsText('{ "options": {} }'), `${at}: entry 1 has no 'name'`],
    [
      "no options",
      configurationsText('{ "name": "default" }'),
      `${at}: entry 1 ('default') has no 'options' object`,
    ],
    [
      "options as a list",
      configurationsText(entry("default"), entry("other", "[]")),
      `${at}: entry 2 ('other') has no 'options' object`,
    ],
  ];
  for (const [name, bytes, expected] of cases) {
    await t.test(name, () => assertRejected(withFile("configurations.json", bytes), [expected]));
  }
});

test("each broken configuration rule names the configuration, and the option", async (t) => {
  const file = "configurations.json: ";
  const sets = (name: string, option: string): string =>
    `${file}configuration '${name}' sets option '${option}'`;
  const first = entry("default");
  const other = (options: string): readonly string[] => [first, entry("other", options)];
  const cases: readonly (readonly [string, readonly string[], readonly string[]])[] = [
    ["an empty list", [], [`${file}the list holds no configuration named 'default'`]],
    ["no default", [entry("other")], [`${file}the list holds no configuration named 'default'`]],
    [
      "default not first",
      [entry("other"), first],
      [`${file}configuration 'default' is number 2 in the list, not first`],
    ],
    [
      "default with an option",
      [entry("default", '{ "maxPlanLength": 3 }')],
      [sets("default", "maxPlanLength")],
    ],
    [
      "default with an option set to its default",
      [entry("default", '{ "branchOverTiedConditions": false }')],
      [sets("default", "branchOverTiedConditions")],
    ],
    ["maxIterations", other('{ "maxIterations": 5 }'), [sets("other", "maxIterations")]],
    ["maxNodesCreated", other('{ "maxNodesCreated": 5 }'), [sets("other", "maxNodesCreated")]],
    ["maxGroundSteps", other('{ "maxGroundSteps": 5 }'), [sets("other", "maxGroundSteps")]],
    ["timeoutMs", other('{ "timeoutMs": 5 }'), [sets("other", "timeoutMs")]],
    [
      "candidateOrdering",
      other('{ "candidateOrdering": "reverse" }'),
      [sets("other", "candidateOrdering")],
    ],
    [
      "unknown options",
      other('{ "heuristic": 1, "observer": 1, "signal": 1, "__proto__": 1 }'),
      ["heuristic", "observer", "signal", "__proto__"].map(
        (option) => `${sets("other", option)}, which the port does not have`,
      ),
    ],
    ...['"sideways"', '"forward-fast"', "1", "null"].map(
      (value) =>
        [
          `strategy ${value}`,
          other(`{ "strategy": ${value} }`),
          [`${sets("other", "strategy")}: it takes forward, forwardFast, backward`],
        ] as const,
    ),
    ...["", ', "strategy": "forward"', ', "strategy": "forwardFast"'].map(
      (rest) =>
        [
          `branchOverTiedConditions without backward${rest}`,
          other(`{ "branchOverTiedConditions": true${rest} }`),
          [`${sets("other", "branchOverTiedConditions")}: only the strategy 'backward' reads it`],
        ] as const,
    ),
    ...['"3"', "-1", "1.5", "null", "true"].map(
      (value) =>
        [
          `maxPlanLength ${value}`,
          other(`{ "maxPlanLength": ${value} }`),
          [`${sets("other", "maxPlanLength")}: it takes a whole number of 0 or more`],
        ] as const,
    ),
    ...['"true"', "1", "null"].map(
      (value) =>
        [
          `branchOverTiedConditions ${value}`,
          other(`{ "branchOverTiedConditions": ${value} }`),
          [`${sets("other", "branchOverTiedConditions")}: it takes true or false`],
        ] as const,
    ),
    [
      "a name used twice",
      [first, entry("twin"), entry("twin")],
      [`${file}two configurations are named 'twin'`],
    ],
    ["default twice", [first, first], [`${file}two configurations are named 'default'`, file]],
    ...["Caps", "a_b", "a b", "-a", "a-", "a--b", ""].map(
      (name) =>
        [
          `the name ${JSON.stringify(name)}`,
          [first, entry(name)],
          [`${file}configuration '${name}' has a malformed name`],
        ] as const,
    ),
    [
      "several breaks at once",
      [first, entry("x", '{ "timeoutMs": 1 }'), entry("y", '{ "zzz": 1 }')],
      [sets("x", "timeoutMs"), sets("y", "zzz")],
    ],
  ];
  for (const [name, entries, expected] of cases) {
    await t.test(name, () =>
      assertRejected(withFile("configurations.json", configurationsText(...entries)), expected),
    );
  }
});

test("broken bounds and broken configurations are both reported", () => {
  const snapshot = withFile("bounds.json", undefined);
  const files = snapshot.files.filter((file) => file.name !== "configurations.json");
  assertRejected({ ...snapshot, files }, [
    "bounds.json: bounds.json is missing",
    "configurations.json: configurations.json is missing",
  ]);
});

const ROOT = resolve(import.meta.dirname, "..", "..", "..");

/** The option names in the first column of the "Options" table of `corpus/FORMAT.md`. */
function formatOptionNames(): string[] {
  const text = readFileSync(join(ROOT, "corpus", "FORMAT.md"), "utf8");
  const section = text.split(/^### Options$/m)[1]?.split(/^### /m)[0] ?? "";
  return [...section.matchAll(/^\| `([A-Za-z]+)` \|/gm)].map((match) => match[1]);
}

test("the field names of the real bounds.json are option names of corpus/FORMAT.md", () => {
  const names = formatOptionNames();
  assert.ok(names.includes("timeoutMs") && names.includes("maxPlanLength"), names.join(", "));
  const bytes = readFileSync(join(ROOT, "fixtures", "solve-rate", "bounds.json"));
  const fields = Object.keys(JSON.parse(bytes.toString("utf8")));
  assert.deepEqual([...fields].sort(), ["maxIterations", "maxNodesCreated"]);
  for (const field of fields) assert.ok(names.includes(field), `${field} is not in FORMAT.md`);
  assert.equal(parseBounds(bytes).ok, true);
});

test("the real configurations.json is accepted and holds default", () => {
  const read = parseConfigurations(
    readFileSync(join(ROOT, "fixtures", "solve-rate", "configurations.json")),
  );
  assert.ok(read.ok);
  assert.equal(read.value[0].name, "default");
});

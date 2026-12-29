// Every missing or malformed file fails the run and is named (`fixtures/solve-rate/README.md`,
// "Malformed files fail the run"), each on a scratch copy of the fixture held in memory.

import assert from "node:assert/strict";
import { test } from "node:test";
import { combinations, type FixtureSnapshot, readFixture } from "./fixture.ts";
import { edit, read, scratch, sound } from "./support.ts";

const folder = "borrow-and-return";
const plant = `${folder}/smith.plain.plant`;
const reference = `${folder}/smith.plain.reference.json`;
const baseline = `${folder}/smith.plain.baseline.json`;

const real = (): FixtureSnapshot => scratch("smith.plain");

/** `path` with `from`, which it must hold, replaced by `to`. */
function replaced(path: string, from: string | RegExp, to: string): FixtureSnapshot {
  const snapshot = real();
  const text = read(snapshot, path);
  const changed = text.replace(from, to);
  assert.notEqual(changed, text, `${path} does not hold ${from}`);
  return edit(snapshot, path, changed);
}

interface Case {
  readonly name: string;
  readonly snapshot: () => FixtureSnapshot;
  /** What a fault must say; it includes the file's name. */
  readonly fault: RegExp;
  /** Whether the fixture can still be measured, so that a summary is written. */
  readonly measurable?: boolean;
}

const configurations = (entries: string): FixtureSnapshot =>
  edit(real(), "configurations.json", `{ "configurations": [ ${entries} ] }`);
const byDefault = '{ "name": "default", "options": {} }';
const options = (text: string): FixtureSnapshot =>
  configurations(`${byDefault}, { "name": "other", "options": ${text} }`);

const cases: ReadonlyArray<Case> = [
  {
    name: "bounds missing",
    snapshot: () => edit(real(), "bounds.json", undefined),
    fault: /^bounds\.json: is missing/,
  },
  {
    name: "bounds not JSON",
    snapshot: () => edit(real(), "bounds.json", "{"),
    fault: /^bounds\.json: malformed JSON/,
  },
  {
    name: "bounds with an unknown property",
    snapshot: () => replaced("bounds.json", "{", '{ "timeoutMs": 5,'),
    fault: /^bounds\.json: .*'timeoutMs'/,
  },
  {
    name: "bounds with a repeated property",
    snapshot: () => replaced("bounds.json", "{", '{ "maxIterations": 5,'),
    fault: /^bounds\.json: .*duplicate field/,
  },
  {
    name: "bounds with a fraction",
    snapshot: () => replaced("bounds.json", ', "max', '.0, "max'),
    fault: /^bounds\.json: 'maxIterations' is not a whole number/,
  },
  {
    name: "configurations missing",
    snapshot: () => edit(real(), "configurations.json", undefined),
    fault: /^configurations\.json: is missing/,
  },
  {
    name: "configurations without default",
    snapshot: () => configurations('{ "name": "other", "options": {} }'),
    fault: /^configurations\.json: there is no configuration 'default'/,
  },
  {
    name: "default not first",
    snapshot: () => configurations(`{ "name": "other", "options": {} }, ${byDefault}`),
    fault: /^configurations\.json: configuration 'default' is not first/,
  },
  {
    name: "default with an option",
    snapshot: () =>
      configurations('{ "name": "default", "options": { "branchOverTiedConditions": false } }'),
    fault: /^configurations\.json: .*'default' sets no option/,
  },
  {
    name: "a repeated configuration name",
    snapshot: () => configurations(`${byDefault}, ${byDefault}`),
    fault: /^configurations\.json: configuration 'default' is listed twice/,
  },
  {
    name: "a strategy the port does not have",
    snapshot: () => options('{ "strategy": "sideways" }'),
    fault: /^configurations\.json: configuration 'other', option 'strategy': there is no strategy/,
  },
  ...['"strategy": "forward", ', ""].map((strategy) => ({
    name: `branchOverTiedConditions beside {${strategy}}`,
    snapshot: () => options(`{ ${strategy}"branchOverTiedConditions": true }`),
    fault: /^configurations\.json: .*'branchOverTiedConditions': only the strategy 'backward'/,
  })),
  ...["maxIterations", "maxNodesCreated", "maxGroundSteps", "timeoutMs", "candidateOrdering"].map(
    (option) => ({
      name: `a configuration that sets ${option}`,
      snapshot: () => options(`{ "${option}": 1 }`),
      fault: new RegExp(
        `^configurations\\.json: configuration 'other', option '${option}': no configuration may`,
      ),
    }),
  ),
  {
    name: "an option the port does not have",
    snapshot: () => options('{ "searchDirection": "forward" }'),
    fault: /^configurations\.json: configuration 'other', option 'searchDirection': this port/,
  },
  {
    name: "a configuration with an unknown property",
    snapshot: () => configurations('{ "name": "default", "options": {}, "note": "x" }'),
    fault: /^configurations\.json: .*'note'/,
  },
  {
    name: "a stray file at the top",
    snapshot: () => edit(real(), "notes.txt", "x"),
    fault: /^notes\.txt: /,
    measurable: true,
  },
  {
    name: "a stray file in a type folder",
    snapshot: () => edit(real(), `${folder}/smith.goals`, "x"),
    fault: /^borrow-and-return\/smith\.goals: belongs to no world/,
    measurable: true,
  },
  {
    name: "a reference with no world",
    snapshot: () => edit(real(), `${folder}/other.plain.reference.json`, "{}"),
    fault: /^borrow-and-return\/other\.plain\.reference\.json: belongs to no world/,
    measurable: true,
  },
  {
    name: "a host-strategy result with no world",
    snapshot: () => edit(real(), `${folder}/other.plain.strategies.json`, "{}"),
    fault: /^borrow-and-return\/other\.plain\.strategies\.json: belongs to no world/,
    measurable: true,
  },
  {
    name: "a folder in a type folder",
    snapshot: () => {
      const snapshot = real();
      return { ...snapshot, folders: [{ ...snapshot.folders[0], folders: ["deep"] }] };
    },
    fault: /^borrow-and-return\/deep\/: /,
    measurable: true,
  },
  {
    name: "a fixture with no world",
    snapshot: () => ({ ...real(), folders: [] }),
    fault: /holds no world/,
  },
  {
    name: "a world that does not load",
    snapshot: () => edit(real(), plant, "nonsense("),
    fault: /^borrow-and-return\/smith\.plain\.plant: does not load/,
  },
  {
    name: "a world with no goal",
    snapshot: () => edit(real(), plant, "a.\n"),
    fault: /^borrow-and-return\/smith\.plain\.plant: has no goal/,
  },
  {
    name: "a world with an unnamed goal",
    snapshot: () => edit(real(), plant, "a.\n?- a.\n"),
    fault: /^borrow-and-return\/smith\.plain\.plant: holds an unnamed goal/,
  },
  {
    name: "a pool goal with two conditions",
    snapshot: () => edit(real(), plant, "a.\ng ?- a, b.\n"),
    fault: /^borrow-and-return\/smith\.plain\.plant: pool goal 'g' does not have exactly one/,
  },
  {
    name: "a variable in two pool goals",
    snapshot: () => edit(real(), plant, "a(x).\ng ?- a(?t).\nh ?- b(?t).\n"),
    fault: /^borrow-and-return\/smith\.plain\.plant: variable '\?t' is in the pool goals 'g'/,
  },
  {
    name: "a world without its reference",
    snapshot: () => edit(real(), reference, undefined),
    fault: /^borrow-and-return\/smith\.plain\.reference\.json: is missing/,
  },
  {
    name: "a reference of another world",
    snapshot: () => replaced(reference, '"smith.plain"', '"kitchen.plain"'),
    fault: /^borrow-and-return\/smith\.plain\.reference\.json: 'world' is 'kitchen\.plain'/,
  },
  {
    name: "a reference with an unknown property",
    snapshot: () => replaced(reference, "{", '{ "note": 1,'),
    fault: /^borrow-and-return\/smith\.plain\.reference\.json: .*'note'/,
  },
  {
    name: "an impossible goal with a least cost",
    snapshot: () =>
      replaced(reference, '"answer": "impossible"', '"answer": "impossible", "leastCost": 1'),
    fault: /^borrow-and-return\/smith\.plain\.reference\.json: .*'leastCost'/,
  },
  {
    name: "an unknown answer",
    snapshot: () => replaced(reference, '"impossible"', '"unknown"'),
    fault: /^borrow-and-return\/smith\.plain\.reference\.json: .*answers 'unknown'/,
  },
  {
    name: "a reference that lacks a measured goal",
    snapshot: () => replaced(reference, /\n {4}\{ "goal": [^\n]*\},/, ""),
    fault: /^borrow-and-return\/smith\.plain\.reference\.json: does not hold one answer/,
  },
  {
    name: "a world without its baseline",
    snapshot: () => edit(real(), baseline, undefined),
    fault: /^borrow-and-return\/smith\.plain\.baseline\.json: is missing/,
    measurable: true,
  },
  {
    name: "a baseline of another world",
    snapshot: () => replaced(baseline, '"smith.plain"', '"kitchen.plain"'),
    fault: /^borrow-and-return\/smith\.plain\.baseline\.json: 'world' is 'kitchen\.plain'/,
    measurable: true,
  },
  {
    name: "a baseline with an unknown property",
    snapshot: () => replaced(baseline, "{", '{ "note": 1,'),
    fault: /^borrow-and-return\/smith\.plain\.baseline\.json: .*'note'/,
    measurable: true,
  },
  {
    name: "a baseline that lacks a recorded configuration",
    snapshot: () => options("{}"),
    fault: /baseline\.json: world 'smith\.plain' has no entry for configuration 'other'/,
    measurable: true,
  },
  {
    name: "a baseline entry for an unrecorded configuration",
    snapshot: () => replaced(baseline, '"default": [', '"other": [],\n  "default": ['),
    fault: /baseline\.json: world 'smith\.plain' has an entry for configuration 'other'/,
    measurable: true,
  },
  {
    name: "a baseline goal the world does not measure",
    snapshot: () => replaced(baseline, '"default": [', '"default": [\n    ["nothing"],'),
    fault: /baseline\.json: .*\["nothing"\], which is not a measured goal/,
    measurable: true,
  },
  {
    name: "a baseline goal listed twice",
    snapshot: () => replaced(baseline, /(\n {4}\[[^\n]*\],)/, "$1$1"),
    fault: /baseline\.json: .* twice/,
    measurable: true,
  },
];

test("solve-rate/fixture/a malformed file fails the run and is named", async (t) => {
  for (const { name, snapshot, fault, measurable = false } of cases) {
    await t.test(name, () => {
      const reading = readFixture(snapshot());
      assert.ok(
        reading.faults.some((found) => fault.test(found)),
        `no fault matches ${fault}: ${JSON.stringify(reading.faults)}`,
      );
      assert.equal(reading.measurement !== undefined, measurable);
    });
  }
});

test("solve-rate/fixture/the whole fixture reads with no fault", () => {
  const worlds = sound(
    scratch(
      ...["lumberjack", "kitchen", "smith", "blocks", "courier", "keys", "tactics-m", "tactics-l"],
    ),
  ).worlds;
  assert.equal(worlds.length, 22);
});

test("solve-rate/fixture/measured goals are every one, two, or three of the pool", () => {
  assert.deepEqual(combinations(3), [[0], [1], [2], [0, 1], [0, 2], [1, 2], [0, 1, 2]]);
  assert.equal(combinations(4).length, 14);
});

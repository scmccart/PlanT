/**
 * Shared test support for the solve-rate tool: small worlds whose answers are worked out by hand
 * in the comment above each, an in-memory fixture built from them, and an `Io` that records what
 * the tool reads, writes, and prints.
 *
 * Nothing here is read from `fixtures/solve-rate/`. Every expected answer and every expected byte
 * is written out below, from the design (openspec change `solve-rate-yardstick`, decisions 4 and
 * 5), and never taken from the tool's own output.
 *
 * @module
 */

import assert from "node:assert/strict";
import { language, type unification } from "../../../typescript/src/mod.ts";
import { type Io, run } from "../main.ts";
import type { FixtureFile, FixtureSnapshot, TypeFolder } from "../src/fixture.ts";
import { World } from "../src/world.ts";

function lines(...text: readonly string[]): string {
  return `${text.join("\n")}\n`;
}

/**
 * A reference file around goal lines written by hand: the layout of design decision 5 (two-space
 * indentation, `world`, `reachableStates`, `goals` in that order, one goal to a line, LF, and a
 * newline at the end). The layout itself is pinned by the byte-for-byte constants above and by
 * the reference tests; this only saves repeating it.
 */
export function referenceText(
  world: string,
  reachableStates: number,
  ...goals: readonly string[]
): string {
  return lines(
    "{",
    `  "world": "${world}",`,
    `  "reachableStates": ${reachableStates},`,
    '  "goals": [',
    ...goals.map((goal, position) => `    ${goal}${position < goals.length - 1 ? "," : ""}`),
    "  ]",
    "}",
  );
}

/**
 * ERRANDS, the plain model. Exactly one `at` fact holds at a time.
 *
 * | State | Reached by | Least cost |
 * |---|---|---|
 * | `at(home)` | start | 0 |
 * | `at(park)` | Walk (default cost 1) | 1 |
 * | `at(shop)` | Taxi, 10; or Walk then Stroll, 1 + 2 | 3 |
 * | `at(shop), bread` | Buy from the shop, 3 + 4 | 7 |
 *
 * Nothing leaves the shop and nothing removes bread, so there are 4 reachable states. Taxi is
 * written first, so the shop is first found at 10 and found again at 3 afterwards.
 */
export const ERRANDS_PLAIN: string = lines(
  "at(home).",
  "operator Taxi cost 10 needs at(home) adds at(shop) drops at(home).",
  "operator Walk needs at(home) adds at(park) drops at(home).",
  "operator Stroll cost 2 needs at(park) adds at(shop) drops at(park).",
  "operator Buy cost 4 needs at(shop) adds bread.",
  "shop ?- at(shop).",
  "home ?- at(home).",
  "fed ?- bread.",
);

/**
 * The reference file of {@link ERRANDS_PLAIN}, byte for byte. Pool `shop, home, fed` gives the
 * measured goals by size and then by pool position. From the table above: `shop` 3, `home` holds
 * at the start, `fed` 7; `shop` and `fed` together are the last state, 7; anything with `home` and
 * another place or bread needs `at(home)` in a state that has left home, which is none.
 */
export const ERRANDS_PLAIN_REFERENCE: string = lines(
  "{",
  '  "world": "errands.plain",',
  '  "reachableStates": 4,',
  '  "goals": [',
  '    { "goal": ["shop"], "answer": "solvable", "leastCost": 3 },',
  '    { "goal": ["home"], "answer": "holdsAtStart" },',
  '    { "goal": ["fed"], "answer": "solvable", "leastCost": 7 },',
  '    { "goal": ["shop", "home"], "answer": "impossible" },',
  '    { "goal": ["shop", "fed"], "answer": "solvable", "leastCost": 7 },',
  '    { "goal": ["home", "fed"], "answer": "impossible" },',
  '    { "goal": ["shop", "home", "fed"], "answer": "impossible" }',
  "  ]",
  "}",
);

/**
 * ERRANDS with the walk folded into one step, and the pool written in another order. States:
 * `at(home)` 0, `at(shop)` 2, `at(shop), bread` 2 + 4 = 6; 3 reachable. Every goal has the same
 * kind of answer as in the plain model and a lower least cost.
 */
export const ERRANDS_FOLDED: string = lines(
  "at(home).",
  "operator Hop cost 2 needs at(home) adds at(shop) drops at(home).",
  "operator Buy cost 4 needs at(shop) adds bread.",
  "fed ?- bread.",
  "shop ?- at(shop).",
  "home ?- at(home).",
);

/** The reference file of {@link ERRANDS_FOLDED}, byte for byte, in its own pool order. */
export const ERRANDS_FOLDED_REFERENCE: string = lines(
  "{",
  '  "world": "errands.folded",',
  '  "reachableStates": 3,',
  '  "goals": [',
  '    { "goal": ["fed"], "answer": "solvable", "leastCost": 6 },',
  '    { "goal": ["shop"], "answer": "solvable", "leastCost": 2 },',
  '    { "goal": ["home"], "answer": "holdsAtStart" },',
  '    { "goal": ["fed", "shop"], "answer": "solvable", "leastCost": 6 },',
  '    { "goal": ["fed", "home"], "answer": "impossible" },',
  '    { "goal": ["shop", "home"], "answer": "impossible" },',
  '    { "goal": ["fed", "shop", "home"], "answer": "impossible" }',
  "  ]",
  "}",
);

/**
 * ERRANDS with bread delivered to the door: a different problem under the same name. Order adds
 * bread without leaving home, so `home` and `fed` hold together at cost 5, which the plain model
 * says is impossible. Every other shared goal keeps its kind: `fed` is solvable (5), `shop`
 * solvable (3), `shop, fed` solvable (7), and `shop, home` and all three stay impossible. The pool
 * is in the folded model's order, so a goal is matched by its set of names.
 */
export const ERRANDS_DELIVERY: string = lines(
  "at(home).",
  "operator Taxi cost 10 needs at(home) adds at(shop) drops at(home).",
  "operator Walk needs at(home) adds at(park) drops at(home).",
  "operator Stroll cost 2 needs at(park) adds at(shop) drops at(park).",
  "operator Buy cost 4 needs at(shop) adds bread.",
  "operator Order cost 5 needs at(home) adds bread.",
  "fed ?- bread.",
  "shop ?- at(shop).",
  "home ?- at(home).",
);

/**
 * The reference file of {@link ERRANDS_DELIVERY}, byte for byte. Six states, by cost: `home` 0,
 * `park` 1, `shop` 3 (Walk, Stroll), `home + bread` 5 (Order), `park + bread` 6 (Order, Walk), and
 * `shop + bread` 7 (Walk, Stroll, Buy; Order, Walk, Stroll would be 8, Order, Taxi 15). Pool
 * `fed, shop, home`: `fed` 5, `shop` 3, `home` at the start, `fed, shop` 7, `fed, home` 5 (the
 * state `home + bread`), and any goal with `shop` and `home` is impossible.
 */
export const ERRANDS_DELIVERY_REFERENCE: string = referenceText(
  "errands.delivery",
  6,
  '{ "goal": ["fed"], "answer": "solvable", "leastCost": 5 }',
  '{ "goal": ["shop"], "answer": "solvable", "leastCost": 3 }',
  '{ "goal": ["home"], "answer": "holdsAtStart" }',
  '{ "goal": ["fed", "shop"], "answer": "solvable", "leastCost": 7 }',
  '{ "goal": ["fed", "home"], "answer": "solvable", "leastCost": 5 }',
  '{ "goal": ["shop", "home"], "answer": "impossible" }',
  '{ "goal": ["fed", "shop", "home"], "answer": "impossible" }',
);

/**
 * ERRANDS starting with bread in the house. `fed` holds at the start (the plain model says
 * solvable), and so does `home, fed` (the plain model says impossible). `shop` stays solvable,
 * `shop, fed` solvable, and `shop, home` and all three impossible.
 */
export const ERRANDS_STOCKED: string = lines("bread.", ERRANDS_PLAIN.trimEnd());

/**
 * The reference file of {@link ERRANDS_STOCKED}, byte for byte. Three states, all with bread
 * (Buy adds what is there): `home` 0, `park` 1, `shop` 3. Pool `shop, home, fed`: `shop` 3, `home`
 * and `fed` at the start, `shop, home` impossible, `shop, fed` 3, `home, fed` at the start, and
 * all three impossible.
 */
export const ERRANDS_STOCKED_REFERENCE: string = referenceText(
  "errands.stocked",
  3,
  '{ "goal": ["shop"], "answer": "solvable", "leastCost": 3 }',
  '{ "goal": ["home"], "answer": "holdsAtStart" }',
  '{ "goal": ["fed"], "answer": "holdsAtStart" }',
  '{ "goal": ["shop", "home"], "answer": "impossible" }',
  '{ "goal": ["shop", "fed"], "answer": "solvable", "leastCost": 3 }',
  '{ "goal": ["home", "fed"], "answer": "holdsAtStart" }',
  '{ "goal": ["shop", "home", "fed"], "answer": "impossible" }',
);

/**
 * {@link ERRANDS_DELIVERY} without the pool goal `home`. The only goal the delivery changes is
 * `home, fed`, and this model does not have it, so every goal it shares with the plain model
 * agrees: `shop` solvable, `fed` solvable, `shop, fed` solvable.
 */
export const ERRANDS_BLIND: string = lines(
  "at(home).",
  "operator Taxi cost 10 needs at(home) adds at(shop) drops at(home).",
  "operator Walk needs at(home) adds at(park) drops at(home).",
  "operator Stroll cost 2 needs at(park) adds at(shop) drops at(park).",
  "operator Buy cost 4 needs at(shop) adds bread.",
  "operator Order cost 5 needs at(home) adds bread.",
  "shop ?- at(shop).",
  "fed ?- bread.",
);

/**
 * The reference file of {@link ERRANDS_BLIND}, byte for byte: the six states of the delivery
 * model, and pool `shop, fed`: `shop` 3, `fed` 5, `shop, fed` 7.
 */
export const ERRANDS_BLIND_REFERENCE: string = referenceText(
  "errands.blind",
  6,
  '{ "goal": ["shop"], "answer": "solvable", "leastCost": 3 }',
  '{ "goal": ["fed"], "answer": "solvable", "leastCost": 5 }',
  '{ "goal": ["shop", "fed"], "answer": "solvable", "leastCost": 7 }',
);

/**
 * LAMP, the plain model: `off`, and Switch (cost 2) gives `on` and takes `off`. Two states, `off`
 * at 0 and `on` at 2. Pool `lit, dark`.
 */
export const LAMP_PLAIN: string = lines(
  "off.",
  "operator Switch cost 2 needs off adds on drops off.",
  "lit ?- on.",
  "dark ?- off.",
);

/** The reference file of {@link LAMP_PLAIN}: `lit` 2, `dark` at the start, both together impossible. */
export const LAMP_PLAIN_REFERENCE: string = referenceText(
  "lamp.plain",
  2,
  '{ "goal": ["lit"], "answer": "solvable", "leastCost": 2 }',
  '{ "goal": ["dark"], "answer": "holdsAtStart" }',
  '{ "goal": ["lit", "dark"], "answer": "impossible" }',
);

/**
 * LAMP with `lit` meaning another condition: `bright`, which Switch also adds. The answers are the
 * plain model's, so the only fault is that the pool name `lit` carries `bright` and not `on`.
 */
export const LAMP_BRIGHT: string = lines(
  "off.",
  "operator Switch cost 2 needs off adds on, bright drops off.",
  "lit ?- bright.",
  "dark ?- off.",
);

/** The reference file of {@link LAMP_BRIGHT}: two states, and the answers of the plain model. */
export const LAMP_BRIGHT_REFERENCE: string = referenceText(
  "lamp.bright",
  2,
  '{ "goal": ["lit"], "answer": "solvable", "leastCost": 2 }',
  '{ "goal": ["dark"], "answer": "holdsAtStart" }',
  '{ "goal": ["lit", "dark"], "answer": "impossible" }',
);

/** BOX, the plain model: Open (cost 3) turns `box(a)` into `open(a)`. Two states, pool `anyOpen`. */
export const BOX_PLAIN: string = lines(
  "box(a).",
  "operator Open(?b) cost 3 needs box(?b) adds open(?b) drops box(?b).",
  "anyOpen ?- open(?x).",
);

/** The reference file of {@link BOX_PLAIN}: `anyOpen` is solvable at 3. */
export const BOX_PLAIN_REFERENCE: string = referenceText(
  "box.plain",
  2,
  '{ "goal": ["anyOpen"], "answer": "solvable", "leastCost": 3 }',
);

/** BOX with the pool's variable named `?y`: the same meaning, and a different condition. */
export const BOX_RENAMED: string = lines(
  "box(a).",
  "operator Open(?b) cost 3 needs box(?b) adds open(?b) drops box(?b).",
  "anyOpen ?- open(?y).",
);

/** The reference file of {@link BOX_RENAMED}: the answers of {@link BOX_PLAIN}. */
export const BOX_RENAMED_REFERENCE: string = referenceText(
  "box.renamed",
  2,
  '{ "goal": ["anyOpen"], "answer": "solvable", "leastCost": 3 }',
);

/**
 * NAPS: a goal reached only by steps of cost zero. States: `asleep` (start), `awake` after Wake,
 * `awake, standing` after Stand; Stand again changes nothing. 3 reachable, all at cost 0.
 * `up` does not hold at the start and is reached at cost 0. `rested` holds at the start. No state
 * holds both.
 */
export const NAPS_PLAIN: string = lines(
  "asleep.",
  "operator Wake cost 0 needs asleep adds awake drops asleep.",
  "operator Stand cost 0 needs awake adds standing.",
  "up ?- standing.",
  "rested ?- asleep.",
);

/** The reference file of {@link NAPS_PLAIN}, byte for byte. */
export const NAPS_PLAIN_REFERENCE: string = lines(
  "{",
  '  "world": "naps.plain",',
  '  "reachableStates": 3,',
  '  "goals": [',
  '    { "goal": ["up"], "answer": "solvable", "leastCost": 0 },',
  '    { "goal": ["rested"], "answer": "holdsAtStart" },',
  '    { "goal": ["up", "rested"], "answer": "impossible" }',
  "  ]",
  "}",
);

/**
 * LUMBER. Each tree is standing, a log, or burnt, and moves only forward; `fire` holds exactly
 * when some tree is burnt; `axe` never changes. So a state is one stage for each of two trees:
 * 3 x 3 = 9 reachable states. The trees do not interact, so a state's least cost is the sum of
 * its trees' costs:
 *
 * | Tree | Log | Burnt |
 * |---|---|---|
 * | oak | Chop, 3 | 3 + 2 = 5 |
 * | elm | Saw, 1 (Chop would be 3) | 1 + 2 = 3 |
 */
export const LUMBER: string = lines(
  "tree(oak).",
  "tree(elm).",
  "axe.",
  "operator Chop(?t) cost 3 needs tree(?t), axe adds log(?t) drops tree(?t).",
  "operator Saw needs tree(elm) adds log(elm) drops tree(elm).",
  "operator Burn(?t) cost 2 needs log(?t) adds fire drops log(?t).",
  "armed ?- axe.",
  "anyLog ?- log(?a).",
  "oakLog ?- log(oak).",
  "warm ?- fire.",
  "pine ?- log(pine).",
);

/**
 * WHEELS: three wheels that each step along `a0 .. a4` and do not interact, so there are
 * 5 x 5 x 5 = 125 reachable states and a state's least cost is the sum over its wheels. One
 * wheel's least cost to each position: `a1` 2, `a2` 4, `a3` 5 (Jump; three steps would be 6),
 * `a4` 5 + 2 = 7 (four steps would be 8). Here the cheap way is the one found first, so no state
 * is ever reached again at a lower cost: {@link ERRANDS_PLAIN} and {@link LUMBER} cover that.
 */
export const WHEELS: string = lines(
  "next(a0, a1).",
  "next(a1, a2).",
  "next(a2, a3).",
  "next(a3, a4).",
  "pos(w0, a0).",
  "pos(w1, a0).",
  "pos(w2, a0).",
  "operator Jump(?w) cost 5 needs pos(?w, a0) adds pos(?w, a3) drops pos(?w, a0).",
  "operator Step(?w, ?a, ?b) cost 2",
  "    needs pos(?w, ?a), next(?a, ?b)",
  "    adds pos(?w, ?b)",
  "    drops pos(?w, ?a).",
  "first ?- pos(w0, a4).",
  "second ?- pos(w1, a3).",
  "third ?- pos(w2, a2).",
  "anyEnd ?- pos(?w, a4).",
);

/** A README whose `## Types` table lists `types`, in the shape `check` reads. */
export function readmeListing(types: readonly string[]): string {
  return lines(
    "# A scratch fixture",
    "",
    "## Types",
    "",
    "| Type | What kind of problem it is |",
    "|---|---|",
    ...types.map((type) => `| \`${type}\` | A sentence about ${type}. |`),
    "",
    "## Worlds",
  );
}

/** The files of one folder, by name. */
export type Files = Readonly<Record<string, string>>;

/** A fixture folder as text: its top-level files and the files of each type folder. */
export interface Layout {
  /** The files at the top of the fixture. */
  readonly top: Files;
  /** Each type folder's files. */
  readonly types: Readonly<Record<string, Files>>;
}

const encoder = new TextEncoder();

function filesOf(files: Files): FixtureFile[] {
  return Object.entries(files).map(([name, text]) => ({ name, bytes: encoder.encode(text) }));
}

/** One type folder of a snapshot, holding `files` and the nested folders `folders`. */
export function typeFolder(
  name: string,
  files: Files,
  folders: readonly string[] = [],
): TypeFolder {
  return { name, files: filesOf(files), folders };
}

/** The snapshot the tool's shell would read from a folder laid out as `layout`. */
export function snapshotOf(layout: Layout): FixtureSnapshot {
  return {
    files: filesOf(layout.top),
    folders: Object.entries(layout.types).map(([name, files]) => typeFolder(name, files)),
  };
}

/**
 * A fixture that keeps every rule: two types, three worlds with their hand-written references,
 * two models of one problem that differ only in least costs, and a baseline beside its world.
 */
export const SOUND: Layout = {
  top: { "README.md": readmeListing(["errand-type", "rest-type"]) },
  types: {
    "errand-type": {
      "errands.plain.plant": ERRANDS_PLAIN,
      "errands.plain.reference.json": ERRANDS_PLAIN_REFERENCE,
      "errands.plain.baseline.json":
        '{ "world": "errands.plain", "solved": {\n  "default": []\n} }\n',
      "errands.folded.plant": ERRANDS_FOLDED,
      "errands.folded.reference.json": ERRANDS_FOLDED_REFERENCE,
    },
    "rest-type": {
      "naps.plain.plant": NAPS_PLAIN,
      "naps.plain.reference.json": NAPS_PLAIN_REFERENCE,
    },
  },
};

/** `layout` with the files of `type` replaced by `change` of them; a new type is added. */
export function withType(layout: Layout, type: string, change: (files: Files) => Files): Layout {
  return { ...layout, types: { ...layout.types, [type]: change(layout.types[type] ?? {}) } };
}

/** `files` without the file `name`. */
export function without(files: Files, name: string): Files {
  return Object.fromEntries(Object.entries(files).filter(([other]) => other !== name));
}

/** `layout` with its top-level files replaced by `change` of them. */
export function withTop(layout: Layout, change: (files: Files) => Files): Layout {
  return { ...layout, top: change(layout.top) };
}

/** One file the tool wrote through its `Io`. */
export interface RecordedWrite {
  /** The path handed to `writeFile`. */
  readonly path: string;
  /** The bytes, decoded as UTF-8 (a byte that is not UTF-8 text fails the test). */
  readonly text: string;
  /** The bytes as written. */
  readonly bytes: Uint8Array;
}

/** An `Io` over an in-memory fixture, and everything the tool did through it. */
export interface Recording {
  /** The `Io` to hand to `run`. */
  readonly io: Io;
  /** Every folder `readFixture` was asked for, in order. */
  readonly reads: string[];
  /** Every file written, in order. */
  readonly writes: RecordedWrite[];
  /** Every line printed, in order. */
  readonly lines: string[];
}

/**
 * An `Io` that serves `fixture` for any folder (or reports the folder unreadable when it is
 * `undefined`) and `texts` by path, and records folder reads, writes, and printed lines. It
 * touches no disk.
 */
export function recordingIo(fixture: FixtureSnapshot | undefined, texts: Files = {}): Recording {
  const reads: string[] = [];
  const writes: RecordedWrite[] = [];
  const printed: string[] = [];
  const decoder = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });
  const io: Io = {
    readFixture: (root: string): FixtureSnapshot | undefined => {
      reads.push(root);
      return fixture;
    },
    readText: (path: string): string | undefined => texts[path],
    writeFile: (path: string, bytes: Uint8Array): void => {
      writes.push({ path, text: decoder.decode(bytes), bytes: Uint8Array.from(bytes) });
    },
    out: (line: string): void => {
      printed.push(line);
    },
  };
  return { io, reads, writes, lines: printed };
}

/** Loads `text` as a world, failing the test with the faults when it is rejected. */
export function loadWorld(text: string): World {
  const loaded = World.load(text);
  if (!loaded.ok) assert.fail(`the world was rejected: ${JSON.stringify(loaded.error)}`);
  return loaded.value;
}

/**
 * The conditions of the goal `conditions`, written in the language: `log(?x), tree(?x)`. For
 * goals a pool cannot hold, such as two conditions that share a variable.
 */
export function conditionsOf(conditions: string): readonly unification.Fact[] {
  const loaded = language.load(`asked ?- ${conditions}.`);
  if (!loaded.ok) assert.fail(`the goal does not load: ${loaded.error.errors.join("; ")}`);
  return loaded.value.goals[0].goal.conditions;
}

/** The conditions of the measured goal that combines the pool goals `names` of `world`. */
export function poolConditions(world: World, names: readonly string[]): unification.Fact[] {
  return names.map((name) => {
    const found = world.pool.find((goal) => goal.name === name);
    if (found === undefined) assert.fail(`the pool has no goal named '${name}'`);
    return found.condition;
  });
}

/** What `run` returned over an in-memory fixture, and everything the tool did through its `Io`. */
export interface RunResult extends Recording {
  /** The exit code. */
  readonly code: number;
}

/**
 * Runs the tool over `args` with the fixture `snapshot` and the documents `texts` behind its `Io`.
 * It touches no disk.
 */
export function runOver(
  args: readonly string[],
  snapshot: FixtureSnapshot | undefined,
  texts: Files = {},
): RunResult {
  const recording = recordingIo(snapshot, texts);
  const code = run(args, recording.io);
  return { ...recording, code };
}

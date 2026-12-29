/**
 * The `reference` command (design decisions 3, 4, and 5): it writes the bytes of a sound world's
 * reference, writes nothing for a broken world, deletes nothing, and is repeatable.
 */

import assert from "node:assert/strict";
import { join, relative, sep } from "node:path";
import { test } from "node:test";
import { checkFixture, regenerate } from "../src/fixture.ts";
import {
  ERRANDS_FOLDED_REFERENCE,
  ERRANDS_PLAIN_REFERENCE,
  type Files,
  type Layout,
  LUMBER,
  NAPS_PLAIN_REFERENCE,
  readmeListing,
  type RecordedWrite,
  runOver,
  SOUND,
  snapshotOf,
  withTop,
  withType,
} from "./support.ts";

const ROOT = "scratch-fixture";

/** SOUND with no recorded reference at all, and its baseline left where it is. */
const WITHOUT_REFERENCES: Layout = {
  ...SOUND,
  types: Object.fromEntries(
    Object.entries(SOUND.types).map(([type, files]) => [
      type,
      Object.fromEntries(
        Object.entries(files).filter(([name]) => !name.endsWith(".reference.json")),
      ),
    ]),
  ),
};

/** `layout` with the files `writes` wrote, as `reference` over `ROOT` would have left them. */
function afterWriting(layout: Layout, writes: readonly RecordedWrite[]): Layout {
  let next = layout;
  for (const write of writes) {
    const [type, name] = relative(ROOT, write.path).split(sep);
    next = withType(next, type, (files: Files) => ({ ...files, [name]: write.text }));
  }
  return next;
}

/** The path `reference` hands to `writeFile` for `file` of `type`. */
function pathOf(type: string, file: string): string {
  return join(ROOT, type, file);
}

/** A fixture whose one type, `one-type`, holds the one world `w.plain` of `text`. */
function oneWorld(text: string, files: Files = {}): Layout {
  return {
    top: { "README.md": readmeListing(["one-type"]) },
    types: { "one-type": { "w.plain.plant": text, ...files } },
  };
}

test("reference writes the bytes of each sound world's reference, and says what it wrote", () => {
  const result = runOver(["reference", ROOT], snapshotOf(WITHOUT_REFERENCES));
  assert.equal(result.code, 0);
  assert.deepEqual(result.reads, [ROOT]);

  // Compared as a set of (path, text): which file comes first is not part of the contract.
  const written = new Map(result.writes.map((write) => [write.path, write.text]));
  assert.equal(written.size, 3);
  assert.equal(
    written.get(pathOf("errand-type", "errands.plain.reference.json")),
    ERRANDS_PLAIN_REFERENCE,
  );
  assert.equal(
    written.get(pathOf("errand-type", "errands.folded.reference.json")),
    ERRANDS_FOLDED_REFERENCE,
  );
  assert.equal(written.get(pathOf("rest-type", "naps.plain.reference.json")), NAPS_PLAIN_REFERENCE);

  assert.deepEqual([...result.lines].sort(), [
    "3 worlds: wrote 3 reference files, 0 unchanged, 0 broken rules",
    "wrote errand-type/errands.folded.reference.json",
    "wrote errand-type/errands.plain.reference.json",
    "wrote rest-type/naps.plain.reference.json",
  ]);
});

test("the bytes are UTF-8 with LF line endings and no byte-order mark", () => {
  const { writes } = runOver(["reference", ROOT], snapshotOf(WITHOUT_REFERENCES));
  assert.equal(writes.length, 3);
  for (const { bytes, path } of writes) {
    assert.equal(bytes[0], 0x7b, `${path} does not start with {`);
    assert.ok(!bytes.includes(0x0d), `${path} holds a carriage return`);
    assert.equal(bytes.at(-1), 0x0a, `${path} does not end with a newline`);
    assert.notEqual(bytes.at(-2), 0x0a, `${path} ends with a blank line`);
    assert.deepEqual(
      new TextEncoder().encode(new TextDecoder("utf-8", { fatal: true }).decode(bytes)),
      bytes,
    );
  }
});

test("the layout: fields in order, two-space indentation, each goal on one line", () => {
  // Lumber has a pool of five, so 25 goals: the layout is read from a larger file than the
  // byte-for-byte cases above. Its answers are worked out in oracle_test.ts.
  const { writes } = runOver(["reference", ROOT], snapshotOf(oneWorld(LUMBER)));
  assert.equal(writes.length, 1);
  const text = writes[0].text;
  const rows = text.split("\n");

  assert.equal(rows[0], "{");
  assert.equal(rows[1], '  "world": "w.plain",');
  assert.equal(rows[2], '  "reachableStates": 9,');
  assert.equal(rows[3], '  "goals": [');
  assert.equal(rows[29], "  ]");
  assert.equal(rows[30], "}");
  assert.equal(rows[31], "");
  assert.equal(rows.length, 32);

  // 25 goal lines, rows 4 to 28, each indented four spaces, one goal, a comma on all but the last.
  const goal =
    /^ {4}\{ "goal": \[("\w+"(, "\w+")*)\], "answer": "(solvable|impossible|holdsAtStart)"(, "leastCost": \d+)? \}(,?)$/;
  for (let row = 4; row <= 28; row++) {
    const match = goal.exec(rows[row]);
    assert.ok(match, `row ${row}: ${rows[row]}`);
    assert.equal(match[5], row < 28 ? "," : "");
  }

  // The same file parses, with its fields in the order written, and `leastCost` only on solvable.
  const parsed = JSON.parse(text) as {
    world: string;
    reachableStates: number;
    goals: { goal: string[]; answer: string; leastCost?: number }[];
  };
  assert.deepEqual(Object.keys(parsed), ["world", "reachableStates", "goals"]);
  for (const entry of parsed.goals) {
    assert.equal(entry.answer === "solvable", entry.leastCost !== undefined);
    assert.deepEqual(
      Object.keys(entry),
      entry.answer === "solvable" ? ["goal", "answer", "leastCost"] : ["goal", "answer"],
    );
  }

  // Lumber's pool is armed, anyLog, oakLog, warm, pine. By hand: the first goal and a later one.
  assert.deepEqual(parsed.goals[0], { goal: ["armed"], answer: "holdsAtStart" });
  assert.deepEqual(parsed.goals[1], { goal: ["anyLog"], answer: "solvable", leastCost: 1 });
  assert.deepEqual(parsed.goals[4], { goal: ["pine"], answer: "impossible" });
  assert.deepEqual(parsed.goals[24], { goal: ["oakLog", "warm", "pine"], answer: "impossible" });
});

test("generating twice gives the same bytes", () => {
  const first = runOver(["reference", ROOT], snapshotOf(WITHOUT_REFERENCES));
  const second = runOver(["reference", ROOT], snapshotOf(WITHOUT_REFERENCES));
  assert.deepEqual(
    second.writes.map((write) => [write.path, [...write.bytes]]),
    first.writes.map((write) => [write.path, [...write.bytes]]),
  );

  // And on its own output: nothing is left to write, and the check passes.
  const settled = afterWriting(WITHOUT_REFERENCES, first.writes);
  const again = runOver(["reference", ROOT], snapshotOf(settled));
  assert.equal(again.code, 0);
  assert.deepEqual(again.writes, []);
  assert.deepEqual(again.lines, ["3 worlds: wrote 0 reference files, 3 unchanged, 0 broken rules"]);
  assert.deepEqual(checkFixture(snapshotOf(settled)).violations, []);
});

test("generating does not depend on the order the files were read in", () => {
  const snapshot = snapshotOf(WITHOUT_REFERENCES);
  const reversed = {
    files: [...snapshot.files].reverse(),
    folders: [...snapshot.folders]
      .reverse()
      .map((folder) => ({ ...folder, files: [...folder.files].reverse() })),
  };
  const forward = runOver(["reference", ROOT], snapshot);
  const backward = runOver(["reference", ROOT], reversed);
  const byPath = (writes: readonly RecordedWrite[]): [string, string][] =>
    writes.map((write): [string, string] => [write.path, write.text]).sort();
  assert.deepEqual(byPath(backward.writes), byPath(forward.writes));
});

test("a reference that is current is not written again, and a stale one is rewritten", () => {
  const stale = withType(SOUND, "errand-type", (files) => ({
    ...files,
    "errands.folded.reference.json": ERRANDS_FOLDED_REFERENCE.replace(
      '"leastCost": 2',
      '"leastCost": 3',
    ),
  }));
  assert.notDeepEqual(stale, SOUND);
  const result = runOver(["reference", ROOT], snapshotOf(stale));
  assert.equal(
    result.code,
    0,
    "a stale reference is put right by the write, so it is no broken rule",
  );
  assert.deepEqual(
    result.writes.map((write) => [write.path, write.text]),
    [[pathOf("errand-type", "errands.folded.reference.json"), ERRANDS_FOLDED_REFERENCE]],
  );
  assert.deepEqual(
    result.lines.at(-1),
    "3 worlds: wrote 1 reference file, 2 unchanged, 0 broken rules",
  );
});

test("a world that breaks a rule gets no file, and the run exits 1 naming it", async (t) => {
  const broken: readonly (readonly [string, string, string])[] = [
    ["a world that does not load", "at(home", "the world does not load"],
    ["no goal", "p.", "pool rule 3"],
    ["an unnamed goal", "p.\n?- p.", "pool rule 3"],
    ["a pool goal with two conditions", "p.\nboth ?- p, q.", "pool rule 1"],
    ["a variable in two pool goals", "p(a).\na ?- p(?x).\nb ?- q(?x).", "pool rule 2"],
    [
      "a parameter in no precondition",
      "operator Conjure(?x) adds made(?x).\nanchor ?- anchor.",
      "world rule 1",
    ],
    [
      "a cost that is not a whole number",
      "p.\noperator A cost 2.5 needs p adds q.\nanchor ?- anchor.",
      "world rule 2",
    ],
    [
      "a cost over the limit",
      "p.\noperator A cost 90071091837 needs p adds q.\nanchor ?- anchor.",
      "world rule 2",
    ],
    [
      "a limit that a reachable state breaks",
      "at(home).\nlimit 1 at(?place).\noperator Clone needs at(home) adds at(shop).\nanchor ?- anchor.",
      "world rule 4",
    ],
  ];
  for (const [name, text, rule] of broken) {
    await t.test(name, () => {
      const result = runOver(["reference", ROOT], snapshotOf(oneWorld(text)));
      assert.equal(result.code, 1);
      assert.deepEqual(result.writes, []);
      assert.equal(result.lines.length, 2, result.lines.join("\n"));
      assert.ok(result.lines[0].startsWith("one-type/w.plain: "), result.lines[0]);
      assert.ok(result.lines[0].includes(rule), result.lines[0]);
      assert.equal(result.lines[1], "1 world: wrote 0 reference files, 0 unchanged, 1 broken rule");
    });
  }

  await t.test("a world with more reachable states than the limit", () => {
    // Three wheels of five positions have 125 states. Over a limit of 124 the world is broken and
    // gets no file; the limit is passed to the pure function, which `reference` calls.
    const wheels = [
      "next(a0, a1).",
      "next(a1, a2).",
      "next(a2, a3).",
      "next(a3, a4).",
      "pos(w0, a0).",
      "pos(w1, a0).",
      "pos(w2, a0).",
      "operator Step(?w, ?a, ?b) needs pos(?w, ?a), next(?a, ?b) adds pos(?w, ?b) drops pos(?w, ?a).",
      "done ?- pos(w0, a4).",
    ].join("\n");
    const over = regenerate(snapshotOf(oneWorld(wheels)), 124);
    assert.deepEqual(over.writes, []);
    assert.deepEqual(over.violations, [
      {
        rule: "tooManyReachableStates",
        limit: 124,
        world: { type: "one-type", problem: "w", model: "plain" },
      },
    ]);
    // At the limit the same world is sound and is written.
    assert.equal(regenerate(snapshotOf(oneWorld(wheels)), 125).writes.length, 1);
  });
});

test("a broken world does not stop the sound ones being written, and its own file is left alone", () => {
  const layout = withType(WITHOUT_REFERENCES, "rest-type", (files) => ({
    ...files,
    "broken.plain.plant": "p.",
    // A reference recorded for a world that is now broken: not rewritten, not removed.
    "broken.plain.reference.json": '{ "world": "broken.plain" }\n',
  }));
  const result = runOver(["reference", ROOT], snapshotOf(layout));
  assert.equal(result.code, 1);
  assert.deepEqual(result.writes.map((write) => write.path).sort(), [
    pathOf("errand-type", "errands.folded.reference.json"),
    pathOf("errand-type", "errands.plain.reference.json"),
    pathOf("rest-type", "naps.plain.reference.json"),
  ]);
  const broken = result.lines.filter((line) => line.startsWith("rest-type/broken.plain: "));
  assert.equal(broken.length, 1);
  assert.ok(broken[0].includes("pool rule 3"), broken[0]);
  assert.equal(
    result.lines.at(-1),
    "4 worlds: wrote 3 reference files, 0 unchanged, 1 broken rule",
  );
});

test("a reference with no world is not deleted: it stays, and the run exits 1", () => {
  const layout = withType(SOUND, "errand-type", (files) => ({
    ...files,
    "ghost.plain.reference.json": NAPS_PLAIN_REFERENCE,
  }));
  const result = runOver(["reference", ROOT], snapshotOf(layout));
  assert.equal(result.code, 1);
  // Nothing was written at all: the three worlds' references are current and the orphan is theirs
  // to remove by hand.
  assert.deepEqual(result.writes, []);
  const orphan = result.lines.filter((line) =>
    line.startsWith("errand-type/ghost.plain.reference.json: "),
  );
  assert.equal(orphan.length, 1, result.lines.join("\n"));
  assert.ok(orphan[0].includes("has no world"), orphan[0]);
  assert.equal(
    result.lines.at(-1),
    "3 worlds: wrote 0 reference files, 3 unchanged, 1 broken rule",
  );
});

test("a fixture that breaks a layout rule exits 1 although every world is sound, after writing", () => {
  const unlisted = withType(WITHOUT_REFERENCES, "extra-type", () => ({
    "naps.plain.plant": "asleep.\nup ?- asleep.\n",
  }));
  const result = runOver(["reference", ROOT], snapshotOf(unlisted));
  assert.equal(result.code, 1);
  assert.equal(result.writes.length, 4, "every sound world's reference is written");
  assert.ok(result.lines.some((line) => line.startsWith("extra-type: ")));
});

test("a README that cannot be read exits 1, and the references are still written", () => {
  const layout = withTop(WITHOUT_REFERENCES, (files) => ({
    ...files,
    "README.md": "# No table here\n",
  }));
  const result = runOver(["reference", ROOT], snapshotOf(layout));
  assert.equal(result.code, 1);
  assert.equal(result.writes.length, 3);
  assert.ok(result.lines.some((line) => line.startsWith("README.md: ")));
});

test("reference then check agree: what reference wrote, check accepts", () => {
  const written = runOver(["reference", ROOT], snapshotOf(WITHOUT_REFERENCES)).writes;
  const settled = snapshotOf(afterWriting(WITHOUT_REFERENCES, written));
  assert.deepEqual(checkFixture(settled).violations, []);
  assert.equal(runOver(["check", ROOT], settled).code, 0);
});

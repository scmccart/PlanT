/**
 * `check` over an in-memory fixture (design decisions 1, 10, and 13): it passes on a sound fixture,
 * names the rule and what broke it on every other, and never writes. The fixtures are built here
 * from worlds and references worked out by hand in `support.ts`.
 */

import assert from "node:assert/strict";
import { test } from "node:test";
import { checkFixture, type FixtureSnapshot } from "../src/fixture.ts";
import { describe, type Violation } from "../src/violation.ts";
import {
  BOX_PLAIN,
  BOX_PLAIN_REFERENCE,
  BOX_RENAMED,
  BOX_RENAMED_REFERENCE,
  ERRANDS_BLIND,
  ERRANDS_BLIND_REFERENCE,
  ERRANDS_DELIVERY,
  ERRANDS_DELIVERY_REFERENCE,
  ERRANDS_FOLDED_REFERENCE,
  ERRANDS_PLAIN,
  ERRANDS_PLAIN_REFERENCE,
  ERRANDS_STOCKED,
  ERRANDS_STOCKED_REFERENCE,
  type Files,
  LAMP_BRIGHT,
  LAMP_BRIGHT_REFERENCE,
  LAMP_PLAIN,
  LAMP_PLAIN_REFERENCE,
  type Layout,
  NAPS_PLAIN,
  NAPS_PLAIN_REFERENCE,
  readmeListing,
  referenceText,
  runOver,
  SOUND,
  snapshotOf,
  typeFolder,
  withTop,
  withType,
  without,
} from "./support.ts";

const ROOT = "scratch-fixture";

/** What `check` printed and wrote over `snapshot`, and the violations found by the pure function. */
function checked(snapshot: FixtureSnapshot): {
  code: number;
  violations: readonly Violation[];
  lines: string[];
  writes: number;
  reads: string[];
} {
  const result = runOver(["check", ROOT], snapshot);
  return {
    code: result.code,
    violations: checkFixture(snapshot).violations,
    lines: result.lines,
    writes: result.writes.length,
    reads: result.reads,
  };
}

/**
 * Asserts that `check` over `layout` finds exactly `expected`, exits 1, writes nothing, and prints
 * one line for each violation that starts with `subject` and states the rule (`fragment`), then
 * the total over `worlds` worlds.
 */
function assertBroken(
  layout: Layout,
  expected: readonly Violation[],
  subject: string,
  fragment: string,
  worlds: number,
): void {
  const found = checked(snapshotOf(layout));
  assert.deepEqual(found.violations, expected);
  assert.equal(found.code, 1);
  assert.equal(found.writes, 0, "check wrote a file");
  assert.deepEqual(found.reads, [ROOT]);

  assert.equal(found.lines.length, expected.length + 1);
  assert.ok(found.lines[0].startsWith(`${subject}: `), found.lines[0]);
  assert.ok(found.lines[0].includes(fragment), found.lines[0]);
  assert.deepEqual(found.lines.slice(0, -1), expected.map(describe));
  const count = `${expected.length} broken rule${expected.length === 1 ? "" : "s"}`;
  assert.equal(found.lines.at(-1), `checked ${worlds} world${worlds === 1 ? "" : "s"}: ${count}`);
}

/** Asserts that `check` over `layout` passes, exits 0, and writes nothing. */
function assertSound(layout: Layout, worlds: number): void {
  const found = checked(snapshotOf(layout));
  assert.deepEqual(found.violations, []);
  assert.equal(found.code, 0);
  assert.equal(found.writes, 0);
  assert.deepEqual(found.lines, [
    `checked ${worlds} world${worlds === 1 ? "" : "s"}: 0 broken rules`,
  ]);
}

/** SOUND with `extra` files added to the type `errand-type`. */
function withErrands(extra: Files): Layout {
  return withType(SOUND, "errand-type", (files) => ({ ...files, ...extra }));
}

const ERRANDS = (model: string): { type: string; problem: string; model: string } => ({
  type: "errand-type",
  problem: "errands",
  model,
});

const NAPS_FILES: Files = {
  "naps.plain.plant": NAPS_PLAIN,
  "naps.plain.reference.json": NAPS_PLAIN_REFERENCE,
};

test("a sound fixture passes, exits 0, and writes nothing", () => {
  assertSound(SOUND, 3);
});

test("the top of the fixture may hold bounds.json and configurations.json, and a baseline beside its world", () => {
  assertSound(
    withTop(SOUND, (files) => ({
      ...files,
      "bounds.json": '{ "maxIterations": 1000, "maxNodesCreated": 100000 }\n',
      "configurations.json": '{ "configurations": [ { "name": "default", "options": {} } ] }\n',
    })),
    3,
  );
});

test("a table in another section of the README does not count as the table of types", () => {
  const readme = `${readmeListing(["errand-type", "rest-type"])}\n| World | Models |\n|---|---|\n| \`not-a-type\` | x |\n`;
  assertSound(
    withTop(SOUND, (files) => ({ ...files, "README.md": readme })),
    3,
  );
});

test("a type folder the README does not list is named", () => {
  const layout = withType(SOUND, "extra-type", () => NAPS_FILES);
  assertBroken(
    layout,
    [{ rule: "unlistedType", type: "extra-type" }],
    "extra-type",
    "listed in the README",
    4,
  );
});

test("a listed type with no problem is named", async (t) => {
  const listed = (types: readonly string[]): Layout =>
    withTop(SOUND, (files) => ({ ...files, "README.md": readmeListing(types) }));

  await t.test("when it has no folder", () => {
    assertBroken(
      listed(["errand-type", "rest-type", "empty-type"]),
      [{ rule: "typeWithoutProblem", type: "empty-type" }],
      "empty-type",
      "holds at least one problem",
      3,
    );
  });

  await t.test("when its folder is empty", () => {
    assertBroken(
      withType(listed(["errand-type", "rest-type", "empty-type"]), "empty-type", () => ({})),
      [{ rule: "typeWithoutProblem", type: "empty-type" }],
      "empty-type",
      "holds at least one problem",
      3,
    );
  });

  await t.test("when its folder holds only a baseline, which is stray with no world", () => {
    const layout = withType(
      listed(["errand-type", "rest-type", "empty-type"]),
      "empty-type",
      () => ({
        "naps.plain.baseline.json": "{}\n",
      }),
    );
    const found = checked(snapshotOf(layout));
    assert.deepEqual(found.violations.map((violation) => violation.rule).sort(), [
      "strayFile",
      "typeWithoutProblem",
    ]);
  });
});

test("a problem with no plain model is named, with the models it has", () => {
  // The folded model alone, in a type of its own: no `plain` beside it. errand-type also has an
  // `errands` problem with a plain model, but a problem belongs to one type, so the same name
  // under two types is two problems and the folded model here is not compared with that one.
  const layout = withTop(
    withType(SOUND, "lonely-type", () => ({
      "errands.folded.plant": "at(home).\nhop ?- at(home).\n",
      "errands.folded.reference.json": referenceText(
        "errands.folded",
        1,
        '{ "goal": ["hop"], "answer": "holdsAtStart" }',
      ),
    })),
    (files) => ({
      ...files,
      "README.md": readmeListing(["errand-type", "rest-type", "lonely-type"]),
    }),
  );
  assertBroken(
    layout,
    [{ rule: "noPlainModel", type: "lonely-type", problem: "errands", models: ["folded"] }],
    "lonely-type/errands",
    "model named plain",
    4,
  );
});

test("one pool goal name with two conditions in two models is named, with both conditions", () => {
  // Lamp's `lit` is `on` in the plain model and `bright` in the bright one. Their answers agree
  // (lit solvable at 2, dark at the start, both impossible), so this is the only rule broken.
  const layout = withTop(
    withType(SOUND, "lamp-type", () => ({
      "lamp.plain.plant": LAMP_PLAIN,
      "lamp.plain.reference.json": LAMP_PLAIN_REFERENCE,
      "lamp.bright.plant": LAMP_BRIGHT,
      "lamp.bright.reference.json": LAMP_BRIGHT_REFERENCE,
    })),
    (files) => ({
      ...files,
      "README.md": readmeListing(["errand-type", "rest-type", "lamp-type"]),
    }),
  );
  assertBroken(
    layout,
    [
      {
        rule: "poolGoalConditionsDiffer",
        type: "lamp-type",
        problem: "lamp",
        goal: "lit",
        models: ["plain", "bright"],
        conditions: ["on", "bright"],
      },
    ],
    "lamp-type/lamp",
    "identical condition",
    5,
  );
});

test("the same condition with another variable name is another condition", () => {
  // open(?x) and open(?y) mean the same thing and are not the identical condition.
  const layout = withTop(
    withType(SOUND, "box-type", () => ({
      "box.plain.plant": BOX_PLAIN,
      "box.plain.reference.json": BOX_PLAIN_REFERENCE,
      "box.renamed.plant": BOX_RENAMED,
      "box.renamed.reference.json": BOX_RENAMED_REFERENCE,
    })),
    (files) => ({
      ...files,
      "README.md": readmeListing(["errand-type", "rest-type", "box-type"]),
    }),
  );
  assertBroken(
    layout,
    [
      {
        rule: "poolGoalConditionsDiffer",
        type: "box-type",
        problem: "box",
        goal: "anyOpen",
        models: ["plain", "renamed"],
        conditions: ["open(?x)", "open(?y)"],
      },
    ],
    "box-type/box",
    "identical condition",
    5,
  );
});

test("two models that disagree on whether a shared goal is solvable or impossible are named", () => {
  // The delivery model orders bread to the door, so `home` and `fed` hold together at 5, which the
  // plain model says is impossible. Every other shared goal keeps its kind of answer.
  const layout = withErrands({
    "errands.delivery.plant": ERRANDS_DELIVERY,
    "errands.delivery.reference.json": ERRANDS_DELIVERY_REFERENCE,
  });
  assertBroken(
    layout,
    [
      {
        rule: "sharedGoalAnswersDiffer",
        type: "errand-type",
        problem: "errands",
        goal: ["home", "fed"],
        models: ["plain", "delivery"],
        answers: ["impossible", "solvable"],
      },
    ],
    "errand-type/errands",
    "agree on whether a shared goal",
    4,
  );
});

test("holding at the start is a third kind of answer, and disagreeing with it is named", () => {
  // Stocked errands start with bread: `fed` holds at the start where the plain model says
  // solvable, and `home, fed` where it says impossible. `shop, fed` is solvable in both.
  const layout = withErrands({
    "errands.stocked.plant": ERRANDS_STOCKED,
    "errands.stocked.reference.json": ERRANDS_STOCKED_REFERENCE,
  });
  const violations = checked(snapshotOf(layout)).violations;
  assert.deepEqual(violations, [
    {
      rule: "sharedGoalAnswersDiffer",
      type: "errand-type",
      problem: "errands",
      goal: ["fed"],
      models: ["plain", "stocked"],
      answers: ["solvable", "holdsAtStart"],
    },
    {
      rule: "sharedGoalAnswersDiffer",
      type: "errand-type",
      problem: "errands",
      goal: ["home", "fed"],
      models: ["plain", "stocked"],
      answers: ["impossible", "holdsAtStart"],
    },
  ]);
  assertBroken(layout, violations, "errand-type/errands", "agree on whether a shared goal", 4);
});

test("models that differ only in least costs pass", () => {
  // The folded model's least costs are lower (fed 6 against 7, shop 2 against 3) and every goal
  // keeps its kind of answer. SOUND holds both.
  assert.ok(ERRANDS_PLAIN_REFERENCE.includes('["fed"], "answer": "solvable", "leastCost": 7'));
  assert.ok(ERRANDS_FOLDED_REFERENCE.includes('["fed"], "answer": "solvable", "leastCost": 6'));
  assertSound(SOUND, 3);
});

test("a model that leaves out a pool goal is compared only on the goals it has", () => {
  // The blind model has no `home`, the one goal on which the delivery model's answer differs from
  // the plain model's, so the blind model passes beside the plain one although it orders bread to
  // the door. Its fed costs 5 against 7: least costs may differ.
  assertSound(
    withErrands({
      "errands.blind.plant": ERRANDS_BLIND,
      "errands.blind.reference.json": ERRANDS_BLIND_REFERENCE,
    }),
    4,
  );
});

test("a shared goal is one that every model of the problem has, matched by its set of names", () => {
  // With the blind model and the delivery model both present, the shared names are `shop` and
  // `fed` only, so the delivery model's disagreement on `home, fed` is not a shared goal.
  assertSound(
    withErrands({
      "errands.blind.plant": ERRANDS_BLIND,
      "errands.blind.reference.json": ERRANDS_BLIND_REFERENCE,
      "errands.delivery.plant": ERRANDS_DELIVERY,
      "errands.delivery.reference.json": ERRANDS_DELIVERY_REFERENCE,
    }),
    5,
  );
});

test("a recorded reference that differs from the regenerated one is stale, byte for byte", async (t) => {
  const recorded = "errand-type/errands.plain.reference.json";
  const stale = (text: string): Layout =>
    withType(SOUND, "errand-type", (files) => ({
      ...files,
      "errands.plain.reference.json": text,
    }));

  const cases: readonly (readonly [string, string])[] = [
    [
      "a least cost that is off by one",
      ERRANDS_PLAIN_REFERENCE.replace('"leastCost": 3', '"leastCost": 4'),
    ],
    [
      "a goal answered differently",
      ERRANDS_PLAIN_REFERENCE.replace('"holdsAtStart"', '"impossible"'),
    ],
    ["a wrong count of reachable states", ERRANDS_PLAIN_REFERENCE.replace(": 4,", ": 5,")],
    [
      "a world field that is not the file's own name",
      ERRANDS_PLAIN_REFERENCE.replace("errands.plain", "errands.other"),
    ],
    ["CRLF line endings", ERRANDS_PLAIN_REFERENCE.replaceAll("\n", "\r\n")],
    ["no newline at the end", ERRANDS_PLAIN_REFERENCE.trimEnd()],
    ["a second newline at the end", `${ERRANDS_PLAIN_REFERENCE}\n`],
    ["four-space indentation", ERRANDS_PLAIN_REFERENCE.replaceAll("\n  ", "\n    ")],
    [
      "a goal spread over several lines",
      ERRANDS_PLAIN_REFERENCE.replace(', "answer"', ',\n      "answer"'),
    ],
    ["an empty file", ""],
  ];
  for (const [name, text] of cases) {
    await t.test(name, () => {
      assert.notEqual(text, ERRANDS_PLAIN_REFERENCE, "the case did not change the file");
      assertBroken(
        stale(text),
        [{ rule: "staleReference", world: ERRANDS("plain") }],
        "errand-type/errands.plain",
        "byte for byte",
        3,
      );
      assert.ok(recorded.endsWith(".reference.json"));
    });
  }
});

test("a world edited since its reference was written makes the reference stale", () => {
  // Taxi now costs 1: the shop is 1 away, and every cost through it falls. The recorded reference
  // still says 3 and 7.
  const edited = ERRANDS_PLAIN.replace("Taxi cost 10", "Taxi cost 1");
  assert.notEqual(edited, ERRANDS_PLAIN);
  assertBroken(
    withErrands({ "errands.plain.plant": edited }),
    [{ rule: "staleReference", world: ERRANDS("plain") }],
    "errand-type/errands.plain",
    "byte for byte",
    3,
  );
});

test("a world with no recorded reference is named", () => {
  assertBroken(
    withType(SOUND, "rest-type", (files) => without(files, "naps.plain.reference.json")),
    [
      {
        rule: "missingReference",
        world: { type: "rest-type", problem: "naps", model: "plain" },
      },
    ],
    "rest-type/naps.plain",
    "has a recorded reference",
    3,
  );
});

test("a recorded reference with no world is named by its path", async (t) => {
  await t.test("when no world has that name", () => {
    assertBroken(
      withErrands({ "ghost.plain.reference.json": NAPS_PLAIN_REFERENCE }),
      [{ rule: "orphanReference", path: "errand-type/ghost.plain.reference.json" }],
      "errand-type/ghost.plain.reference.json",
      "has a world",
      3,
    );
  });

  await t.test("when its world was removed", () => {
    assertBroken(
      withType(SOUND, "errand-type", (files) => without(files, "errands.folded.plant")),
      [{ rule: "orphanReference", path: "errand-type/errands.folded.reference.json" }],
      "errand-type/errands.folded.reference.json",
      "has a world",
      2,
    );
  });

  await t.test("when the world is another model's", () => {
    // errands.other.reference.json beside errands.plain.plant and errands.folded.plant.
    assertBroken(
      withErrands({ "errands.other.reference.json": ERRANDS_PLAIN_REFERENCE }),
      [{ rule: "orphanReference", path: "errand-type/errands.other.reference.json" }],
      "errand-type/errands.other.reference.json",
      "has a world",
      3,
    );
  });
});

test("a file that belongs to no world is stray, and is named by its path", async (t) => {
  await t.test("a text file in a type folder", () => {
    assertBroken(
      withErrands({ "notes.txt": "remember\n" }),
      [{ rule: "strayFile", path: "errand-type/notes.txt" }],
      "errand-type/notes.txt",
      "belongs to a world",
      3,
    );
  });

  await t.test("a file at the top of the fixture", () => {
    assertBroken(
      withTop(SOUND, (files) => ({ ...files, "extra.json": "{}\n" })),
      [{ rule: "strayFile", path: "extra.json" }],
      "extra.json",
      "belongs to a world",
      3,
    );
  });

  await t.test("a baseline with no world", () => {
    assertBroken(
      withErrands({ "ghost.plain.baseline.json": "{}\n" }),
      [{ rule: "strayFile", path: "errand-type/ghost.plain.baseline.json" }],
      "errand-type/ghost.plain.baseline.json",
      "belongs to a world",
      3,
    );
  });

  await t.test("a backup of a reference", () => {
    assertBroken(
      withErrands({ "errands.plain.reference.json.bak": ERRANDS_PLAIN_REFERENCE }),
      [{ rule: "strayFile", path: "errand-type/errands.plain.reference.json.bak" }],
      "errand-type/errands.plain.reference.json.bak",
      "belongs to a world",
      3,
    );
  });

  await t.test("a folder inside a type folder", () => {
    const base = snapshotOf(SOUND);
    const snapshot: FixtureSnapshot = {
      ...base,
      folders: base.folders.map((folder) =>
        folder.name === "errand-type" ? { ...folder, folders: ["drafts"] } : folder,
      ),
    };
    const found = checked(snapshot);
    assert.deepEqual(found.violations, [{ rule: "strayFile", path: "errand-type/drafts/" }]);
    assert.equal(found.code, 1);
    assert.equal(found.writes, 0);
    assert.ok(found.lines[0].startsWith("errand-type/drafts/: "), found.lines[0]);
  });
});

test("a .plant file whose name is not <problem>.<model>.plant is malformed, and is not judged", async (t) => {
  const names = [
    "Errands.plain.plant", // an upper-case letter
    "errands.plant", // one part
    "errands.plain.extra.plant", // three parts
    "errands_x.plain.plant", // an underscore
    "-errands.plain.plant", // a word that starts with -
    "errands.plain-.plant", // a word that ends with -
    "errands..plant", // an empty model
    ".plant", // no name at all
  ];
  for (const name of names) {
    await t.test(name, () => {
      assertBroken(
        withErrands({ [name]: ERRANDS_PLAIN }),
        [{ rule: "malformedWorldName", path: `errand-type/${name}` }],
        `errand-type/${name}`,
        "named <problem>.<model>.plant",
        3,
      );
    });
  }
});

test("a problem and a model may hold digits and hyphens", () => {
  // The reference of a world records the world's own name, so it is written for this one.
  const layout = withTop(
    withType(SOUND, "hyphen-type", () => ({
      "lamp-2.plain.plant": LAMP_PLAIN,
      "lamp-2.plain.reference.json": LAMP_PLAIN_REFERENCE.replace("lamp.plain", "lamp-2.plain"),
      "lamp-2.on-off-3.plant": LAMP_PLAIN,
      "lamp-2.on-off-3.reference.json": LAMP_PLAIN_REFERENCE.replace(
        "lamp.plain",
        "lamp-2.on-off-3",
      ),
    })),
    (files) => ({
      ...files,
      "README.md": readmeListing(["errand-type", "rest-type", "hyphen-type"]),
    }),
  );
  assertSound(layout, 5);
});

test("a README that cannot be read as a table of types is named, and no type is then called unlisted", async (t) => {
  const table = "| Type | What |\n|---|---|\n";
  const cases: readonly (readonly [string, string | undefined])[] = [
    ["a missing README", undefined],
    ["no Types section", "# Title\n\nNothing here.\n"],
    ["a Types section with no table", "# Title\n\n## Types\n\nOnly prose.\n"],
    [
      "two tables",
      `# T\n\n## Types\n\n${table}| \`errand-type\` | a |\n\nand\n\n${table}| \`rest-type\` | b |\n`,
    ],
    [
      "a row that does not start with a folder name in backticks",
      `## Types\n\n${table}| errand-type | a |\n`,
    ],
    [
      "a type listed twice",
      `## Types\n\n${table}| \`errand-type\` | a |\n| \`errand-type\` | a |\n`,
    ],
    ["a table with no separator row", "## Types\n\n| Type | What |\n| `errand-type` | a |\n"],
  ];
  for (const [name, readme] of cases) {
    await t.test(name, () => {
      const layout =
        readme === undefined
          ? withTop(SOUND, (files) => without(files, "README.md"))
          : withTop(SOUND, (files) => ({ ...files, "README.md": readme }));
      const found = checked(snapshotOf(layout));
      assert.deepEqual(
        found.violations.map((violation) => violation.rule),
        ["typesTableUnreadable"],
      );
      assert.equal(found.code, 1);
      assert.equal(found.writes, 0);
      assert.ok(found.lines[0].startsWith("README.md: "), found.lines[0]);
      assert.ok(found.lines[0].includes("table of type folder names"), found.lines[0]);
    });
  }
});

test("check finds every broken rule at once, and counts them", () => {
  // An unlisted type, a stale reference, a missing reference, and a stray file: four rules.
  const layout: Layout = {
    top: { "README.md": readmeListing(["errand-type"]) },
    types: {
      "errand-type": {
        "errands.plain.plant": ERRANDS_PLAIN,
        "errands.plain.reference.json": ERRANDS_PLAIN_REFERENCE.replace(
          '"leastCost": 3',
          '"leastCost": 4',
        ),
        "naps.plain.plant": NAPS_PLAIN,
        "notes.txt": "x\n",
      },
      "extra-type": NAPS_FILES,
    },
  };
  const found = checked(snapshotOf(layout));
  assert.deepEqual(found.violations.map((violation) => violation.rule).sort(), [
    "missingReference",
    "staleReference",
    "strayFile",
    "unlistedType",
  ]);
  assert.equal(found.code, 1);
  assert.equal(found.writes, 0);
  assert.equal(found.lines.at(-1), "checked 3 worlds: 4 broken rules");
});

test("check gives the same answer however the files and folders are ordered", () => {
  // The result is a function of what the fixture holds, not of the order it was read in.
  const broken = withErrands({
    "errands.delivery.plant": ERRANDS_DELIVERY,
    "errands.delivery.reference.json": ERRANDS_DELIVERY_REFERENCE,
    "notes.txt": "x\n",
    "ghost.plain.reference.json": NAPS_PLAIN_REFERENCE,
  });
  const snapshot = snapshotOf(broken);
  const reversed: FixtureSnapshot = {
    files: [...snapshot.files].reverse(),
    folders: [...snapshot.folders].reverse().map((folder) => ({
      ...typeFolder(folder.name, {}),
      files: [...folder.files].reverse(),
      folders: folder.folders,
    })),
  };
  const first = checked(snapshot);
  const second = checked(reversed);
  assert.ok(first.violations.length >= 3);
  assert.deepEqual(second.violations, first.violations);
  assert.deepEqual(second.lines, first.lines);
});

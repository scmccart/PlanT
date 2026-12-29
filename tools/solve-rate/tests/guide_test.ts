/**
 * The modelling guide's tables and rules, over a scratch guide, fixture, and modelling reference.
 *
 * The fixture is ERRANDS with its `folded` model. Of the goals both have, three have a plan (`shop`,
 * `fed`, and the two together), and three have none. The plain model's recorded baseline here leaves
 * out `shop, fed` for `backward`, so one `backward` call has 2 and every other way has 3: every
 * strategy helps. With all three recorded, none does. A baseline is taken as recorded, so the tests
 * can choose it.
 */

import assert from "node:assert/strict";
import { test } from "node:test";
import { baselineFixture } from "../src/baseline.ts";
import { type FileWrite, regenerate } from "../src/fixture.ts";
import {
  CLOSE,
  COST_LABEL,
  GUIDE_URL,
  guideData,
  NOT_MEASURED,
  NOTHING_HELPS,
  OPEN,
  renderGuide,
} from "../src/guide.ts";
import { measureStrategies } from "../src/strategies.ts";
import { configurationsText, ERRANDS_BASELINE, entry, measured } from "./baseline_support.ts";
import {
  ERRANDS_FOLDED,
  ERRANDS_FOLDED_REFERENCE,
  ERRANDS_PLAIN,
  ERRANDS_PLAIN_REFERENCE,
  type Files,
  type Layout,
  type RunResult,
  runOver,
  snapshotOf,
  without,
  withType,
} from "./support.ts";

const TYPE = "errand-type";
const GUIDE = "guide.md";
const REFERENCE = "modeling.md";
const RESULT = "errands.plain.strategies.json";
const PLAIN_BASELINE = "errands.plain.baseline.json";

function recording(layout: Layout, writes: readonly FileWrite[]): Layout {
  return withType(layout, TYPE, (files: Files) => ({
    ...files,
    ...Object.fromEntries(
      writes.map((write) => [write.path.split("/")[1], new TextDecoder().decode(write.bytes)]),
    ),
  }));
}

const BACKWARD = entry("backward", '{ "strategy": "backward" }');

const BARE: Layout = measured(
  {
    [TYPE]: {
      "errands.plain.plant": ERRANDS_PLAIN,
      "errands.plain.reference.json": ERRANDS_PLAIN_REFERENCE,
      "errands.folded.plant": ERRANDS_FOLDED,
      "errands.folded.reference.json": ERRANDS_FOLDED_REFERENCE,
    },
  },
  configurationsText(entry("default"), BACKWARD),
);
const WITH_BASELINES = recording(BARE, baselineFixture(snapshotOf(BARE)).writes);
/** Every recorded file as the tool writes it: no strategy finds more than one `backward` call. */
const NONE_HELPS = recording(WITH_BASELINES, measureStrategies(snapshotOf(WITH_BASELINES)).writes);

/** `text` without the last place that holds `part`. */
function withoutLast(text: string, part: string): string {
  const at = text.lastIndexOf(part);
  assert.ok(at >= 0, `nothing to remove: ${part}`);
  return text.slice(0, at) + text.slice(at + part.length);
}

/** The same with a goal taken out of `backward`'s plain baseline, so that every strategy helps. */
const ALL_HELP = withType(NONE_HELPS, TYPE, (files: Files) => ({
  ...files,
  [PLAIN_BASELINE]: withoutLast(files[PLAIN_BASELINE], ',\n    ["shop", "fed"]'),
}));

const STRATEGIES = [
  "errands.folded",
  "one-condition-at-a-time",
  "plan-length-limit",
  "branch-over-tied-conditions",
];

const LIMITS = "Limits for each planning call: 1,000 iterations and 100,000 created nodes.";

function strategyEntry(name: string): string[] {
  const header = name.includes(".")
    ? "| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |"
    : "| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |";
  const table = [header, "|---|---|---|---|---|", "| `errands` | 3 | 2 | 3 | 3 |", "", LIMITS];
  return [
    `#### A title (\`${name}\`)`,
    "",
    OPEN,
    ...table,
    CLOSE,
    "",
    `${COST_LABEL} a price.`,
    "",
  ];
}

// `forward` expands 2, 3 and 3 states for the goals with a plan. Each impossible one wants `home`,
// which no step gives back, so every state after the start is a dead end.
const FORWARD_ROW = "| `errands` | `forward` (the default) | 3 of 3 | 3 | 3 of 3 | 11 |";

/** A guide that keeps every rule over {@link ALL_HELP}, its tables written out by hand. */
const SOUND_GUIDE = [
  "# A scratch guide",
  "",
  "## General text",
  "",
  `## Errands (\`${TYPE}\`)`,
  "",
  "### Is this your problem?",
  "",
  "### Which strategy to use",
  "",
  OPEN,
  "| Problem | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |",
  "|---|---|---|---|---|---|",
  FORWARD_ROW,
  "| `errands` | `backward` | 3 of 3 | 3 | 3 of 3 | 78 |",
  "",
  LIMITS,
  CLOSE,
  "",
  "### The direct way to write it",
  "",
  `<!-- excerpt: ${TYPE}/errands.plain.plant -->`,
  "```plant",
  "operator Walk needs at(home) adds at(park) drops at(home).",
  "```",
  "",
  "```plant",
  "at(home).",
  "```",
  "",
  "### Measured: helps",
  "",
  ...STRATEGIES.flatMap(strategyEntry),
  "### Measured: did not help",
  "",
  "### Untested",
  "",
  NOT_MEASURED,
  "",
  "### If nothing helps",
  "",
].join("\n");

const SOUND_REFERENCE = [
  `See [the guide](${GUIDE_URL}).`,
  "",
  `### Errands (\`${TYPE}\`)`,
  "",
  ...STRATEGIES.map((name) => `- **A title** (\`${name}\`): what it does.`),
  "",
  "## Something else",
  "",
].join("\n");

function command(
  name: string,
  guide: string,
  layout: Layout = ALL_HELP,
  reference: string = SOUND_REFERENCE,
): RunResult {
  const texts = { [GUIDE]: guide, [REFERENCE]: reference };
  return runOver([name, "fixture", GUIDE, REFERENCE], snapshotOf(layout), texts);
}

/** `text` with `from`, which it must hold, replaced by `to`. */
function changed(text: string, from: string, to: string): string {
  assert.ok(text.includes(from), `nothing to replace: ${from}`);
  return text.replace(from, () => to);
}

/** Asserts that a check failed, wrote nothing, and printed a line matching each of `faults`. */
function assertFails(result: RunResult, ...faults: readonly RegExp[]): void {
  assert.equal(result.code, 1, result.lines.join("\n"));
  assert.deepEqual(result.writes, []);
  for (const fault of faults) {
    assert.ok(
      result.lines.some((line) => fault.test(line)),
      `${fault} is not in:\n${result.lines.join("\n")}`,
    );
  }
}

test("a sound guide passes the check, and guide leaves it alone", () => {
  for (const name of ["check-guide", "guide"]) {
    const result = command(name, SOUND_GUIDE);
    assert.deepEqual(result.lines, ["0 broken rules"]);
    assert.equal(result.code, 0);
    assert.deepEqual(result.writes, []);
  }
});

test("a stale table fails the check, and guide writes it again", () => {
  const stale = changed(SOUND_GUIDE, FORWARD_ROW, "| old |");
  assertFails(command("check-guide", stale), /guide\.md: a generated table is out of date/);
  const written = command("guide", stale);
  assert.equal(written.code, 0);
  assert.deepEqual(
    written.writes.map(({ path, text }) => ({ path, text })),
    [{ path: GUIDE, text: SOUND_GUIDE }],
  );
});

test("a model with limits is compared with the plain one under every configuration", () => {
  const limited = withType(ALL_HELP, TYPE, (files: Files) => ({
    ...files,
    "errands.with-limits.plant": `limit 1 at(?place).\n${ERRANDS_PLAIN}`,
    "errands.with-limits.reference.json": changed(
      ERRANDS_PLAIN_REFERENCE,
      "errands.plain",
      "errands.with-limits",
    ),
    "errands.with-limits.baseline.json": changed(
      NONE_HELPS.types[TYPE][PLAIN_BASELINE],
      "errands.plain",
      "errands.with-limits",
    ),
  }));
  const layout = recording(
    limited,
    measureStrategies(snapshotOf(limited)).writes.filter(({ path }) => path.includes("limits")),
  );
  const title = "#### Limits (`errands.with-limits`)";
  const guide = changed(
    SOUND_GUIDE,
    "### Measured: did not help",
    [title, "", OPEN, CLOSE, "", `${COST_LABEL} a price.`, "", "### Measured: did not help"].join(
      "\n",
    ),
  );
  const result = command("guide", guide, layout);
  assert.equal(result.code, 0, result.lines.join("\n"));
  const written = result.writes[0].text;
  const rows = written
    .slice(written.indexOf(title), written.indexOf("### Measured: did not help"))
    .split("\n")
    .filter((line) => line.startsWith("| `errands."))
    .map((line) => line.split(" | ").slice(0, 5).join(" | "));
  // Every goal with a plan is found and every other one is exhausted, with the limit and without.
  assert.deepEqual(rows, [
    "| `errands.plain` | `forward` (the default) | 3 of 3 | 3 | 3 of 3",
    "| `errands.with-limits` | `forward` (the default) | 3 of 3 | 3 | 3 of 3",
    "| `errands.plain` | `backward` | 3 of 3 | 3 | 3 of 3",
    "| `errands.with-limits` | `backward` | 3 of 3 | 3 | 3 of 3",
  ]);
});

test("where backward refuses the plain model, a model is judged by what the default solves", () => {
  // `count` with a counter that computes, and with each step of it written out as a fact.
  const goal = "two ?- n(2).\n";
  const bare = measured(
    {
      [TYPE]: {
        "count.plain.plant": `n(0).\noperator Tick needs n(?x), ?x < 2 adds n(?x + 1) drops n(?x).\n${goal}`,
        "count.levels-as-facts.plant": `n(0).\nnext(0, 1).\nnext(1, 2).\noperator Tick needs n(?x), next(?x, ?y) adds n(?y) drops n(?x).\n${goal}`,
      },
    },
    configurationsText(entry("default"), BACKWARD),
  );
  const steps = [regenerate, baselineFixture, measureStrategies];
  const layout = steps.reduce((at, step) => recording(at, step(snapshotOf(at)).writes), bare);
  const { data, faults } = guideData(snapshotOf(layout));
  assert.deepEqual(faults, []);
  assert.ok(data !== undefined);
  const text = [
    `## Counting (\`${TYPE}\`)`,
    "### Which strategy to use",
    OPEN,
    CLOSE,
    "### Measured: did not help",
    "#### Levels (`count.levels-as-facts`)",
    OPEN,
    CLOSE,
    "#### Limit (`plan-length-limit`)",
    OPEN,
    CLOSE,
  ].join("\n");
  const rendered = renderGuide(GUIDE, text, data);
  const rows = rendered.text.split("\n").filter((line) => line.startsWith("| `count"));
  assert.deepEqual(rows, [
    "| `count` | `forward` (the default) | 1 of 1 | 1 | 0 of 0 | 2 |",
    "| `count` | `backward` | refuses the model | - | - | - |",
    // The recorded worlds are in order of name.
    "| `count.levels-as-facts` | `forward` (the default) | 1 of 1 | 1 | 0 of 0 | 2 |",
    "| `count.plain` | `forward` (the default) | 1 of 1 | 1 | 0 of 0 | 2 |",
    // Backward spends nodes on resolving each `next` fact too.
    "| `count.levels-as-facts` | `backward` | 1 of 1 | 1 | 0 of 0 | 7 |",
    "| `count.plain` | `backward` | refuses the model | - | - | - |",
    "| `count` | 1 | refuses the model | refuses the model | 1 |",
  ]);
  // The default solves the goal both ways, so the entry stands under the right heading.
  assert.deepEqual(
    rendered.faults.filter((fault) => fault.includes("belongs under")),
    [],
  );
});

test("a strategy under a heading its numbers do not earn fails", () => {
  const under = /strategy 'errands\.folded' belongs under 'Measured: did not help'/;
  assertFails(command("check-guide", SOUND_GUIDE, NONE_HELPS), under);
});

test("a type that nothing helps must say so, and one that something helps must not", () => {
  const moved = SOUND_GUIDE.replace("### Measured: did not help\n\n", "").replace(
    "### Measured: helps\n",
    `### Measured: helps\n\n${NOTHING_HELPS}\n\n### Measured: did not help\n`,
  );
  // The tables still hold the figures of ALL_HELP, so `guide` rewrites them and nothing else.
  assert.equal(command("guide", moved, NONE_HELPS).code, 0);
  const silent = changed(moved, NOTHING_HELPS, "");
  const rule = /must say 'No strategy is known to help\.'/;
  assertFails(command("check-guide", silent, NONE_HELPS), rule);
  const wrong = changed(SOUND_GUIDE, `${COST_LABEL} a price.`, `${COST_LABEL} x\n${NOTHING_HELPS}`);
  assertFails(command("check-guide", wrong), rule);
});

test("a type without a section, and a section without a type, fail", () => {
  const renamed = changed(SOUND_GUIDE, `(\`${TYPE}\`)`, "(`other-type`)");
  assertFails(
    command("check-guide", renamed),
    /'other-type' names a type the fixture does not have/,
    /type 'errand-type' has no section/,
  );
  assertFails(
    command("check-guide", `${SOUND_GUIDE}\n## Again (\`${TYPE}\`)\n`),
    /has a second section/,
  );
});

test("a section needs every part, in order, and its fixed sentence", () => {
  const missing = changed(SOUND_GUIDE, "### If nothing helps", "### Other");
  assertFails(command("check-guide", missing), /does not hold the parts/);
  const promising = changed(SOUND_GUIDE, NOT_MEASURED, "This will help.");
  assertFails(command("check-guide", promising), /'Untested' part of 'errand-type' does not say/);
});

test("a strategy that names nothing measured fails", () => {
  const unknown = changed(SOUND_GUIDE, "(`errands.folded`)", "(`errands.none`)");
  assertFails(
    command("check-guide", unknown),
    /'errands\.none' is no measured strategy of 'errand-type'/,
    /lists the measured strategy 'errands\.folded' 0 times/,
  );
  const nameless = changed(SOUND_GUIDE, " (`errands.folded`)", "");
  assertFails(command("check-guide", nameless), /names no fixture model or host strategy/);
});

test("a measured strategy a section leaves out, or lists twice, fails", () => {
  for (const name of STRATEGIES) {
    const entry = strategyEntry(name).join("\n");
    const rule = (times: number): RegExp =>
      new RegExp(`lists the measured strategy '${name.replace(".", "\\.")}' ${times} times`);
    assertFails(command("check-guide", changed(SOUND_GUIDE, entry, "")), rule(0));
    assertFails(command("check-guide", changed(SOUND_GUIDE, entry, `${entry}\n${entry}`)), rule(2));
  }
});

test("every recorded configuration has a row in the table of strategies", () => {
  const more = configurationsText(
    entry("default"),
    BACKWARD,
    entry("deep", '{ "maxPlanLength": 9 }'),
    entry("fast", '{ "strategy": "forwardFast" }'),
  );
  const top = { ...ALL_HELP.top, "configurations.json": more };
  const bare: Layout = { ...ALL_HELP, top };
  const layout = recording(bare, measureStrategies(snapshotOf(bare)).writes);
  assertFails(command("check-guide", SOUND_GUIDE, layout), /a generated table is out of date/);
  const [{ text }] = command("guide", SOUND_GUIDE, layout).writes;
  // By its strategy when that is all it sets, and by its name otherwise.
  assert.match(text, /\n\| `errands` \| `deep` \| 3 of 3 \| 3 \| 3 of 3 \|/);
  assert.match(text, /\n\| `errands` \| `forwardFast` \| 3 of 3 \| 3 \| 3 of 3 \|/);
});

test("a fixture without the backward configuration has nothing to compare with", () => {
  const layout: Layout = {
    ...ALL_HELP,
    top: { ...ALL_HELP.top, "configurations.json": configurationsText(entry("default")) },
    types: {
      [TYPE]: { ...ALL_HELP.types[TYPE], [PLAIN_BASELINE]: ERRANDS_BASELINE },
    },
  };
  assertFails(
    command("check-guide", SOUND_GUIDE, layout),
    /no readable baseline for 'default' and/,
  );
});

test("a strategy needs its table and its cost", () => {
  const free = changed(SOUND_GUIDE, `${COST_LABEL} a price.`, "It is free.");
  assertFails(command("check-guide", free), /'errands\.folded' has no '\*\*What it costs you/);
  const [title, ...rest] = strategyEntry("errands.folded");
  const bare = [title, "", ...rest.slice(rest.indexOf(CLOSE) + 1)].join("\n");
  assertFails(
    command("check-guide", changed(SOUND_GUIDE, [title, ...rest].join("\n"), bare)),
    /strategy 'errands\.folded' needs one generated table/,
  );
});

test("a generated part out of place or without an end fails", () => {
  const stray = changed(SOUND_GUIDE, "## General text\n", `## General text\n\n${OPEN}\n${CLOSE}\n`);
  assertFails(command("check-guide", stray), /a generated part belongs under/);
  const open = `${SOUND_GUIDE}\n${OPEN}\n`;
  assertFails(command("check-guide", open), /the generated part has no end/);
});

test("an excerpt that left its source, or never had one, fails", () => {
  const walk = "operator Walk needs at(home) adds at(park)";
  const old = changed(SOUND_GUIDE, walk, walk.replace("park", "shop"));
  assertFails(command("check-guide", old), /the excerpt no longer matches/);
  const lost = changed(SOUND_GUIDE, "errands.plain.plant -->", "errands.gone.plant -->");
  assertFails(command("check-guide", lost), /errands\.gone\.plant' is not a fixture world/);
});

test("an inline example that does not load fails, naming its line", () => {
  const broken = changed(SOUND_GUIDE, "```plant\nat(home).\n", "```plant\nat(home\n");
  const line = SOUND_GUIDE.split("\n").indexOf("at(home).");
  assertFails(
    command("check-guide", broken),
    new RegExp(`^guide\\.md:${line}: the example does not load`),
  );
});

test("a count of goals in prose fails", () => {
  for (const prose of [
    "It finds 8 of 80.",
    "It finds 12 more goals.",
    "3 of the 12 have a plan.",
  ]) {
    const counted = changed(SOUND_GUIDE, "## General text\n", `## General text\n\n${prose}\n`);
    assertFails(command("check-guide", counted), /a count of goals stands outside/);
  }
});

test("a stale or missing host-strategy result fails the check, which writes nothing", () => {
  const stale = withType(ALL_HELP, TYPE, (files: Files) => ({
    ...files,
    [RESULT]: changed(files[RESULT], '["shop"],', ""),
  }));
  assertFails(command("check-guide", SOUND_GUIDE, stale), /strategies\.json: .*run 'strategies'/);
  const missing = withType(ALL_HELP, TYPE, (files: Files) => without(files, RESULT));
  assertFails(command("check-guide", SOUND_GUIDE, missing), /strategies\.json: .*run 'strategies'/);
});

test("an orphan host-strategy result fails check", () => {
  const orphan = withType(ALL_HELP, TYPE, (files: Files) => ({
    ...files,
    "gone.plain.strategies.json": files[RESULT],
  }));
  const result = runOver(["check"], snapshotOf(orphan));
  assertFails(result, /gone\.plain\.strategies\.json/);
});

test("the modelling reference lists exactly the strategies the guide lists as helping", () => {
  const check = (reference: string): RunResult =>
    command("check-guide", SOUND_GUIDE, ALL_HELP, reference);
  const item = "- **A title** (`errands.folded`): what it does.\n";
  assertFails(check(changed(SOUND_REFERENCE, item, "")), /leaves out 'errands\.folded'/);
  const extra = changed(SOUND_REFERENCE, item, `${item}- **More** (\`errands.other\`): x.\n`);
  assertFails(check(extra), /'errands\.other' under 'errand-type' is not a strategy the guide/);
  assertFails(
    check(changed(SOUND_REFERENCE, `(\`${TYPE}\`)`, "(`other-type`)")),
    /'other-type' has no section in the guide/,
    /'errand-type' has no entry/,
  );
  assertFails(check(changed(SOUND_REFERENCE, "what it does.", "8 of 80.")), /belongs in the guide/);
  assertFails(check(changed(SOUND_REFERENCE, GUIDE_URL, "x")), /does not link to the guide/);
});

test("a document that cannot be read fails, and is named", () => {
  const args = ["check-guide", "fixture", GUIDE, REFERENCE];
  assertFails(runOver(args, snapshotOf(ALL_HELP)), /^guide\.md: the file cannot be read/);
  assertFails(
    runOver(args, snapshotOf(ALL_HELP), { [GUIDE]: SOUND_GUIDE }),
    /^modeling\.md: the file cannot be read/,
  );
});

test("one path more than the two documents is a usage error", () => {
  const args = ["guide", "fixture", GUIDE, REFERENCE, "more"];
  assert.equal(runOver(args, snapshotOf(ALL_HELP)).code, 2);
});

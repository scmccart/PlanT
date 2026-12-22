import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { test } from "node:test";
import {
  checkBlock,
  checkMarkdown,
  extractBlocks,
  type FileReport,
  parseInfo,
  run,
} from "./check_examples.ts";

const here: string = import.meta.dirname;
const testdata: string = join(here, "testdata");

function fixture(name: string): string {
  return join(testdata, name);
}

function checkFixture(name: string): FileReport {
  const file = fixture(name);
  return checkMarkdown(file, readFileSync(file, "utf8"));
}

function runCapturing(args: readonly string[]): { code: number; lines: string[] } {
  const lines: string[] = [];
  const code = run(args, (line) => lines.push(line));
  return { code, lines };
}

test("an unmarked valid block passes", () => {
  const report = checkFixture("pass/valid.md");
  assert.equal(report.examples, 1);
  assert.deepEqual(report.failures, []);
});

test("an unmarked block with a syntax error names the file, the block's line, and the error", () => {
  const file = fixture("fail/syntax_error.md");
  const report = checkFixture("fail/syntax_error.md");
  assert.equal(report.failures.length, 1);
  const [failure] = report.failures;
  assert.equal(failure?.file, file);
  assert.equal(failure?.line, 3);
  assert.match(failure?.message ?? "", /^stated loads, actual fails=unexpectedCharacter@2:11 /);
});

test("fails=nonGroundFact@1:8 passes on exactly that error", () => {
  const report = checkFixture("pass/fails_match.md");
  assert.equal(report.examples, 1);
  assert.deepEqual(report.failures, []);
});

test("a fails mark with a different kind fails, showing stated and actual", () => {
  const report = checkFixture("fail/fails_wrong_kind.md");
  assert.equal(report.failures.length, 1);
  assert.match(
    report.failures[0]?.message ?? "",
    /^stated fails=unexpectedToken@1:8, actual fails=nonGroundFact@1:8 /,
  );
});

test("a fails mark with a different position fails, showing stated and actual", () => {
  const report = checkFixture("fail/fails_wrong_position.md");
  assert.equal(report.failures.length, 1);
  assert.match(
    report.failures[0]?.message ?? "",
    /^stated fails=nonGroundFact@1:3, actual fails=nonGroundFact@1:8 /,
  );
});

test("a marked block that loads fails", () => {
  const report = checkFixture("fail/marked_loads.md");
  assert.deepEqual(
    report.failures.map((failure) => failure.message),
    ["stated fails=nonGroundFact@1:8, actual loads"],
  );
});

test("a plant block holding a template marker fails", () => {
  const report = checkFixture("fail/template_marker.md");
  assert.equal(report.failures.length, 1);
  assert.match(report.failures[0]?.message ?? "", /'\{\{@' template marker/);
});

test("malformed info strings fail, each at its own fence", () => {
  const report = checkFixture("fail/malformed_info.md");
  assert.equal(report.examples, 5);
  assert.deepEqual(
    report.failures.map((failure) => failure.line),
    [3, 7, 11, 15, 19],
  );
});

test("parseInfo", async (t) => {
  await t.test("accepts the two forms", () => {
    assert.deepEqual(parseInfo("plant"), { ok: true, value: { kind: "loads" } });
    assert.deepEqual(parseInfo("plant fails=nonGroundFact@1:8"), {
      ok: true,
      value: { kind: "fails", error: { kind: "nonGroundFact", line: 1, column: 8 } },
    });
  });
  await t.test("rejects everything else", () => {
    for (const info of [
      "plant fails=",
      "plant fails=nonGroundFact@1",
      "plant fails=nonGroundFact@01:8",
      "plant fails=nonGroundFact@1:0",
      "plant fails=nonGroundFact@1:8x",
      "plant fails=NonGroundFact@1:8",
      "plant fails=nonGroundFact@1:8 fails=nonGroundFact@1:8",
      "plant loads",
      "plant title=example",
    ]) {
      assert.equal(parseInfo(info).ok, false, info);
    }
  });
});

test("text, rust, plantuml, and bare blocks are ignored", () => {
  const report = checkFixture("pass/ignored.md");
  assert.equal(report.examples, 0);
  assert.deepEqual(report.failures, []);
  assert.deepEqual(
    extractBlocks(readFileSync(fixture("pass/ignored.md"), "utf8")).map((block) => block.info),
    ["text", "rust", "plantuml", ""],
  );
  assert.deepEqual(checkBlock({ line: 1, info: "text", text: "mature(?x).\n", closed: true }), {
    kind: "ignored",
  });
});

test("tilde, longer, and indented fences, and a semantic failure's first error", () => {
  const report = checkFixture("pass/fences.md");
  assert.equal(report.examples, 4);
  assert.deepEqual(report.failures, []);
});

test("an unclosed plant block fails", () => {
  const report = checkFixture("fail/unclosed.md");
  assert.deepEqual(
    report.failures.map((failure) => failure.message),
    ["the plant block has no closing fence"],
  );
});

test("extractBlocks", async (t) => {
  await t.test(
    "gives each block its opening line and its lines, each ending in a line feed",
    () => {
      assert.deepEqual(extractBlocks("intro\n\n```plant\na.\nb.\n```\n"), [
        { line: 3, info: "plant", text: "a.\nb.\n", closed: true },
      ]);
    },
  );
  await t.test("removes the fence's indentation from the content", () => {
    assert.deepEqual(extractBlocks("  ~~~~ plant\n  a.\n    b.\n  ~~~~\n"), [
      { line: 1, info: "plant", text: "a.\n  b.\n", closed: true },
    ]);
  });
  await t.test("does not close a fence with the other character or a shorter run", () => {
    const [block] = extractBlocks("````plant\n```\n~~~~\n````\n");
    assert.equal(block?.text, "```\n~~~~\n");
    assert.equal(block?.closed, true);
  });
});

test("exit codes", async (t) => {
  await t.test("0 when every example behaves as marked", () => {
    const { code, lines } = runCapturing([fixture("pass")]);
    assert.equal(code, 0);
    assert.equal(lines.at(-1), "checked 6 plant examples in 4 files: 0 failed");
  });
  await t.test("1 on any failure, with one line per failure and a summary", () => {
    const { code, lines } = runCapturing([fixture("pass"), fixture("fail/marked_loads.md")]);
    assert.equal(code, 1);
    assert.deepEqual(lines, [
      `${fixture("fail/marked_loads.md")}:3: stated fails=nonGroundFact@1:8, actual loads`,
      "checked 7 plant examples in 5 files: 1 failed",
    ]);
  });
  await t.test("2 for a root holding no Markdown", () => {
    assert.equal(runCapturing([fixture("no_markdown")]).code, 2);
  });
  await t.test("2 for a root that does not exist", () => {
    assert.equal(runCapturing([fixture("missing")]).code, 2);
  });
  await t.test("2 for an option", () => {
    assert.equal(runCapturing(["--help"]).code, 2);
  });
});

test("the command line exits non-zero on a failure", () => {
  const script = join(here, "check_examples.ts");
  const result = spawnSync(process.execPath, [script, fixture("fail")], { encoding: "utf8" });
  assert.equal(result.status, 1, result.stderr);
  assert.match(result.stdout, /checked 11 plant examples in 7 files: 11 failed\n$/);
});

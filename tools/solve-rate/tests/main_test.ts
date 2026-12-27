/**
 * The shell, `main.ts`: `run` over an in-memory `Io` for the exit codes and the messages, and a
 * few runs of the real command under Node's permission model for the file system.
 *
 * Exit codes: 0 when no rule is broken, 1 when one is, 2 on a usage error.
 */

import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { test } from "node:test";
import { DEFAULT_FIXTURE } from "../main.ts";
import { ERRANDS_BASELINE, ERRANDS_FILES, measured } from "./baseline_support.ts";
import {
  ERRANDS_FOLDED_REFERENCE,
  ERRANDS_PLAIN_REFERENCE,
  type Layout,
  NAPS_PLAIN_REFERENCE,
  runOver,
  SOUND,
  snapshotOf,
  withType,
} from "./support.ts";

const USAGE_START = "usage: main.ts <";

test("the default fixture folder is fixtures/solve-rate", () => {
  assert.equal(DEFAULT_FIXTURE, "fixtures/solve-rate");
});

test("no arguments is a usage error: exit 2, the usage, and nothing read or written", () => {
  const result = runOver([], snapshotOf(SOUND));
  assert.equal(result.code, 2);
  assert.equal(result.lines.length, 1);
  assert.ok(result.lines[0].startsWith(USAGE_START), result.lines[0]);
  assert.ok(result.lines[0].includes("reference"), result.lines[0]);
  assert.ok(result.lines[0].includes("check"), result.lines[0]);
  assert.ok(result.lines[0].includes(DEFAULT_FIXTURE), result.lines[0]);
  assert.deepEqual(result.reads, []);
  assert.deepEqual(result.writes, []);
});

test("an unknown command is a usage error, and reads and writes nothing", async (t) => {
  for (const command of ["frobnicate", "", "Check", "CHECK", "checks", "--check", "-h", "help"]) {
    await t.test(JSON.stringify(command), () => {
      const result = runOver([command], snapshotOf(SOUND));
      assert.equal(result.code, 2);
      assert.equal(result.lines.length, 1);
      assert.ok(result.lines[0].startsWith(USAGE_START), result.lines[0]);
      assert.deepEqual(result.reads, []);
      assert.deepEqual(result.writes, []);
    });
  }
});

test("more arguments than a command and a folder is a usage error", async (t) => {
  for (const command of ["check", "reference"]) {
    await t.test(command, () => {
      const result = runOver([command, "one", "two"], snapshotOf(SOUND));
      assert.equal(result.code, 2);
      assert.ok(result.lines[0].startsWith(USAGE_START), result.lines[0]);
      assert.deepEqual(result.reads, []);
      assert.deepEqual(result.writes, []);
    });
  }
});

test("a fixture folder that looks like an option is a usage error", () => {
  const result = runOver(["check", "--help"], snapshotOf(SOUND));
  assert.equal(result.code, 2);
  assert.ok(result.lines[0].startsWith(USAGE_START), result.lines[0]);
  assert.deepEqual(result.reads, []);
});

test("a fixture folder that cannot be read is a usage error naming the folder", async (t) => {
  for (const command of ["check", "reference"]) {
    await t.test(command, () => {
      const result = runOver([command, "nowhere"], undefined);
      assert.equal(result.code, 2);
      assert.deepEqual(result.reads, ["nowhere"]);
      assert.equal(result.lines.length, 2);
      assert.equal(result.lines[0], "error: cannot read the fixture folder 'nowhere'");
      assert.ok(result.lines[1].startsWith(USAGE_START), result.lines[1]);
      assert.deepEqual(result.writes, []);
    });
  }
});

test("with no folder given the command reads fixtures/solve-rate, and with one it reads that", () => {
  assert.deepEqual(runOver(["check"], snapshotOf(SOUND)).reads, ["fixtures/solve-rate"]);
  assert.deepEqual(runOver(["reference"], snapshotOf(SOUND)).reads, ["fixtures/solve-rate"]);
  assert.deepEqual(runOver(["check", "elsewhere/fx"], snapshotOf(SOUND)).reads, ["elsewhere/fx"]);
});

test("check exits 0 on a sound fixture and says how many worlds it checked", () => {
  const result = runOver(["check"], snapshotOf(SOUND));
  assert.equal(result.code, 0);
  assert.deepEqual(result.lines, ["checked 3 worlds: 0 broken rules"]);
  assert.deepEqual(result.writes, []);
});

test("check exits 1 on a broken fixture, naming each broken rule, and writes nothing", () => {
  const broken = withType(SOUND, "rest-type", (files) => ({ ...files, "notes.txt": "x\n" }));
  const result = runOver(["check"], snapshotOf(broken));
  assert.equal(result.code, 1);
  assert.equal(result.lines.length, 2);
  assert.ok(result.lines[0].startsWith("rest-type/notes.txt: "), result.lines[0]);
  assert.equal(result.lines[1], "checked 3 worlds: 1 broken rule");
  assert.deepEqual(result.writes, []);
});

test("check and reference give the same exit code on a fixture that has nothing left to write", () => {
  for (const layout of [SOUND]) {
    assert.equal(runOver(["check"], snapshotOf(layout)).code, 0);
    assert.equal(runOver(["reference"], snapshotOf(layout)).code, 0);
  }
  const broken = withType(SOUND, "rest-type", (files) => ({ ...files, "notes.txt": "x\n" }));
  assert.equal(runOver(["check"], snapshotOf(broken)).code, 1);
  assert.equal(runOver(["reference"], snapshotOf(broken)).code, 1);
});

// The real command, from the repository root, under the permission model the tool's CLAUDE.md
// gives: `check` with read grants only, `reference` with a write grant on the fixture folder.

const ROOT = resolve(import.meta.dirname, "..", "..", "..");

/** Runs `main.ts` as a process from the repository root with only the grants given. */
function main(
  args: readonly string[],
  fixture: string,
  write: boolean,
): { status: number | null; stdout: string; stderr: string } {
  const grants = [
    "--permission",
    "--allow-fs-read=tools/solve-rate/",
    "--allow-fs-read=typescript/src/",
    `--allow-fs-read=${fixture}`,
    ...(write ? [`--allow-fs-write=${fixture}`] : []),
  ];
  const result = spawnSync(process.execPath, [...grants, "tools/solve-rate/main.ts", ...args], {
    cwd: ROOT,
    encoding: "utf8",
  });
  return { status: result.status, stdout: result.stdout, stderr: result.stderr };
}

/** Writes `layout` under a new folder and returns its path; the caller removes it. */
function onDisk(layout: Layout): string {
  const folder = mkdtempSync(join(tmpdir(), "solve-rate-test-"));
  for (const [name, text] of Object.entries(layout.top)) writeFileSync(join(folder, name), text);
  for (const [type, files] of Object.entries(layout.types)) {
    mkdirSync(join(folder, type));
    for (const [name, text] of Object.entries(files)) writeFileSync(join(folder, type, name), text);
  }
  return folder;
}

/** Every file under `folder` with its text, by relative path. */
function contents(folder: string): Record<string, string> {
  return Object.fromEntries(
    readdirSync(folder, { recursive: true, withFileTypes: true })
      .filter((entry) => entry.isFile())
      .map((entry) => {
        const path = join(entry.parentPath, entry.name);
        return [path.slice(folder.length + 1), readFileSync(path, "utf8")];
      })
      .sort(),
  );
}

test("the real command: an unknown command exits 2 with the usage", () => {
  const result = spawnSync(process.execPath, ["tools/solve-rate/main.ts", "frobnicate"], {
    cwd: ROOT,
    encoding: "utf8",
  });
  assert.equal(result.status, 2);
  assert.ok(result.stdout.startsWith(USAGE_START), result.stdout);
});

test("the real command: check over a folder on disk exits 0, then 1, and changes no file", () => {
  const folder = onDisk(SOUND);
  try {
    const before = contents(folder);
    const sound = main(["check", folder], folder, false);
    assert.equal(sound.status, 0, sound.stderr);
    assert.equal(sound.stdout, "checked 3 worlds: 0 broken rules\n");

    // A stray file and a folder inside a type folder: the real directory listing sees both.
    writeFileSync(join(folder, "rest-type", "notes.txt"), "x\n");
    mkdirSync(join(folder, "errand-type", "drafts"));
    const broken = main(["check", folder], folder, false);
    assert.equal(broken.status, 1, broken.stderr);
    const lines = broken.stdout.trimEnd().split("\n");
    assert.deepEqual(
      lines
        .slice(0, 2)
        .map((line) => line.split(": ")[0])
        .sort(),
      ["errand-type/drafts/", "rest-type/notes.txt"],
    );
    assert.equal(lines.at(-1), "checked 3 worlds: 2 broken rules");
    assert.deepEqual(contents(folder), { ...before, "rest-type/notes.txt": "x\n" });
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
});

test("the real command: reference writes the expected bytes to disk, and check then passes", () => {
  const withoutReferences: Layout = {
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
  const folder = onDisk(withoutReferences);
  try {
    const written = main(["reference", folder], folder, true);
    assert.equal(written.status, 0, written.stderr);
    assert.equal(
      written.stdout.split("\n").at(-2),
      "3 worlds: wrote 3 reference files, 0 unchanged, 0 broken rules",
    );
    const files = contents(folder);
    assert.equal(files["errand-type/errands.plain.reference.json"], ERRANDS_PLAIN_REFERENCE);
    assert.equal(files["errand-type/errands.folded.reference.json"], ERRANDS_FOLDED_REFERENCE);
    assert.equal(files["rest-type/naps.plain.reference.json"], NAPS_PLAIN_REFERENCE);
    assert.ok(!Object.values(files).some((text) => text.includes("\r")));

    const again = main(["reference", folder], folder, true);
    assert.equal(again.status, 0, again.stderr);
    assert.deepEqual(contents(folder), files);
    assert.equal(again.stdout, "3 worlds: wrote 0 reference files, 3 unchanged, 0 broken rules\n");

    const checked = main(["check", folder], folder, false);
    assert.equal(checked.status, 0, checked.stderr);
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
});

test("baseline reports each run and each write, and exits 0", () => {
  const result = runOver(["baseline"], snapshotOf(measured()));
  assert.equal(result.code, 0);
  assert.deepEqual(result.reads, [DEFAULT_FIXTURE]);
  assert.deepEqual(result.lines, [
    "errand-type/errands.plain [default]: solved 3 of 6 planned goals",
    "wrote errand-type/errands.plain.baseline.json",
    "1 world: wrote 1 baseline file, 0 unchanged, 0 broken rules",
  ]);
  assert.deepEqual(
    result.writes.map(({ path, text }) => [path, text]),
    [[join(DEFAULT_FIXTURE, "errand-type", "errands.plain.baseline.json"), ERRANDS_BASELINE]],
  );
});

test("baseline is named in the usage, and its usage errors read and write nothing", () => {
  const extra = runOver(["baseline", "one", "two"], snapshotOf(measured()));
  assert.equal(extra.code, 2);
  assert.ok(extra.lines[0].includes("baseline"), extra.lines[0]);
  assert.deepEqual(extra.reads, []);
  const unreadable = runOver(["baseline", "nowhere"], undefined);
  assert.equal(unreadable.code, 2);
  assert.deepEqual(unreadable.writes, []);
});

test("check over a measured fixture writes nothing, whatever its baselines hold", () => {
  const stale = measured({
    "errand-type": { ...ERRANDS_FILES, "errands.plain.baseline.json": "stale\n" },
  });
  const result = runOver(["check"], snapshotOf(stale));
  assert.equal(result.code, 0);
  assert.deepEqual(result.writes, []);
});

test("the real command: baseline writes its files and exits 0, and check writes nothing", () => {
  const folder = onDisk(measured());
  try {
    const before = contents(folder);
    const written = main(["baseline", folder], folder, true);
    assert.equal(written.status, 0, written.stderr);
    const after = { ...before, "errand-type/errands.plain.baseline.json": ERRANDS_BASELINE };
    assert.deepEqual(contents(folder), after);

    const again = main(["baseline", folder], folder, true);
    assert.equal(again.status, 0, again.stderr);
    assert.ok(again.stdout.includes("wrote 0 baseline files, 1 unchanged"), again.stdout);
    assert.deepEqual(contents(folder), after);

    const checked = main(["check", folder], folder, false);
    assert.equal(checked.status, 0, checked.stderr);
    assert.deepEqual(contents(folder), after);
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
});

test("the real command: baseline with a broken rule exits 1 and writes nothing", () => {
  const folder = onDisk(measured(undefined, undefined, "{}\n"));
  try {
    const before = contents(folder);
    const result = main(["baseline", folder], folder, true);
    assert.equal(result.status, 1, result.stderr);
    assert.ok(result.stdout.startsWith("bounds.json: "), result.stdout);
    assert.deepEqual(contents(folder), before);
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
});

test("the real command: a fixture folder that does not exist exits 2", () => {
  const missing = join(tmpdir(), "solve-rate-test-missing-folder");
  const result = main(["check", missing], missing, false);
  assert.equal(result.status, 2);
  assert.ok(result.stdout.includes(`cannot read the fixture folder '${missing}'`), result.stdout);
});

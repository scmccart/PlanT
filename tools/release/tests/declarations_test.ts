import { deepStrictEqual, notDeepStrictEqual, ok } from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import {
  readDotnetVersion,
  readRustVersion,
  readTypescriptVersion,
  RUST_LOCK_FILE,
  setDotnetVersion,
  setRustLockVersion,
  setRustVersion,
  setTypescriptLockVersion,
  setTypescriptVersion,
  TYPESCRIPT_LOCK_FILE,
} from "../src/core/declarations.ts";
import { LANGUAGE_INFO } from "../src/core/language.ts";
import { bumpMinor, format, type Version } from "../src/core/version.ts";
import type { Result } from "../src/core/result.ts";
import type { ReleaseError } from "../src/core/errors.ts";

const repoRoot: string = new URL("../../..", import.meta.url).pathname;

/** The real file's text, which every "only the version changed" test edits a copy of. */
async function readRepositoryText(path: string): Promise<string> {
  return await readFile(`${repoRoot}${path}`, "utf8");
}

/** Unwraps a success, failing the test with the error when there is none. */
function value<T>(result: Result<T>, label: string): T {
  ok(result.ok, `${label} should succeed, got ${JSON.stringify(result)}`);
  return result.value;
}

/** The indices of the lines that differ, after asserting the two texts have the same line count. */
function changedLines(before: string, after: string): readonly number[] {
  const left = before.split("\n");
  const right = after.split("\n");
  deepStrictEqual(right.length, left.length, "an edit must not add or remove lines");

  const changed: number[] = [];
  for (let index = 0; index < left.length; index++) {
    if (left[index] !== right[index]) {
      changed.push(index);
    }
  }
  return changed;
}

/** The index of the single line matching `pattern`. */
function lineIndex(text: string, pattern: RegExp): number {
  const lines = text.split("\n");
  const matches = lines.flatMap((line, index) => (pattern.test(line) ? [index] : []));
  deepStrictEqual(matches.length, 1, `expected exactly one line matching ${pattern}`);
  return matches[0];
}

test("readers parse the real declaration files", async () => {
  const dotnet = readDotnetVersion(await readRepositoryText(LANGUAGE_INFO.dotnet.declarationFile));
  const rust = readRustVersion(await readRepositoryText(LANGUAGE_INFO.rust.declarationFile));
  const typescript = readTypescriptVersion(
    await readRepositoryText(LANGUAGE_INFO.typescript.declarationFile),
  );

  for (const [label, result] of [
    ["dotnet", dotnet],
    ["rust", rust],
    ["typescript", typescript],
  ] as const) {
    const version = value(result, label);
    deepStrictEqual(typeof version.major, "number", label);
  }
});

test("setDotnetVersion changes only the VersionPrefix token", async () => {
  const before = await readRepositoryText(LANGUAGE_INFO.dotnet.declarationFile);
  const current = value(readDotnetVersion(before), "readDotnetVersion");
  const target = bumpMinor(current);

  const after = value(setDotnetVersion(before, target), "setDotnetVersion");

  const expected = lineIndex(before, /<VersionPrefix>/);
  deepStrictEqual(changedLines(before, after), [expected]);
  deepStrictEqual(
    after.split("\n")[expected],
    before.split("\n")[expected].replace(format(current), format(target)),
  );
  deepStrictEqual(value(readDotnetVersion(after), "readDotnetVersion"), target);
  // The comment above the element mentions VersionPrefix by name; it must survive untouched.
  ok(after.includes("no project under src/ may declare its own Version"));
});

test("setRustVersion changes the workspace version and all four sibling requirements only", async () => {
  const before = await readRepositoryText(LANGUAGE_INFO.rust.declarationFile);
  const current = value(readRustVersion(before), "readRustVersion");
  const target = bumpMinor(current);

  const after = value(setRustVersion(before, target), "setRustVersion");

  const expected = [
    lineIndex(before, /^version = /),
    lineIndex(before, /^planter-unification = /),
    lineIndex(before, /^planter-fact-store = /),
    lineIndex(before, /^planter-planner = /),
    lineIndex(before, /^planter-language = /),
  ].sort((left, right) => left - right);
  deepStrictEqual(changedLines(before, after), expected);

  const lines = after.split("\n");
  deepStrictEqual(lines[expected[0]], `version = "${format(target)}"`);
  ok(
    lines.includes(
      `planter-unification = { path = "crates/planter-unification", version = "=${format(target)}" }`,
    ),
    "the planter-unification requirement should be exact at the new version",
  );
  ok(
    lines.includes(
      `planter-fact-store = { path = "crates/planter-fact-store", version = "=${format(target)}" }`,
    ),
    "the planter-fact-store requirement should be exact at the new version",
  );
  ok(
    lines.includes(
      `planter-planner = { path = "crates/planter-planner", version = "=${format(target)}" }`,
    ),
    "the planter-planner requirement should be exact at the new version",
  );
  ok(
    lines.includes(
      `planter-language = { path = "crates/planter-language", version = "=${format(target)}" }`,
    ),
    "the planter-language requirement should be exact at the new version",
  );

  // Neighbouring keys that also end in `version`, and every third-party requirement, are untouched.
  for (const untouched of [
    `rust-version = "1.85"`,
    `serde = { version = "1", features = ["derive"] }`,
    `serde_json = "1"`,
    `libtest-mimic = "0.7"`,
    `proptest = "1"`,
    `criterion = "0.5"`,
  ]) {
    ok(lines.includes(untouched), `${untouched} should be untouched`);
  }

  deepStrictEqual(value(readRustVersion(after), "readRustVersion"), target);
});

test("setRustLockVersion changes only the five workspace crates' version lines", async () => {
  const before = await readRepositoryText(RUST_LOCK_FILE);
  const current = value(readRustVersion(await readRepositoryText("rust/Cargo.toml")), "read");
  const target = bumpMinor(current);

  const after = value(setRustLockVersion(before, target), "setRustLockVersion");

  const lines = before.split("\n");
  const expected = [
    "planter-fact-store",
    "planter-language",
    "planter-language-server",
    "planter-planner",
    "planter-unification",
  ]
    .map((crate) => lines.indexOf(`name = "${crate}"`) + 1)
    .sort((left, right) => left - right);
  ok(
    expected.every((index) => index > 0),
    "every workspace crate should be in the lockfile",
  );
  deepStrictEqual(changedLines(before, after), expected);

  for (const index of expected) {
    deepStrictEqual(after.split("\n")[index], `version = "${format(target)}"`);
  }
  // The lockfile's own format version on line 3 is not a package version.
  deepStrictEqual(after.split("\n")[2], `version = 4`);
});

test("setTypescriptVersion changes only the version token", async () => {
  const before = await readRepositoryText(LANGUAGE_INFO.typescript.declarationFile);
  const current = value(readTypescriptVersion(before), "readTypescriptVersion");
  const target = bumpMinor(current);

  const after = value(setTypescriptVersion(before, target), "setTypescriptVersion");

  const expected = lineIndex(before, /^ {2}"version"/);
  deepStrictEqual(changedLines(before, after), [expected]);
  deepStrictEqual(after.split("\n")[expected], `  "version": "${format(target)}",`);
  deepStrictEqual(value(readTypescriptVersion(after), "readTypescriptVersion"), target);
});

test("setTypescriptLockVersion changes only the lockfile's two version lines", async () => {
  const before = await readRepositoryText(TYPESCRIPT_LOCK_FILE);
  const current = value(
    readTypescriptVersion(await readRepositoryText(LANGUAGE_INFO.typescript.declarationFile)),
    "read",
  );
  const target = bumpMinor(current);

  const after = value(setTypescriptLockVersion(before, target), "setTypescriptLockVersion");

  // The root's own `"version"` is the first one, and the `packages[""]` entry's is the next.
  const lines = before.split("\n");
  const root = lines.findIndex((line) => /^ {2}"version"/.test(line));
  const entry = lines.findIndex((line) => /^ {6}"version"/.test(line));
  ok(root > 0 && entry > root, "both lockfile version lines should be found");
  deepStrictEqual(changedLines(before, after), [root, entry]);
  deepStrictEqual(after.split("\n")[root], `  "version": "${format(target)}",`);
  deepStrictEqual(after.split("\n")[entry], `      "version": "${format(target)}",`);
  // `lockfileVersion` and every dependency's version are not the package's version.
  deepStrictEqual(
    after.split("\n")[lines.findIndex((line) => line.includes("lockfileVersion"))],
    `  "lockfileVersion": 3,`,
  );
});

const bumped: Version = { major: 9, minor: 9, patch: 9 };

const DOTNET_FILE: string = LANGUAGE_INFO.dotnet.declarationFile;
const RUST_FILE: string = LANGUAGE_INFO.rust.declarationFile;
const TYPESCRIPT_FILE: string = LANGUAGE_INFO.typescript.declarationFile;

/** One way a real declaration file can be missing the element an editor needs. */
interface MissingCase {
  readonly label: string;
  /** The real file whose text the case damages. */
  readonly path: string;
  /** Removes or breaks the expected element, leaving the rest of the file alone. */
  readonly damage: (text: string) => string;
  readonly expected: ReleaseError;
  readonly read?: (text: string) => Result<unknown>;
  readonly set: (text: string) => Result<string>;
}

const missingCases: readonly MissingCase[] = [
  {
    label: "no <VersionPrefix> element",
    path: DOTNET_FILE,
    damage: (text: string) => text.replace(/[ \t]*<VersionPrefix>[^\n]*\n/, ""),
    expected: { kind: "DeclarationMissing", language: "dotnet", file: DOTNET_FILE },
    read: readDotnetVersion,
    set: (text: string) => setDotnetVersion(text, bumped),
  },
  {
    label: "no [workspace.package] version",
    path: RUST_FILE,
    damage: (text: string) => text.replace(/\nversion = "[^"]*"/, ""),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_FILE },
    read: readRustVersion,
    set: (text: string) => setRustVersion(text, bumped),
  },
  {
    label: "no [workspace.package] table",
    path: RUST_FILE,
    damage: (text: string) => text.replace("[workspace.package]\n", ""),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_FILE },
    read: readRustVersion,
    set: (text: string) => setRustVersion(text, bumped),
  },
  {
    label: "a sibling requirement without a version",
    path: RUST_FILE,
    damage: (text: string) =>
      text.replace(
        /(planter-fact-store = \{ path = "crates\/planter-fact-store"), version = "[^"]*"/,
        "$1",
      ),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_FILE },
    set: (text: string) => setRustVersion(text, bumped),
  },
  {
    label: "a sibling requirement absent altogether",
    path: RUST_FILE,
    damage: (text: string) => text.replace(/\nplanter-unification = [^\n]*/, ""),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_FILE },
    set: (text: string) => setRustVersion(text, bumped),
  },
  {
    label: "a crate absent from the lockfile",
    path: RUST_LOCK_FILE,
    damage: (text: string) =>
      text.replace(`name = "planter-planner"\n`, `name = "planter-planner-x"\n`),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_LOCK_FILE },
    set: (text: string) => setRustLockVersion(text, bumped),
  },
  {
    label: "planter-language absent from the lockfile",
    path: RUST_LOCK_FILE,
    damage: (text: string) =>
      text.replace(`name = "planter-language"\n`, `name = "planter-language-x"\n`),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_LOCK_FILE },
    set: (text: string) => setRustLockVersion(text, bumped),
  },
  {
    label: "planter-language-server absent from the lockfile",
    path: RUST_LOCK_FILE,
    damage: (text: string) =>
      text.replace(`name = "planter-language-server"\n`, `name = "planter-language-server-x"\n`),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_LOCK_FILE },
    set: (text: string) => setRustLockVersion(text, bumped),
  },
  {
    // `planter-language-server` starts with `planter-language`; its entry must not stand in for it.
    label: "planter-language's lockfile entry removed, leaving planter-language-server's",
    path: RUST_LOCK_FILE,
    damage: (text: string) =>
      text.replace(/\[\[package\]\]\nname = "planter-language"\n[\s\S]*?\n\n/, ""),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_LOCK_FILE },
    set: (text: string) => setRustLockVersion(text, bumped),
  },
  {
    label: "the planter-language requirement absent altogether",
    path: RUST_FILE,
    damage: (text: string) => text.replace(/\nplanter-language = [^\n]*/, ""),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_FILE },
    set: (text: string) => setRustVersion(text, bumped),
  },
  {
    // A `planter-language-server` requirement must not stand in for the missing `planter-language` one.
    label: "the planter-language requirement replaced by a planter-language-server one",
    path: RUST_FILE,
    damage: (text: string) =>
      text.replace(
        /\nplanter-language = [^\n]*/,
        '\nplanter-language-server = { path = "crates/planter-language-server", version = "=0.0.1" }',
      ),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_FILE },
    set: (text: string) => setRustVersion(text, bumped),
  },
  {
    label: "the planter-planner requirement absent altogether",
    path: RUST_FILE,
    damage: (text: string) => text.replace(/\nplanter-planner = [^\n]*/, ""),
    expected: { kind: "DeclarationMissing", language: "rust", file: RUST_FILE },
    set: (text: string) => setRustVersion(text, bumped),
  },
  {
    label: "no version key in package.json",
    path: TYPESCRIPT_FILE,
    damage: (text: string) => text.replace(/[ \t]*"version": "[^"]*",\n/, ""),
    expected: { kind: "DeclarationMissing", language: "typescript", file: TYPESCRIPT_FILE },
    read: readTypescriptVersion,
    set: (text: string) => setTypescriptVersion(text, bumped),
  },
  {
    label: "package.json that is not valid JSON",
    path: TYPESCRIPT_FILE,
    damage: (text: string) => text.replace("{", ""),
    expected: { kind: "DeclarationMissing", language: "typescript", file: TYPESCRIPT_FILE },
    read: readTypescriptVersion,
    set: (text: string) => setTypescriptVersion(text, bumped),
  },
  {
    label: "no top-level version in the lockfile",
    path: TYPESCRIPT_LOCK_FILE,
    damage: (text: string) => text.replace(/^ {2}"version": "[^"]*",\n/m, ""),
    expected: { kind: "DeclarationMissing", language: "typescript", file: TYPESCRIPT_LOCK_FILE },
    set: (text: string) => setTypescriptLockVersion(text, bumped),
  },
  {
    label: "no version on the lockfile's root package entry",
    path: TYPESCRIPT_LOCK_FILE,
    damage: (text: string) => text.replace(/^ {6}"version": "[^"]*",\n/m, ""),
    expected: { kind: "DeclarationMissing", language: "typescript", file: TYPESCRIPT_LOCK_FILE },
    set: (text: string) => setTypescriptLockVersion(text, bumped),
  },
  {
    label: "no root package entry in the lockfile",
    path: TYPESCRIPT_LOCK_FILE,
    damage: (text: string) => text.replace('    "": {', '    "x": {'),
    expected: { kind: "DeclarationMissing", language: "typescript", file: TYPESCRIPT_LOCK_FILE },
    set: (text: string) => setTypescriptLockVersion(text, bumped),
  },
  {
    label: "a lockfile that is not valid JSON",
    path: TYPESCRIPT_LOCK_FILE,
    damage: (text: string) => text.replace("{", ""),
    expected: { kind: "DeclarationMissing", language: "typescript", file: TYPESCRIPT_LOCK_FILE },
    set: (text: string) => setTypescriptLockVersion(text, bumped),
  },
];

test("every editor fails with DeclarationMissing when the element is absent", async () => {
  for (const { label, path, damage, expected, read, set } of missingCases) {
    const original = await readRepositoryText(path);
    const text = damage(original);
    // A damage that no longer matches the real file would leave it intact and test nothing.
    notDeepStrictEqual(text, original, `damaging ${label} should change the file`);

    if (read !== undefined) {
      const result = read(text);
      ok(!result.ok, `reading ${label} should fail`);
      deepStrictEqual(result.error, expected, `reading ${label}`);
    }

    const result = set(text);
    ok(!result.ok, `setting with ${label} should fail`);
    deepStrictEqual(result.error, expected, `setting with ${label}`);
  }
});

/** A `package.json` whose top-level `"version"` is not the first thing that looks like one. */
interface AwkwardCase {
  readonly label: string;
  readonly before: string;
  readonly after: string;
}

// The top-level key is located structurally, so nothing earlier in the file can stand in for it.
const awkwardCases: readonly AwkwardCase[] = [
  {
    label: "a nested version holding the same value",
    before: `{
  "name": "@scmccart/planter",
  "compilerOptions": { "version": "0.1.0" },
  "version": "0.1.0"
}`,
    after: `{
  "name": "@scmccart/planter",
  "compilerOptions": { "version": "0.1.0" },
  "version": "0.2.0"
}`,
  },
  {
    label: "a nested version holding a different value",
    before: `{
  "imports": { "version": "9.9.9" },
  "version": "0.1.0"
}`,
    after: `{
  "imports": { "version": "9.9.9" },
  "version": "0.2.0"
}`,
  },
  {
    label: "braces inside an earlier string value",
    before: `{
  "description": "uses {braces} and a } brace",
  "version": "0.1.0"
}`,
    after: `{
  "description": "uses {braces} and a } brace",
  "version": "0.2.0"
}`,
  },
  {
    label: "an escaped quote inside an earlier string value",
    before: `{
  "description": "a \\" quote and { a brace",
  "version": "0.1.0"
}`,
    after: `{
  "description": "a \\" quote and { a brace",
  "version": "0.2.0"
}`,
  },
  {
    label: "a current token holding a regex metacharacter",
    before: `{
  "version": "1.0.0+build"
}`,
    after: `{
  "version": "0.2.0"
}`,
  },
  {
    label: "an array of objects before the declaration",
    before: `{
  "workspace": [{ "version": "0.1.0" }],
  "version": "0.1.0"
}`,
    after: `{
  "workspace": [{ "version": "0.1.0" }],
  "version": "0.2.0"
}`,
  },
];

test("setTypescriptVersion edits the top-level version and nothing else", () => {
  for (const { label, before, after } of awkwardCases) {
    const result = setTypescriptVersion(before, { major: 0, minor: 2, patch: 0 });
    ok(result.ok, `${label} should succeed, got ${JSON.stringify(result)}`);
    deepStrictEqual(result.value, after, label);
  }
});

test("setTypescriptVersion fails when only a nested version exists", () => {
  const text = `{
  "compilerOptions": { "version": "0.1.0" }
}`;

  const result = setTypescriptVersion(text, { major: 0, minor: 2, patch: 0 });

  ok(!result.ok, "a nested version is not a declaration");
  deepStrictEqual(result.error, {
    kind: "DeclarationMissing",
    language: "typescript",
    file: TYPESCRIPT_FILE,
  });
});

const target: Version = { major: 0, minor: 2, patch: 0 };

test("setTypescriptLockVersion ignores a dependency's version that comes first", () => {
  const before = `{
  "name": "@scmccart/planter",
  "packages": {
    "node_modules/x": {
      "version": "1.0.0"
    },
    "": {
      "name": "@scmccart/planter",
      "version": "0.1.0"
    }
  },
  "lockfileVersion": 3,
  "version": "0.1.0"
}
`;

  const result = setTypescriptLockVersion(before, target);

  ok(result.ok, `should succeed, got ${JSON.stringify(result)}`);
  deepStrictEqual(
    result.value,
    before
      .replace(`"version": "0.1.0"\n    }`, `"version": "0.2.0"\n    }`)
      .replace(`"version": "0.1.0"\n}`, `"version": "0.2.0"\n}`),
  );
});

test("setTypescriptLockVersion fails when only a dependency has a version", () => {
  const before = `{
  "name": "@scmccart/planter",
  "version": "0.1.0",
  "packages": {
    "": {
      "name": "@scmccart/planter"
    },
    "node_modules/x": {
      "version": "1.0.0"
    }
  }
}
`;

  const result = setTypescriptLockVersion(before, target);

  ok(!result.ok, "a dependency's version is not the root entry's");
  deepStrictEqual(result.error, {
    kind: "DeclarationMissing",
    language: "typescript",
    file: TYPESCRIPT_LOCK_FILE,
  });
});

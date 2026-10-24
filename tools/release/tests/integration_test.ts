/**
 * The shell against a temporary git repository: the real `git` CLI, a real history, and the
 * read-only commands run over it. Every repository lives under `mkdtemp()`; nothing here
 * ever writes to the repository this file is in.
 */

import { deepStrictEqual, ok } from "node:assert/strict";
import { test } from "node:test";
import { mkdir, mkdtemp, readdir, readFile, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { spawnAndWait } from "../src/shell/process.ts";
import { rejectsWith } from "./rejects_with.ts";
import { breakingFooter, createGit, ProcessFailure } from "../src/shell/git.ts";
import { runDetect, runNotes, runPlan } from "../src/shell/commands.ts";
import { detect, resolveReleased } from "../src/core/detect.ts";
import { LANGUAGE_INFO, type Language } from "../src/core/language.ts";
import type { Released } from "../src/core/policy.ts";
import type { Git } from "../src/shell/ports.ts";

/** Runs one `git` command in a temporary repository and returns its stdout. */
async function git(dir: string, ...args: string[]): Promise<string> {
  const result = await spawnAndWait("git", args, { cwd: dir });
  ok(result.spawned, "git could not be spawned");
  ok(result.code === 0, `git ${args.join(" ")} failed: ${result.stderr}`);
  return result.stdout;
}

/** A fresh repository with an identity of its own, so the ambient git config is never consulted. */
async function newRepo(): Promise<string> {
  const dir = await mkdtemp(join(tmpdir(), "plant-release-"));
  await git(dir, "init", "-q", "-b", "main");
  await git(dir, "config", "user.email", "release-tool@example.invalid");
  await git(dir, "config", "user.name", "Release Tool Test");
  return dir;
}

/** Writes a file and the directories above it. */
async function write(dir: string, path: string, text: string): Promise<void> {
  const full = `${dir}/${path}`;
  await mkdir(full.slice(0, full.lastIndexOf("/")), { recursive: true });
  await writeFile(full, text);
}

/** `rust/Cargo.toml` as the real workspace shapes it: the version and both sibling requirements. */
function rustManifest(version: string): string {
  return `[workspace]
members = ["crates/plant-planner"]

[workspace.package]
version = "${version}"
edition = "2024"

[workspace.dependencies]
plant-unification = { path = "crates/plant-unification", version = "=${version}" }
plant-fact-store = { path = "crates/plant-fact-store", version = "=${version}" }
`;
}

/** `typescript/package.json` and its lockfile, which npm keeps in step by writing the version twice. */
function typescriptManifest(version: string): string {
  return `{\n  "name": "@scmccart/plant",\n  "version": "${version}",\n  "license": "MIT"\n}\n`;
}

/** `typescript/package-lock.json` as npm writes it: the version at the root and on the root entry. */
function typescriptLock(version: string): string {
  return `{
  "name": "@scmccart/plant",
  "version": "${version}",
  "lockfileVersion": 3,
  "requires": true,
  "packages": {
    "": {
      "name": "@scmccart/plant",
      "version": "${version}",
      "license": "MIT"
    },
    "node_modules/typescript": {
      "version": "6.0.3"
    }
  }
}
`;
}

/** The three declaration files as the real repository shapes them, at one version. */
async function writeDeclarations(dir: string, version: string): Promise<void> {
  await write(
    dir,
    LANGUAGE_INFO.dotnet.declarationFile,
    `<Project>\n  <PropertyGroup>\n    <VersionPrefix>${version}</VersionPrefix>\n  </PropertyGroup>\n</Project>\n`,
  );
  await write(dir, LANGUAGE_INFO.rust.declarationFile, rustManifest(version));
  await write(dir, LANGUAGE_INFO.typescript.declarationFile, typescriptManifest(version));
  await write(dir, "typescript/package-lock.json", typescriptLock(version));
}

/** Commits everything in the working tree under one subject (and optional body). */
async function commit(dir: string, subject: string, body?: string): Promise<string> {
  await git(dir, "add", "-A");
  const message = body === undefined ? subject : `${subject}\n\n${body}`;
  const scratch = await mkdtemp(join(tmpdir(), "plant-release-message-"));
  const file = join(scratch, "message.txt");
  await writeFile(file, message);
  await git(dir, "commit", "-q", "-F", file);
  await rm(scratch, { recursive: true, force: true });
  return (await git(dir, "rev-parse", "HEAD")).trim();
}

/** Collects the lines a command writes. */
function collector(): { lines: string[]; write: (line: string) => void } {
  const lines: string[] = [];
  return { lines, write: (line: string) => lines.push(line) };
}

/** The declaration-change shas of every language, as `detect` wants them. */
async function declarationShas(
  adapter: Git,
  released: Released,
): Promise<Record<Language, string | null>> {
  return {
    dotnet: await adapter.declarationSha("dotnet", released.dotnet.ref),
    rust: await adapter.declarationSha("rust", released.rust.ref),
    typescript: await adapter.declarationSha("typescript", released.typescript.ref),
  };
}

/** Each language's last release in a temporary repository. */
async function resolveFrom(adapter: Git): Promise<Released> {
  const released = resolveReleased({
    dotnet: await adapter.tags(LANGUAGE_INFO.dotnet.tagPrefix),
    rust: await adapter.tags(LANGUAGE_INFO.rust.tagPrefix),
    typescript: await adapter.tags(LANGUAGE_INFO.typescript.tagPrefix),
  });
  ok(released.ok);
  return released.value;
}

// The single most important behavior in this task: the tag goes on the commit that changed the
// declared version, not on the last commit that happened to touch the declaration file.
test("a later edit to the declaration file does not move the pending tag's sha", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");

  await write(dir, "rust/crates/plant-planner/src/lib.rs", "// a fix\n");
  await commit(dir, "fix(rust): handle an empty goal (#12)");

  // Only Rust bumps: a patch release of one language leaves the other two declarations alone.
  await write(dir, LANGUAGE_INFO.rust.declarationFile, rustManifest("0.1.1"));
  await write(
    dir,
    "rust/CHANGELOG.md",
    "# Changelog\n\n## 0.1.1 - 2026-09-17\n\n### Fixes\n\n- handle an empty goal (#12)\n",
  );
  const releaseSha = await commit(dir, "chore: release rust 0.1.1 (#13)");

  // Touches `rust/Cargo.toml` again, without changing the version it declares.
  const manifest = await readFile(`${dir}/${LANGUAGE_INFO.rust.declarationFile}`, "utf8");
  await write(dir, LANGUAGE_INFO.rust.declarationFile, `${manifest}serde = "1.0.210"\n`);
  await commit(dir, "deps(rust): bump serde to 1.0.210 (#14)");

  const adapter = createGit(dir);
  const released = await resolveFrom(adapter);
  const declared = {
    dotnet: await adapter.declaredVersion("dotnet", "HEAD"),
    rust: await adapter.declaredVersion("rust", "HEAD"),
    typescript: await adapter.declaredVersion("typescript", "HEAD"),
  };
  ok(declared.dotnet.ok && declared.rust.ok && declared.typescript.ok);

  const pending = detect(
    released,
    {
      dotnet: declared.dotnet.value,
      rust: declared.rust.value,
      typescript: declared.typescript.value,
    },
    await declarationShas(adapter, released),
  );

  ok(pending.ok, "expected rust to be pending");
  deepStrictEqual(pending.value.length, 1);
  deepStrictEqual(pending.value[0].tag, "rust-v0.1.1");
  deepStrictEqual(pending.value[0].sha, releaseSha);
});

// The design's "First run after this epic merges".
test("a repository with only v0.1.0 and non-conventional subjects plans nothing", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 12: post-port hardening");
  await git(dir, "tag", "v0.1.0");

  await write(dir, "rust/crates/plant-planner/src/lib.rs", "// work\n");
  await commit(dir, "Epic 13: equality and rendering parity");
  await write(dir, "dotnet/src/PlanT/Planner.cs", "// work\n");
  await commit(dir, "Epic 14: benchmarks");

  const { lines, write: writeLine } = collector();
  const code = await runPlan(createGit(dir), writeLine);

  deepStrictEqual(code, 0);
  ok(lines.join("\n").includes("Nothing to release"));

  // The same repository with one conventional commit does plan a release, so the empty plan above
  // is the policy's answer and not a command that never looked.
  await write(dir, "rust/crates/plant-planner/src/lib.rs", "// a fix\n");
  await commit(dir, "fix(rust): handle an empty goal (#12)");
  const second = collector();

  deepStrictEqual(await runPlan(createGit(dir), second.write), 0);
  ok(second.lines.join("\n").includes("0.1.1"));
});

test("detect writes the pending tags to GITHUB_OUTPUT as one JSON line", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");
  await writeDeclarations(dir, "0.2.0");
  const releaseSha = await commit(
    dir,
    "chore: release dotnet 0.2.0, rust 0.2.0, typescript 0.2.0 (#20)",
  );

  const outputPath = `${dir}/github-output`;
  const { lines, write: writeLine } = collector();
  const code = await runDetect(createGit(dir), {}, writeLine, outputPath);

  deepStrictEqual(code, 0);
  const written = await readFile(outputPath, "utf8");
  deepStrictEqual(written.split("\n").filter((line) => line !== "").length, 1);
  const [name, value] = written.trim().split(/=(.*)/s);
  deepStrictEqual(name, "pending");
  const pending = JSON.parse(value);
  deepStrictEqual(
    pending.map((tag: { tag: string }) => tag.tag),
    ["dotnet-v0.2.0", "rust-v0.2.0", "typescript-v0.2.0"],
  );
  deepStrictEqual(
    pending.every((tag: { sha: string }) => tag.sha === releaseSha),
    true,
  );
  ok(lines.join("\n").includes("dotnet-v0.2.0"));
});

test("the manual path returns an existing tag, and fails with TagNotFound without one", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");
  await writeDeclarations(dir, "0.2.0");
  const releaseSha = await commit(
    dir,
    "chore: release dotnet 0.2.0, rust 0.2.0, typescript 0.2.0 (#20)",
  );
  await git(dir, "tag", "-a", "dotnet-v0.2.0", "-m", "PlanT for .NET 0.2.0");

  const found = collector();
  const outputPath = `${dir}/github-output`;
  deepStrictEqual(
    await runDetect(
      createGit(dir),
      { language: "dotnet", version: "0.2.0" },
      found.write,
      outputPath,
    ),
    0,
  );
  deepStrictEqual(
    JSON.parse((await readFile(outputPath, "utf8")).trim().slice("pending=".length)),
    [{ language: "dotnet", version: "0.2.0", tag: "dotnet-v0.2.0", sha: releaseSha }],
  );

  const missing = collector();
  const code = await runDetect(
    createGit(dir),
    { language: "rust", version: "0.2.0" },
    missing.write,
    `${dir}/unused-output`,
  );

  ok(code !== 0, "a version that was never tagged must fail");
  ok(missing.lines.join("\n").includes("::error::"));
  ok(missing.lines.join("\n").includes("rust-v0.2.0"));
});

test("a drifted declaration exits non-zero with an ::error:: annotation", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");
  await writeDeclarations(dir, "0.1.5");
  await commit(dir, "chore: hand-edit the versions");

  const { lines, write: writeLine } = collector();
  const code = await runDetect(createGit(dir), {}, writeLine, `${dir}/github-output`);

  ok(code !== 0);
  ok(lines.join("\n").includes("::error::"));
  ok(lines.join("\n").includes("not a legal next version"));
});

test("notes prints one version's changelog section and fails when there is none", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await write(
    dir,
    LANGUAGE_INFO.rust.changelogPath,
    "# Changelog\n\n## 0.1.1 - 2026-09-17\n\n### Fixes\n\n- handle an empty goal (#12)\n",
  );
  await commit(dir, "chore: release rust 0.1.1");

  const found = collector();
  deepStrictEqual(await runNotes(createGit(dir), "rust", "0.1.1", found.write), 0);
  ok(found.lines.join("\n").includes("## 0.1.1 - 2026-09-17"));
  ok(found.lines.join("\n").includes("handle an empty goal (#12)"));

  const missing = collector();
  ok((await runNotes(createGit(dir), "rust", "0.9.9", missing.write)) !== 0);
  ok(missing.lines.join("\n").includes("::error::"));
});

test("the adapter reads first-parent commits with their subjects, bodies, and files", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");

  await write(dir, "rust/crates/plant-planner/src/lib.rs", "// one\n");
  await commit(
    dir,
    "feat(rust): add plan repair (#12)",
    "A body with a blank line\n\nand \x1f an odd byte.",
  );
  await write(dir, "corpus/Domains/blocks.json", "{}\n");
  await commit(dir, "fix(corpus)!: correct expected plan cost (#13)");
  await write(dir, "dotnet/src/PlanT/Planner.cs", "// two\n");
  await commit(dir, "Epic 14: benchmarks");

  // A real merge commit: its file list must be its first-parent diff, not empty.
  await git(dir, "checkout", "-q", "-b", "side");
  await write(dir, "typescript/src/planner/mod.ts", "export {};\n");
  await commit(dir, "feat(typescript): stub the planner (#14)");
  await git(dir, "checkout", "-q", "main");
  await git(dir, "merge", "-q", "--no-ff", "side", "-m", "feat: merge the typescript stub (#15)");

  const commits = await createGit(dir).commitsAfter("v0.1.0");

  deepStrictEqual(
    commits.map((one) => one.title?.subject ?? null),
    ["add plan repair", "correct expected plan cost", null, "merge the typescript stub"],
  );
  deepStrictEqual(commits[0].files, ["rust/crates/plant-planner/src/lib.rs"]);
  deepStrictEqual(commits[1].files, ["corpus/Domains/blocks.json"]);
  deepStrictEqual(commits[3].files, ["typescript/src/planner/mod.ts"]);
  deepStrictEqual(
    commits.map((one) => one.breakingFooter),
    [false, false, false, false],
  );
});

test("the adapter reads a BREAKING CHANGE footer out of the commit body", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");

  await write(dir, "rust/crates/plant-planner/src/lib.rs", "// one\n");
  await commit(
    dir,
    "refactor(rust): fold the clobber check in (#16)",
    "BREAKING CHANGE: Planner::plan now takes a goal set.",
  );
  await write(dir, "rust/crates/plant-planner/src/lib.rs", "// two\n");
  await commit(
    dir,
    "refactor(rust): rename a local (#17)",
    "We considered a BREAKING CHANGE: but did not make one.",
  );

  const commits = await createGit(dir).commitsAfter("v0.1.0");

  deepStrictEqual(
    commits.map((one) => one.breakingFooter),
    [true, false],
  );
});

test("a footer is recognised at the start of a line, in either spelling", () => {
  deepStrictEqual(breakingFooter("BREAKING CHANGE: it moved"), true);
  deepStrictEqual(breakingFooter("BREAKING-CHANGE: it moved"), true);
  deepStrictEqual(breakingFooter("Some prose.\n\nBREAKING-CHANGE: it moved\n"), true);
  deepStrictEqual(breakingFooter("we discussed a BREAKING CHANGE: and declined"), false);
  deepStrictEqual(breakingFooter("BREAKING CHANGES are documented in the guide"), false);
  deepStrictEqual(breakingFooter(""), false);
});

test("the adapter lists a language's tags and resolves refs, absent ones as null", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  const first = await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");
  await git(dir, "tag", "dotnet-v0.2.0");
  await git(dir, "tag", "dotnet-v0.10.0");
  await git(dir, "tag", "rust-v0.2.0");

  const adapter = createGit(dir);

  deepStrictEqual([...(await adapter.tags("dotnet-v"))].sort(), [
    "dotnet-v0.10.0",
    "dotnet-v0.2.0",
  ]);
  deepStrictEqual(await adapter.tags("typescript-v"), []);
  deepStrictEqual(await adapter.resolve("dotnet-v0.10.0"), first);
  deepStrictEqual(await adapter.resolve("typescript-v9.9.9"), null);
  deepStrictEqual(await adapter.fileAt("HEAD", "no/such/file.txt"), null);
});

// A declaration that is absent, or present but unparseable, differs from any parsed version: that
// is what lets the first commit to declare a version be found as the one that changed it.
test("a declaration appearing for the first time counts as a version change", async () => {
  const dir = await newRepo();
  await write(dir, "README.md", "PlanT\n");
  await commit(dir, "Epic 10: multi-language layout");
  await git(dir, "tag", "v0.1.0");
  await writeDeclarations(dir, "0.2.0");
  const declaring = await commit(
    dir,
    "chore: release dotnet 0.2.0, rust 0.2.0, typescript 0.2.0 (#20)",
  );
  await write(dir, "docs/guide/releasing.md", "how to release\n");
  await commit(dir, "docs: describe the release flow (#21)");

  const adapter = createGit(dir);

  deepStrictEqual(await adapter.declarationSha("dotnet", "v0.1.0"), declaring);
  deepStrictEqual(await adapter.declarationSha("rust", "v0.1.0"), declaring);
  deepStrictEqual(await adapter.declarationSha("typescript", "v0.1.0"), declaring);
});

test("a language whose declaration never changed has no version-changing commit", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");
  await write(dir, "rust/crates/plant-planner/src/lib.rs", "// one\n");
  await commit(dir, "fix(rust): handle an empty goal (#12)");

  deepStrictEqual(await createGit(dir).declarationSha("rust", "v0.1.0"), null);
});

// `actions/checkout` fetches one commit by default. In a shallow clone `git` reports no parent at
// the graft boundary, which would name the boundary commit as the version change — the wrong
// commit to tag. The tool refuses rather than answering wrongly.
test("a shallow clone is refused rather than answered from", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");
  await writeDeclarations(dir, "0.2.0");
  await commit(dir, "chore: release dotnet 0.2.0, rust 0.2.0, typescript 0.2.0 (#20)");

  const shallow = await mkdtemp(join(tmpdir(), "plant-release-shallow-"));
  await git(shallow, "clone", "--depth", "1", "--no-local", `file://${dir}`, shallow);
  const adapter = createGit(shallow);

  await rejectsWith(() => adapter.declarationSha("rust", "HEAD~1"), ProcessFailure, "shallow");
  await rejectsWith(() => adapter.commitsAfter("HEAD~1"), ProcessFailure, "shallow");
});

// A mis-cut tag — one whose name disagrees with what the declaration held at that commit — leaves
// a pending version with no commit to release at. It must be an annotation and an exit code, never
// a stack trace, in the tool that gates releases.
test("a mis-cut release tag is refused with an annotation, not a stack trace", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.4.0");
  await commit(dir, "chore: release dotnet 0.4.0, rust 0.4.0, typescript 0.4.0 (#30)");
  await git(dir, "tag", "dotnet-v0.4.0");
  await git(dir, "tag", "typescript-v0.4.0");
  // Cut at a commit whose `rust/Cargo.toml` already said 0.4.0.
  await git(dir, "tag", "rust-v0.3.4");
  await write(dir, "rust/crates/plant-planner/src/lib.rs", "// unrelated\n");
  await commit(dir, "feat(rust): an unrelated change (#31)");

  const { lines, write: writeLine } = collector();
  const code = await runDetect(createGit(dir), {}, writeLine, `${dir}/github-output`);

  ok(code !== 0);
  const message = lines.join("\n");
  ok(message.includes("::error::"));
  ok(message.includes("rust-v0.3.4 (which claims 0.3.4)"));
  ok(message.includes("rust declares 0.4.0"));
  ok(message.includes("rust/Cargo.toml"));
});

/** Runs the real CLI in a temporary repository, the way a workflow step does. */
async function cli(dir: string, ...args: string[]): Promise<{ code: number; output: string }> {
  const result = await spawnAndWait(
    process.execPath,
    [fileURLToPath(new URL("../main.ts", import.meta.url)), ...args],
    { cwd: dir },
  );
  ok(result.spawned, "the CLI could not be spawned");
  return { code: result.code, output: result.stdout + result.stderr };
}

// The documented recovery procedure runs `detect` by language and version. An abbreviated or
// misspelled flag must not silently become automatic detection, which finds nothing pending once
// the tag exists and so does nothing at all.
test("detect rejects unknown and malformed arguments instead of ignoring them", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");
  await git(dir, "tag", "dotnet-v0.1.0");

  for (const args of [
    ["detect", "-l", "dotnet", "-v", "0.1.0"],
    ["detect", "--lang", "dotnet", "--version", "0.1.0"],
    ["detect", "--language", "dotnet", "extra", "--version", "0.1.0"],
    ["detect", "--language", "--version", "0.1.0"],
    ["detect", "--language", "dotnet", "--language", "rust", "--version", "0.1.0"],
  ]) {
    const { code, output } = await cli(dir, ...args);

    ok(code !== 0, `${args.join(" ")} should be rejected, exited ${code}`);
    ok(output.includes("::error::"));
    ok(output.includes("--language <language> --version <version>"));
  }
});

test("detect keeps its half-given flag error and its working manual form", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");
  await git(dir, "tag", "dotnet-v0.1.0");

  const half = await cli(dir, "detect", "--language", "dotnet");
  ok(half.code !== 0);
  ok(half.output.includes("::error::"));
  ok(half.output.includes("given together"));

  const versionOnly = await cli(dir, "detect", "--version", "0.1.0");
  ok(versionOnly.code !== 0);
  ok(versionOnly.output.includes("given together"));

  const manual = await cli(dir, "detect", "--language", "dotnet", "--version", "0.1.0");
  deepStrictEqual(manual.code, 0);
  ok(manual.output.includes("dotnet-v0.1.0"));

  const automatic = await cli(dir, "detect");
  deepStrictEqual(automatic.code, 0);
  ok(automatic.output.includes("[]"));
});

// The same shape as a mis-cut tag, reached from the other side: `main` was reset behind its own
// release tag, so the tag is not a first-parent ancestor of HEAD and the window is empty.
test("a branch reset behind its own release tag is refused with an annotation", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.1");
  const parent = await commit(
    dir,
    "chore: release dotnet 0.1.1, rust 0.1.1, typescript 0.1.1 (#40)",
  );
  await write(dir, "rust/crates/plant-planner/src/lib.rs", "// later\n");
  await commit(dir, "feat(rust): a later change (#41)");
  await git(dir, "tag", "rust-v0.1.0");
  await git(dir, "tag", "dotnet-v0.1.1");
  await git(dir, "tag", "typescript-v0.1.1");
  await git(dir, "reset", "-q", "--hard", parent);

  const { lines, write: writeLine } = collector();
  const code = await runDetect(createGit(dir), {}, writeLine, `${dir}/github-output`);

  ok(code !== 0);
  ok(lines.join("\n").includes("::error::"));
  ok(lines.join("\n").includes("rust-v0.1.0"));
  ok(lines.join("\n").includes("disagree about history"));
});

// The CLI's contract is that every failure is an annotation and an exit code. An output file that
// cannot be written is the shell's own failure, and is reported the same way.
test("detect reports an unwritable GITHUB_OUTPUT path instead of throwing", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");

  const outputPath = `${dir}/no/such/directory/github-output`;
  const { lines, write: writeLine } = collector();
  const code = await runDetect(createGit(dir), {}, writeLine, outputPath);

  ok(code !== 0, "an unwritable output path must not exit 0");
  const message = lines.join("\n");
  ok(message.includes("::error::"));
  ok(message.includes(outputPath));
  ok(/no such file or directory/i.test(message));
  // Nothing is printed as though it succeeded: a failed run must not look half-successful.
  deepStrictEqual(
    lines.filter((line) => line.startsWith("[")),
    [],
  );
});

// The normal shape of a local dry run: no `$GITHUB_OUTPUT` at all. The tags go to stdout and no
// file is written.
test("detect prints the pending tags and writes no file when GITHUB_OUTPUT is unset", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");
  await writeDeclarations(dir, "0.2.0");
  await commit(dir, "chore: release dotnet 0.2.0, rust 0.2.0, typescript 0.2.0 (#20)");

  const { lines, write: writeLine } = collector();
  const code = await runDetect(createGit(dir), {}, writeLine, undefined);

  deepStrictEqual(code, 0);
  ok(lines.join("\n").includes("dotnet-v0.2.0"));
  deepStrictEqual((await readdir(dir)).includes("github-output"), false);
});

// `.output()` rejects when the executable cannot be spawned at all, before any exit code exists —
// so neither `run` nor `tryRun` sees it as a command that failed. It must still reach the CLI's
// documented form: a non-zero exit with an annotation, not an uncaught exception.
test("a git that cannot be spawned is an annotation, not an uncaught exception", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await commit(dir, "Epic 13: equality and rendering parity");
  await git(dir, "tag", "v0.1.0");

  for (const command of [["detect"], ["plan"], ["notes", "rust", "0.1.0"]]) {
    const result = await spawnAndWait(
      process.execPath,
      [fileURLToPath(new URL("../main.ts", import.meta.url)), ...command],
      // Nothing on `PATH`, so `git` cannot be found. Node itself is run by absolute path.
      { cwd: dir, env: { PATH: "" } },
    );
    ok(result.spawned, "the CLI could not be spawned");
    const { code } = result;
    const output = result.stdout + result.stderr;

    ok(code !== 0, `${command.join(" ")} should fail without git`);
    ok(output.includes("::error::"));
    ok(output.includes("could not run git"));
    deepStrictEqual(output.includes("Uncaught"), false, output);
  }
});

// A leading UTF-8 byte-order mark is not part of the text: the decoder the port is specified
// against drops it, so a declaration saved by an editor that writes one still reads its version.
test("a committed declaration with a leading BOM still reads its version", async () => {
  const dir = await newRepo();
  await writeDeclarations(dir, "0.1.0");
  await write(dir, LANGUAGE_INFO.typescript.declarationFile, `﻿${typescriptManifest("0.1.0")}`);
  await commit(dir, "Epic 13: equality and rendering parity");

  const adapter = createGit(dir);
  const declared = await adapter.declaredVersion("typescript", "HEAD");
  const text = await adapter.fileAt("HEAD", LANGUAGE_INFO.typescript.declarationFile);

  deepStrictEqual(declared, { ok: true, value: { major: 0, minor: 1, patch: 0 } });
  ok(text !== null && !text.startsWith("﻿"), "the BOM must not reach the caller");
});

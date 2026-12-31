/**
 * Shared fixtures for the tests that build a temporary git repository: the real `git` CLI, a
 * repository with an identity of its own, and the declaration files as the real repository
 * shapes them. Every repository lives under `mkdtemp()`. This module registers no tests.
 */

import { ok } from "node:assert/strict";
import { mkdir, mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { spawnAndWait } from "../src/shell/process.ts";

/** Runs one `git` command in a temporary repository and returns its stdout. */
export async function git(dir: string, ...args: string[]): Promise<string> {
  const result = await spawnAndWait("git", args, { cwd: dir });
  ok(result.spawned, "git could not be spawned");
  ok(result.code === 0, `git ${args.join(" ")} failed: ${result.stderr}`);
  return result.stdout;
}

/** A fresh repository with an identity of its own, so the ambient git config is never consulted. */
export async function newRepo(prefix = "planter-release-"): Promise<string> {
  const dir = await mkdtemp(join(tmpdir(), prefix));
  await git(dir, "init", "-q", "-b", "main");
  await git(dir, "config", "user.email", "release-tool@example.invalid");
  await git(dir, "config", "user.name", "Release Tool Test");
  return dir;
}

/** Writes a file and the directories above it. */
export async function write(dir: string, path: string, text: string): Promise<void> {
  const full = `${dir}/${path}`;
  await mkdir(full.slice(0, full.lastIndexOf("/")), { recursive: true });
  await writeFile(full, text);
}

/** `rust/Cargo.toml` as the real workspace shapes it: the version and all four sibling requirements. */
export function rustManifest(version: string): string {
  return `[workspace]
members = ["crates/planter-planner"]

[workspace.package]
version = "${version}"
edition = "2024"

[workspace.dependencies]
planter-unification = { path = "crates/planter-unification", version = "=${version}" }
planter-fact-store = { path = "crates/planter-fact-store", version = "=${version}" }
planter-planner = { path = "crates/planter-planner", version = "=${version}" }
planter-language = { path = "crates/planter-language", version = "=${version}" }
`;
}

/** `typescript/package.json` and its lockfile, which npm keeps in step by writing the version twice. */
export function typescriptManifest(version: string): string {
  return `{\n  "name": "@scmccart/planter",\n  "version": "${version}",\n  "license": "MIT"\n}\n`;
}

/** `typescript/package-lock.json` as npm writes it: the version at the root and on the root entry. */
export function typescriptLock(version: string): string {
  return `{
  "name": "@scmccart/planter",
  "version": "${version}",
  "lockfileVersion": 3,
  "requires": true,
  "packages": {
    "": {
      "name": "@scmccart/planter",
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

/** `dotnet/Directory.Build.props` as the real repository shapes it: one `VersionPrefix`. */
export function dotnetManifest(version: string): string {
  return `<Project>\n  <PropertyGroup>\n    <VersionPrefix>${version}</VersionPrefix>\n  </PropertyGroup>\n</Project>\n`;
}

/** Commits everything in the working tree under one subject (and optional body). */
export async function commit(dir: string, subject: string, body?: string): Promise<string> {
  await git(dir, "add", "-A");
  const message = body === undefined ? subject : `${subject}\n\n${body}`;
  const scratch = await mkdtemp(join(tmpdir(), "planter-release-message-"));
  const file = join(scratch, "message.txt");
  await writeFile(file, message);
  await git(dir, "commit", "-q", "-F", file);
  await rm(scratch, { recursive: true, force: true });
  return (await git(dir, "rev-parse", "HEAD")).trim();
}

/** Collects the lines a command writes. */
export function collector(): { lines: string[]; write: (line: string) => void } {
  const lines: string[] = [];
  return { lines, write: (line: string) => lines.push(line) };
}

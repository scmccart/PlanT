/**
 * Reading and writing each language's one version declaration.
 *
 * Every editor is a targeted text edit: it replaces the version tokens and nothing else, so
 * comments, whitespace, and key order come through byte-identical. The functions take and return
 * text — reading and writing files is the shell's job.
 *
 * Rust and TypeScript have mirrors (see the design's "Version declarations — one per language"):
 * Rust's `[workspace.dependencies]` carries an exact `=X.Y.Z` requirement on each packaged sibling
 * and `Cargo.lock` records the five workspace crates' versions; TypeScript's
 * `package-lock.json` records the package's version at the root and on its root entry.
 */

import { type Language, LANGUAGE_INFO } from "./language.ts";
import { err, ok, type Result } from "./result.ts";
import { format, parse, type Version } from "./version.ts";

/** The Rust lockfile, which mirrors `rust/Cargo.toml`'s version but is not a declaration itself. */
export const RUST_LOCK_FILE = "rust/Cargo.lock";

/**
 * The TypeScript lockfile, which mirrors `typescript/package.json`'s version in two places but is
 * not a declaration itself. `npm ci` does not notice when either drifts from the manifest.
 */
export const TYPESCRIPT_LOCK_FILE = "typescript/package-lock.json";

/** The workspace crates the lockfile records, in the order they appear in `rust/Cargo.toml`. */
const RUST_CRATES: readonly string[] = [
  "planter-unification",
  "planter-fact-store",
  "planter-planner",
  "planter-language",
  "planter-language-server",
];

/** The siblings other crates depend on, which therefore need an exact version requirement. */
const RUST_SIBLINGS: readonly string[] = [
  "planter-unification",
  "planter-fact-store",
  "planter-planner",
  "planter-language",
];

/** One token to overwrite: the span it occupies and the text to put there. */
interface Edit {
  readonly start: number;
  readonly end: number;
  readonly text: string;
}

/** The span of a capture group. The pattern must carry the `d` flag. */
function span(match: RegExpExecArray, group: number, offset = 0): { start: number; end: number } {
  const indices = match.indices?.[group];
  if (indices === undefined) {
    throw new Error("the pattern must be compiled with the `d` flag");
  }
  return { start: indices[0] + offset, end: indices[1] + offset };
}

/** The version a matched token holds, or the file's `DeclarationMissing` when there is no match. */
function readToken(
  match: RegExpExecArray | null,
  group: number,
  language: Language,
  file: string,
): Result<Version> {
  return match === null ? err({ kind: "DeclarationMissing", language, file }) : parse(match[group]);
}

/** Overwrites every token at once, so a file is never left partially edited. */
function applyEdits(
  text: string,
  edits: readonly (Edit | null)[],
  language: Language,
  file: string,
): Result<string> {
  if (edits.some((edit) => edit === null)) {
    return err({ kind: "DeclarationMissing", language, file });
  }

  let edited = text;
  const present = edits.filter((edit): edit is Edit => edit !== null);
  for (const edit of [...present].sort((left, right) => right.start - left.start)) {
    edited = edited.slice(0, edit.start) + edit.text + edited.slice(edit.end);
  }
  return ok(edited);
}

const VERSION_PREFIX = /<VersionPrefix>([^<]*)<\/VersionPrefix>/d;

/** The `<VersionPrefix>` every .NET package inherits. */
export function readDotnetVersion(text: string): Result<Version> {
  return readToken(VERSION_PREFIX.exec(text), 1, "dotnet", LANGUAGE_INFO.dotnet.declarationFile);
}

/** Rewrites `<VersionPrefix>`, leaving the rest of `Directory.Build.props` alone. */
export function setDotnetVersion(text: string, version: Version): Result<string> {
  const match = VERSION_PREFIX.exec(text);
  const edit = match === null ? null : { ...span(match, 1), text: format(version) };
  return applyEdits(text, [edit], "dotnet", LANGUAGE_INFO.dotnet.declarationFile);
}

/** The body of a top-level TOML table, or `null` when the table is absent. */
function table(text: string, header: string): { start: number; body: string } | null {
  const escaped = header.replace(/[.[\]]/g, "\\$&");
  const match = new RegExp(`^\\[${escaped}\\][ \\t]*$`, "m").exec(text);
  if (match === null) {
    return null;
  }

  const start = match.index + match[0].length;
  const next = /^\[/m.exec(text.slice(start));
  const end = next === null ? text.length : start + next.index;
  return { start, body: text.slice(start, end) };
}

/** Matches `key = "<value>"` at the start of a line, capturing the value. */
function keyPattern(key: string): RegExp {
  return new RegExp(`^${key.replace(/[.-]/g, "\\$&")}[ \\t]*=[ \\t]*"([^"]*)"`, "dm");
}

/** Matches an inline-table dependency's `version = "<value>"`, capturing the requirement. */
function requirementPattern(crate: string): RegExp {
  const escaped = crate.replace(/[.-]/g, "\\$&");
  return new RegExp(`^${escaped}[ \\t]*=[ \\t]*\\{[^\\n}]*version[ \\t]*=[ \\t]*"([^"]*)"`, "dm");
}

/** Finds a `key = "…"` token inside one table; the span is relative to the whole file. */
function tableToken(
  text: string,
  header: string,
  pattern: RegExp,
): { match: RegExpExecArray; offset: number } | null {
  const found = table(text, header);
  if (found === null) {
    return null;
  }

  const match = pattern.exec(found.body);
  return match === null ? null : { match, offset: found.start };
}

/** The `[workspace.package] version` every crate inherits. */
export function readRustVersion(text: string): Result<Version> {
  const token = tableToken(text, "workspace.package", keyPattern("version"));
  return readToken(token?.match ?? null, 1, "rust", LANGUAGE_INFO.rust.declarationFile);
}

/**
 * Rewrites all of `rust/Cargo.toml`'s version tokens in one edit: the workspace version and the
 * exact `=X.Y.Z` requirement on each packaged sibling.
 */
export function setRustVersion(text: string, version: Version): Result<string> {
  const tokens = [
    { token: tableToken(text, "workspace.package", keyPattern("version")), text: format(version) },
    ...RUST_SIBLINGS.map((crate) => ({
      token: tableToken(text, "workspace.dependencies", requirementPattern(crate)),
      text: `=${format(version)}`,
    })),
  ];

  const edits = tokens.map(({ token, text: replacement }) =>
    token === null ? null : { ...span(token.match, 1, token.offset), text: replacement },
  );
  return applyEdits(text, edits, "rust", LANGUAGE_INFO.rust.declarationFile);
}

/** Matches one workspace crate's `[[package]]` entry in the lockfile, capturing its version. */
function lockPattern(crate: string): RegExp {
  const escaped = crate.replace(/[.-]/g, "\\$&");
  return new RegExp(
    `^name[ \\t]*=[ \\t]*"${escaped}"[ \\t]*\\nversion[ \\t]*=[ \\t]*"([^"]*)"`,
    "dm",
  );
}

/** Rewrites the five workspace crates' versions in `rust/Cargo.lock`, as cargo itself would. */
export function setRustLockVersion(text: string, version: Version): Result<string> {
  const edits = RUST_CRATES.map((crate) => {
    const match = lockPattern(crate).exec(text);
    return match === null ? null : { ...span(match, 1), text: format(version) };
  });
  return applyEdits(text, edits, "rust", RUST_LOCK_FILE);
}

/** The top-level `"version"` string of `package.json`, or `undefined` when there is not one. */
function packageVersionToken(text: string): string | undefined {
  let parsed: unknown;
  try {
    parsed = JSON.parse(text);
  } catch {
    return undefined;
  }

  if (typeof parsed !== "object" || parsed === null) {
    return undefined;
  }
  const version = (parsed as Record<string, unknown>).version;
  return typeof version === "string" ? version : undefined;
}

/** The `"version"` npm publishes, declared in `typescript/package.json`. */
export function readTypescriptVersion(text: string): Result<Version> {
  const token = packageVersionToken(text);
  return token === undefined
    ? err({
        kind: "DeclarationMissing",
        language: "typescript",
        file: LANGUAGE_INFO.typescript.declarationFile,
      })
    : parse(token);
}

/** The index just past a JSON string that starts at `start`, or `null` when it is unterminated. */
function endOfString(text: string, start: number): number | null {
  for (let index = start + 1; index < text.length; index++) {
    if (text[index] === "\\") {
      index++;
    } else if (text[index] === '"') {
      return index + 1;
    }
  }
  return null;
}

/** The index of the first non-whitespace character at or after `start`. */
function skipWhitespace(text: string, start: number): number {
  let index = start;
  while (index < text.length && /\s/.test(text[index])) {
    index++;
  }
  return index;
}

/**
 * The index just past the JSON value that starts at `start`, or `null` when it is malformed.
 * Strings are skipped whole, so braces and escaped quotes inside a value cannot fool the depth
 * count.
 */
function endOfValue(text: string, start: number): number | null {
  const first = text[start];
  if (first === '"') {
    return endOfString(text, start);
  }

  if (first === "{" || first === "[") {
    let depth = 0;
    let index = start;
    while (index < text.length) {
      const character = text[index];
      if (character === '"') {
        const stringEnd = endOfString(text, index);
        if (stringEnd === null) {
          return null;
        }
        index = stringEnd;
        continue;
      }
      if (character === "{" || character === "[") {
        depth++;
      } else if (character === "}" || character === "]") {
        depth--;
        if (depth === 0) {
          return index + 1;
        }
      }
      index++;
    }
    return null;
  }

  let index = start;
  while (index < text.length && !/[\s,}\]]/.test(text[index])) {
    index++;
  }
  return index === start ? null : index;
}

/** The index where `key`'s value starts in the object that opens at `objectStart`, or `null`. */
function valueStart(text: string, objectStart: number, key: string): number | null {
  if (text[objectStart] !== "{") {
    return null;
  }

  let index = skipWhitespace(text, objectStart + 1);
  while (text[index] === '"') {
    const nameEnd = endOfString(text, index);
    if (nameEnd === null) {
      return null;
    }
    const colon = skipWhitespace(text, nameEnd);
    if (text[colon] !== ":") {
      return null;
    }

    const value = skipWhitespace(text, colon + 1);
    if (text.slice(index + 1, nameEnd - 1) === key) {
      return value;
    }

    const valueEnd = endOfValue(text, value);
    if (valueEnd === null) {
      return null;
    }
    const separator = skipWhitespace(text, valueEnd);
    if (text[separator] !== ",") {
      return null;
    }
    index = skipWhitespace(text, separator + 1);
  }
  return null;
}

/**
 * The span of the string value found by following `path` through nested objects, located by key
 * structure rather than by matching the value it currently holds — a `"version"` of some other
 * object, anywhere earlier in the file, is not the one asked for, however similar it looks.
 */
function stringSpan(text: string, path: readonly string[]): { start: number; end: number } | null {
  let start = skipWhitespace(text, 0);
  for (const key of path) {
    const next = valueStart(text, start, key);
    if (next === null) {
      return null;
    }
    start = next;
  }

  if (text[start] !== '"') {
    return null;
  }
  const end = endOfString(text, start);
  return end === null ? null : { start: start + 1, end: end - 1 };
}

/**
 * Rewrites `package.json`'s `"version"` as a text edit rather than a JSON round-trip, which would
 * reformat the whole file.
 */
export function setTypescriptVersion(text: string, version: Version): Result<string> {
  const found = stringSpan(text, ["version"]);
  const edit = found === null ? null : { ...found, text: format(version) };
  return applyEdits(text, [edit], "typescript", LANGUAGE_INFO.typescript.declarationFile);
}

/**
 * Rewrites the two version tokens npm records in `typescript/package-lock.json` — the lockfile's
 * own top-level `"version"` and the one on its `packages[""]` entry — as npm itself would, and
 * nothing else: not `lockfileVersion`, not any dependency's `"version"`.
 */
export function setTypescriptLockVersion(text: string, version: Version): Result<string> {
  const edits = [["version"], ["packages", "", "version"]].map((path) => {
    const found = stringSpan(text, path);
    return found === null ? null : { ...found, text: format(version) };
  });
  return applyEdits(text, edits, "typescript", TYPESCRIPT_LOCK_FILE);
}

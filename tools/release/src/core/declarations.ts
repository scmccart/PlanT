/**
 * Reading and writing each language's one version declaration.
 *
 * Every editor is a targeted text edit: it replaces the version tokens and nothing else, so
 * comments, whitespace, and key order come through byte-identical. The functions take and return
 * text — reading and writing files is the shell's job.
 *
 * Rust is the only language with mirrors (see the design's "Version declarations — one per
 * language"): `[workspace.dependencies]` carries an exact `=X.Y.Z` requirement on each packaged
 * sibling, and `Cargo.lock` records the three workspace crates' versions.
 */

import { type Language, LANGUAGE_INFO } from "./language.ts";
import { err, ok, type Result } from "./result.ts";
import { parse, type Version } from "./version.ts";

/** The Rust lockfile, which mirrors `rust/Cargo.toml`'s version but is not a declaration itself. */
export const RUST_LOCK_FILE = "rust/Cargo.lock";

/** The workspace crates the lockfile records, in the order they appear in `rust/Cargo.toml`. */
const RUST_CRATES: readonly string[] = [
  "plant-unification",
  "plant-fact-store",
  "plant-planner",
];

/** The siblings other crates depend on, which therefore need an exact version requirement. */
const RUST_SIBLINGS: readonly string[] = ["plant-unification", "plant-fact-store"];

/** One token to overwrite: the span it occupies and the text to put there. */
interface Edit {
  readonly start: number;
  readonly end: number;
  readonly text: string;
}

/** Renders a version as the plain `X.Y.Z` token every declaration file holds. */
function format(version: Version): string {
  return `${version.major}.${version.minor}.${version.patch}`;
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
  return new RegExp(`^${key.replace(/[.\-]/g, "\\$&")}[ \\t]*=[ \\t]*"([^"]*)"`, "dm");
}

/** Matches an inline-table dependency's `version = "<value>"`, capturing the requirement. */
function requirementPattern(crate: string): RegExp {
  const escaped = crate.replace(/[.\-]/g, "\\$&");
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
 * Rewrites all three of `rust/Cargo.toml`'s version tokens in one edit: the workspace version and
 * the exact `=X.Y.Z` requirement on each packaged sibling.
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
    token === null ? null : { ...span(token.match, 1, token.offset), text: replacement }
  );
  return applyEdits(text, edits, "rust", LANGUAGE_INFO.rust.declarationFile);
}

/** Matches one workspace crate's `[[package]]` entry in the lockfile, capturing its version. */
function lockPattern(crate: string): RegExp {
  const escaped = crate.replace(/[.\-]/g, "\\$&");
  return new RegExp(
    `^name[ \\t]*=[ \\t]*"${escaped}"[ \\t]*\\nversion[ \\t]*=[ \\t]*"([^"]*)"`,
    "dm",
  );
}

/** Rewrites the three workspace crates' versions in `rust/Cargo.lock`, as cargo itself would. */
export function setRustLockVersion(text: string, version: Version): Result<string> {
  const edits = RUST_CRATES.map((crate) => {
    const match = lockPattern(crate).exec(text);
    return match === null ? null : { ...span(match, 1), text: format(version) };
  });
  return applyEdits(text, edits, "rust", RUST_LOCK_FILE);
}

/** The top-level `"version"` string of `deno.json`, or `undefined` when there is not one. */
function denoVersionToken(text: string): string | undefined {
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

/** The `"version"` `build_npm.ts` copies into the generated `package.json`. */
export function readDenoVersion(text: string): Result<Version> {
  const token = denoVersionToken(text);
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
 * The span of the top-level `"version"` value, located by nesting depth rather than by matching the
 * value it currently holds — a nested `"version"` anywhere earlier in the file is not the
 * declaration, however similar it looks. Strings are skipped whole, so braces and escaped quotes
 * inside a value cannot fool the depth count.
 */
function denoVersionSpan(text: string): { start: number; end: number } | null {
  let depth = 0;
  let index = 0;

  while (index < text.length) {
    const character = text[index];

    if (character === '"') {
      const stringEnd = endOfString(text, index);
      if (stringEnd === null) {
        return null;
      }

      const colon = skipWhitespace(text, stringEnd);
      if (text[colon] !== ":") {
        index = stringEnd;
        continue;
      }

      if (depth === 1 && text.slice(index + 1, stringEnd - 1) === "version") {
        const value = skipWhitespace(text, colon + 1);
        if (text[value] !== '"') {
          return null;
        }
        const valueEnd = endOfString(text, value);
        return valueEnd === null ? null : { start: value + 1, end: valueEnd - 1 };
      }

      index = colon + 1;
      continue;
    }

    if (character === "{" || character === "[") {
      depth++;
    } else if (character === "}" || character === "]") {
      depth--;
    }
    index++;
  }

  return null;
}

/**
 * Rewrites `deno.json`'s `"version"` as a text edit rather than a JSON round-trip, which would
 * reformat the whole file.
 */
export function setDenoVersion(text: string, version: Version): Result<string> {
  const found = denoVersionSpan(text);
  const edit = found === null ? null : { ...found, text: format(version) };
  return applyEdits(text, [edit], "typescript", LANGUAGE_INFO.typescript.declarationFile);
}

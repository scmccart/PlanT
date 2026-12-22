/**
 * The Conventional Commit grammar this repository accepts as a PR title, and therefore as a squash
 * commit's subject on `main`.
 */

import { err, ok, type Result } from "./result.ts";

/** The allowed commit types. There is no `revert` type: a revert is titled by its effect. */
export type CommitType =
  | "feat"
  | "fix"
  | "perf"
  | "deps"
  | "docs"
  | "test"
  | "ci"
  | "chore"
  | "refactor"
  | "build"
  | "style";

/** Every allowed commit type, in the order the tool lists them. */
export const COMMIT_TYPES: readonly CommitType[] = [
  "feat",
  "fix",
  "perf",
  "deps",
  "docs",
  "test",
  "ci",
  "chore",
  "refactor",
  "build",
  "style",
];

/**
 * The allowed scopes. Scope is descriptive only; paths decide what releases. A scope that names
 * part of the repository is that folder's name, plural where the folder is (`plugins`, `fixtures`).
 */
export type Scope =
  | "dotnet"
  | "rust"
  | "typescript"
  | "corpus"
  | "fixtures"
  | "plugins"
  | "docs"
  | "ci"
  | "release"
  | "deps";

/** Every allowed scope, in the order the tool lists them. */
export const SCOPES: readonly Scope[] = [
  "dotnet",
  "rust",
  "typescript",
  "corpus",
  "fixtures",
  "plugins",
  "docs",
  "ci",
  "release",
  "deps",
];

/** The format the tool prints when it rejects a title. */
export const TITLE_FORMAT = "type(scope)!: subject";

/** A parsed PR title or squash subject. */
export interface Title {
  readonly type: CommitType;
  /** The scope in parentheses, when the title carries one. */
  readonly scope?: Scope;
  /** True when the title marks a breaking change with `!`. */
  readonly breaking: boolean;
  readonly subject: string;
  /** The trailing `(#123)` GitHub appends to a squash subject, when present. */
  readonly pr?: number;
}

const TITLE_PATTERN = /^([a-zA-Z]+)(?:\(([^()]*)\))?(!)?: (.*)$/;
const PR_SUFFIX_PATTERN = /\s*\(#(\d+)\)$/;

/** Parses a PR title. Anything not matching the grammar is an `InvalidTitle`. */
export function parseTitle(text: string): Result<Title> {
  const match = TITLE_PATTERN.exec(text);
  if (match === null) {
    const reason = text.includes(":")
      ? `does not match ${TITLE_FORMAT}`
      : `missing the ": " separator`;
    return err({ kind: "InvalidTitle", text, reason });
  }

  const [, type, scope, breaking, rest] = match;
  if (!(COMMIT_TYPES as readonly string[]).includes(type)) {
    return err({ kind: "InvalidTitle", text, reason: `unknown type "${type}"` });
  }
  if (scope !== undefined && !(SCOPES as readonly string[]).includes(scope)) {
    return err({ kind: "InvalidTitle", text, reason: `unknown scope "${scope}"` });
  }

  const prMatch = PR_SUFFIX_PATTERN.exec(rest);
  const subject = (prMatch === null ? rest : rest.slice(0, prMatch.index)).trim();
  if (subject.length === 0) {
    return err({ kind: "InvalidTitle", text, reason: "empty subject" });
  }

  return ok({
    type: type as CommitType,
    ...(scope === undefined ? {} : { scope: scope as Scope }),
    breaking: breaking !== undefined,
    subject,
    ...(prMatch === null ? {} : { pr: Number(prMatch[1]) }),
  });
}

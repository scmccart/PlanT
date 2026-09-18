/**
 * The release policy of [ADR-0007](../../../../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md):
 * which languages release, and at which version, given each language's last release and the
 * commits merged since it.
 *
 * Pure: no IO, no git, no clock. The shell supplies the commits and consumes the plan.
 */

import { type Language, LANGUAGE_INFO, LANGUAGES } from "./language.ts";
import type { Title } from "./title.ts";
import { bumpMajor, bumpMinor, bumpPatch, sameMinor, type Version } from "./version.ts";
import { err, ok, type Result } from "./result.ts";

/** What one commit asks for, before the pre-1.0 rule is applied. */
export type Level = "none" | "patch" | "minor" | "breaking";

/** One first-parent commit on `main`. */
export interface Commit {
  readonly sha: string;
  /** `null` when the subject is not a valid title; such commits never release anything. */
  readonly title: Title | null;
  /** True when the commit body carries a `BREAKING CHANGE:` / `BREAKING-CHANGE:` footer. */
  readonly breakingFooter: boolean;
  /** The paths the commit touched, relative to the repository root. */
  readonly files: readonly string[];
}

/** Each language's last release: its newest `<language>-vX.Y.Z` tag, or `0.1.0` at `v0.1.0`. */
export type Released = Readonly<
  Record<Language, { readonly version: Version; readonly ref: string }>
>;

/** The commits on `main` after each language's own last release ref, first-parent, oldest first. */
export type CommitsByLanguage = Readonly<Record<Language, readonly Commit[]>>;

/** One language's pending release. */
export interface LanguageRelease {
  readonly language: Language;
  readonly from: Version;
  readonly to: Version;
  /** That language's counting commits, in the order they were given. */
  readonly entries: readonly Commit[];
  /** True when the language releases solely to keep MAJOR.MINOR shared. */
  readonly alignmentOnly: boolean;
}

/** The pending releases. Empty `releases` means nothing to release. */
export interface ReleasePlan {
  readonly releases: readonly LanguageRelease[];
}

/** The shared paths: a change under either is a change to every language's behavioral contract. */
const SHARED_FOLDERS: readonly string[] = ["corpus", "fixtures"];

/** How the levels order, so the highest among a window's commits can be taken. */
const LEVEL_RANK: Readonly<Record<Level, number>> = {
  none: 0,
  patch: 1,
  minor: 2,
  breaking: 3,
};

/**
 * What one commit asks for. A commit whose subject did not parse asks for nothing, whatever its
 * body says.
 */
export function levelOf(commit: Commit): Level {
  const title = commit.title;
  if (title === null) {
    return "none";
  }
  if (title.breaking || commit.breakingFooter) {
    return "breaking";
  }
  switch (title.type) {
    case "feat":
      return "minor";
    case "fix":
    case "perf":
    case "deps":
      return "patch";
    default:
      return "none";
  }
}

/**
 * The languages a set of touched paths belongs to: a language's own folder, and — for `corpus/`
 * and `fixtures/` — every language. Everything else (docs, tooling, workflows, root files)
 * belongs to none.
 */
export function affected(files: readonly string[]): Set<Language> {
  const languages = new Set<Language>();
  for (const file of files) {
    if (SHARED_FOLDERS.some((folder) => isUnder(file, folder))) {
      for (const language of LANGUAGES) {
        languages.add(language);
      }
      continue;
    }
    for (const language of LANGUAGES) {
      if (isUnder(file, LANGUAGE_INFO[language].folder)) {
        languages.add(language);
      }
    }
  }
  return languages;
}

/** Whether a repository-relative path lies inside a top-level folder. */
function isUnder(file: string, folder: string): boolean {
  return file.startsWith(`${folder}/`);
}

/** Whether a commit counts for a language: it touches it and it asks for a release. */
function counts(commit: Commit, language: Language): boolean {
  return affected(commit.files).has(language) && levelOf(commit) !== "none";
}

/**
 * The release policy. Returns the pending releases, or refuses when the languages' released
 * versions have already drifted apart on MAJOR.MINOR.
 */
export function plan(
  released: Released,
  commitsByLanguage: CommitsByLanguage,
): Result<ReleasePlan> {
  const baseline = released[LANGUAGES[0]].version;
  if (LANGUAGES.some((language) => !sameMinor(released[language].version, baseline))) {
    return err({
      kind: "MinorMismatch",
      versions: {
        dotnet: released.dotnet.version,
        rust: released.rust.version,
        typescript: released.typescript.version,
      },
    });
  }

  const entries: Readonly<Record<Language, readonly Commit[]>> = {
    dotnet: commitsByLanguage.dotnet.filter((commit) => counts(commit, "dotnet")),
    rust: commitsByLanguage.rust.filter((commit) => counts(commit, "rust")),
    typescript: commitsByLanguage.typescript.filter((commit) => counts(commit, "typescript")),
  };

  let top: Level = "none";
  for (const language of LANGUAGES) {
    for (const commit of entries[language]) {
      const level = levelOf(commit);
      if (LEVEL_RANK[level] > LEVEL_RANK[top]) {
        top = level;
      }
    }
  }

  if (top === "none") {
    return ok({ releases: [] });
  }

  if (top === "patch") {
    return ok({
      releases: LANGUAGES.filter((language) => entries[language].length > 0).map(
        (language) => ({
          language,
          from: released[language].version,
          to: bumpPatch(released[language].version),
          entries: entries[language],
          alignmentOnly: false,
        }),
      ),
    });
  }

  // `top` is `minor`, or `breaking`: below 1.0 a breaking change is a minor bump (ADR-0007 §6), and
  // no title moves a `0.x` version to `1.0.0`.
  const bump = top === "breaking" && baseline.major >= 1 ? bumpMajor : bumpMinor;
  return ok({
    releases: LANGUAGES.map((language) => ({
      language,
      from: released[language].version,
      to: bump(released[language].version),
      entries: entries[language],
      alignmentOnly: entries[language].length === 0,
    })),
  });
}

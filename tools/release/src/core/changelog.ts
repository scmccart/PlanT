/**
 * Each language's `CHANGELOG.md`: rendering one release's section, inserting it into the file, and
 * pulling one version's section back out for its GitHub Release notes.
 *
 * The functions take and return text — reading and writing files is the shell's job. A section is
 * rendered once and stored once: {@linkcode extractSection} returns exactly the text
 * {@linkcode renderChangelogSection} produced, so the release notes and the changelog can never
 * disagree.
 */

import type { Language } from "./language.ts";
import { type Commit, type LanguageRelease, levelOf } from "./policy.ts";
import { err, ok, type Result } from "./result.ts";
import type { Version } from "./version.ts";

/** This repository, the only place a changelog entry ever links to. */
export const REPOSITORY_URL = "https://github.com/scmccart/PlanT";

/** The header every changelog carries, written when the tool creates the file. */
export const CHANGELOG_HEADER = `# Changelog

Every release of this package, newest first. The release tool writes this file; it is not edited
by hand.`;

/** The whole body of an `alignmentOnly` release's section — the same sentence every time. */
export const ALIGNMENT_ONLY_NOTE =
  "This release contains no changes; it was released to keep MAJOR.MINOR aligned across the " +
  "languages.";

/** The groups a section carries, in the order they are rendered. */
const GROUPS = [
  { heading: "Breaking Changes", holds: (commit: Commit) => levelOf(commit) === "breaking" },
  { heading: "Features", holds: isType("feat") },
  { heading: "Fixes", holds: isType("fix") },
  { heading: "Performance", holds: isType("perf") },
  { heading: "Dependencies", holds: isType("deps") },
] as const;

/** A non-breaking commit of one type. Breaking commits belong to the first group whatever they are. */
function isType(type: "feat" | "fix" | "perf" | "deps"): (commit: Commit) => boolean {
  return (commit) => levelOf(commit) !== "breaking" && commit.title?.type === type;
}

/** Matches a section heading and captures its version. */
const HEADING_PATTERN = /^## (\d+\.\d+\.\d+)(?: |$)/;

/** Renders a version as the plain `X.Y.Z` token headings and tables use. */
export function formatVersion(version: Version): string {
  return `${version.major}.${version.minor}.${version.patch}`;
}

/**
 * One release's changelog section: a `## X.Y.Z - <date>` heading over its notes. `date` is the
 * release date as `YYYY-MM-DD`; the core has no clock, so the shell supplies it.
 */
export function renderChangelogSection(release: LanguageRelease, date: string): string {
  return `## ${formatVersion(release.to)} - ${date}\n\n${renderChangelogNotes(release)}`;
}

/**
 * The notes under a section's heading: one group per change type present, or — for a release that
 * only keeps MAJOR.MINOR aligned — the fixed sentence. Ends in exactly one newline.
 */
export function renderChangelogNotes(release: LanguageRelease): string {
  if (release.alignmentOnly) {
    return `${ALIGNMENT_ONLY_NOTE}\n`;
  }

  const groups = GROUPS
    .map((group) => ({ heading: group.heading, entries: release.entries.filter(group.holds) }))
    .filter((group) => group.entries.length > 0)
    .map((group) => `### ${group.heading}\n\n${group.entries.map(renderEntry).join("\n")}\n`);
  return groups.join("\n");
}

/**
 * One entry: its subject, followed by a link to the pull request it merged as. A commit whose
 * subject carries no `(#123)` — an unsquashed or hand-written commit — is listed without a link
 * rather than with a broken one.
 */
function renderEntry(commit: Commit): string {
  const title = commit.title;
  const subject = title === null ? commit.sha : title.subject;
  const pr = title?.pr;
  return pr === undefined
    ? `- ${subject}`
    : `- ${subject} ([#${pr}](${REPOSITORY_URL}/pull/${pr}))`;
}

/**
 * Inserts a section directly under the file header, above every older section. A changelog that is
 * empty (or absent, which the shell passes as `""`) gains {@linkcode CHANGELOG_HEADER} first.
 */
export function prependChangelog(changelog: string, section: string): string {
  if (changelog.trim().length === 0) {
    return `${CHANGELOG_HEADER}\n\n${section}`;
  }

  const lines = changelog.split("\n");
  const first = lines.findIndex((line) => HEADING_PATTERN.test(line));
  if (first === -1) {
    return `${changelog.trimEnd()}\n\n${section}`;
  }

  const header = lines.slice(0, first).join("\n").trimEnd();
  const older = lines.slice(first).join("\n");
  return `${header}\n\n${section}\n${older}`;
}

/**
 * One version's section, heading included, as {@linkcode renderChangelogSection} wrote it. A
 * version with no section is {@linkcode ReleaseError.NotesMissing}: its version was bumped by hand
 * rather than by the release PR, and the release job stops before anything is tagged.
 */
export function extractSection(
  changelog: string,
  version: Version,
  language: Language,
): Result<string> {
  const lines = changelog.split("\n");
  const wanted = formatVersion(version);
  const start = lines.findIndex((line) => HEADING_PATTERN.exec(line)?.[1] === wanted);
  if (start === -1) {
    return err({ kind: "NotesMissing", language, version });
  }

  const after = lines.slice(start + 1).findIndex((line) => HEADING_PATTERN.test(line));
  const end = after === -1 ? lines.length : start + 1 + after;
  return ok(`${lines.slice(start, end).join("\n").trimEnd()}\n`);
}

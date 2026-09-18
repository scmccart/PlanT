/**
 * Which declared versions have no tag yet — the tool's whole notion of "the release PR merged".
 *
 * There are no labels, no PR lookups, and no stored state: a release is pending exactly while a
 * language declares a version its tags do not carry. That also makes a failed release run heal
 * itself, because the next run sees the same declared-but-untagged version.
 *
 * Pure: the shell reads the tags, the declarations, and the commits, and passes them in.
 */

import { type Language, LANGUAGE_INFO, LANGUAGES } from "./language.ts";
import type { Released } from "./policy.ts";
import { err, ok, type Result } from "./result.ts";
import { bumpMajor, bumpMinor, bumpPatch, parse, sameMinor, type Version } from "./version.ts";

/** The tag every language's first automated release succeeds, and the version it stands for. */
export const INITIAL_REF = "v0.1.0";

/** What a language has released when it carries no tag of its own. */
export const INITIAL_VERSION: Version = { major: 0, minor: 1, patch: 0 };

/** A declared version with no tag yet. */
export interface PendingTag {
  readonly language: Language;
  readonly version: Version;
  /** The tag to create: `<language>-vX.Y.Z`. */
  readonly tag: string;
  /** The commit that changed that language's declared version — the commit to release at. */
  readonly sha: string;
}

/** Each language's declared version, read from its one declaration file. */
export type Declared = Readonly<Record<Language, Version>>;

/**
 * The newest first-parent commit on `main` whose parsed declared version differs from its parent's,
 * per language; `null` when that language's declaration has not changed since its last release.
 */
export type DeclarationShas = Readonly<Record<Language, string | null>>;

/** The tag one language's release of a version carries. */
export function tagFor(language: Language, version: Version): string {
  return `${LANGUAGE_INFO[language].tagPrefix}${format(version)}`;
}

/**
 * Each language's last release, from the tag names the repository carries. The last release is the
 * *highest* version among a language's tags rather than the most recently created one: versions,
 * not tagging times, are what the policy compares, and a re-published old version must not become
 * the baseline. A language with no tag of its own starts from `0.1.0` at `v0.1.0`.
 */
export function resolveReleased(
  tagNames: Readonly<Record<Language, readonly string[]>>,
): Result<Released> {
  const released = {} as Record<Language, { version: Version; ref: string }>;
  for (const language of LANGUAGES) {
    const prefix = LANGUAGE_INFO[language].tagPrefix;
    let best: { version: Version; ref: string } | null = null;
    for (const tag of tagNames[language]) {
      if (!tag.startsWith(prefix)) {
        continue;
      }
      const version = parse(tag.slice(prefix.length));
      if (!version.ok) {
        return err(version.error);
      }
      if (best === null || compare(version.value, best.version) > 0) {
        best = { version: version.value, ref: tag };
      }
    }
    released[language] = best ?? { version: INITIAL_VERSION, ref: INITIAL_REF };
  }
  return ok(released);
}

/**
 * The declared versions that are not yet tagged, in language order.
 *
 * The MAJOR.MINOR guard comes first: a single hand-edited declaration is often a *legal* bump of
 * its own language's last release, and only the other two disagreeing with it reveals the mistake.
 *
 * A pending language with no version-changing commit in its window is `NoReleaseCommit`: its
 * release ref is not a first-parent ancestor of what HEAD declares, so no commit can carry the
 * release.
 */
export function detect(
  released: Released,
  declared: Declared,
  declSha: DeclarationShas,
): Result<readonly PendingTag[]> {
  const baseline = declared[LANGUAGES[0]];
  if (LANGUAGES.some((language) => !sameMinor(declared[language], baseline))) {
    return err({ kind: "MinorMismatch", versions: declared });
  }

  const pending: PendingTag[] = [];
  for (const language of LANGUAGES) {
    const from = released[language].version;
    const to = declared[language];
    if (equals(from, to)) {
      continue;
    }
    if (!legalNext(from).some((next) => equals(next, to))) {
      return err({ kind: "DeclarationDrift", language, released: from, declared: to });
    }

    const sha = declSha[language];
    if (sha === null) {
      // The declared version is a legal successor of what the ref's *name* claims, yet no
      // first-parent commit in the window changed the declaration. The ref is not a first-parent
      // ancestor of the content HEAD holds: it was cut where the file already said this, or the
      // branch was moved behind it. Either way there is no commit to release at, and only the
      // operator can say which of the two is wrong.
      return err({
        kind: "NoReleaseCommit",
        language,
        tag: released[language].ref,
        tagged: from,
        declared: to,
      });
    }
    pending.push({ language, version: to, tag: tagFor(language, to), sha });
  }
  return ok(pending);
}

/**
 * The manual re-publish path: one already-tagged version, to be released again from its own tag.
 * `sha` is what the tag resolves to, or `null` when there is no such tag.
 */
export function manualTag(
  language: Language,
  version: Version,
  sha: string | null,
): Result<readonly PendingTag[]> {
  const tag = tagFor(language, version);
  if (sha === null) {
    return err({ kind: "TagNotFound", tag });
  }
  return ok([{ language, version, tag, sha }]);
}

/** The three versions a declaration may legally hold after a given release. */
export function legalNext(released: Version): readonly Version[] {
  return [bumpPatch(released), bumpMinor(released), bumpMajor(released)];
}

/** Renders a version as the plain `X.Y.Z` token tags and declarations carry. */
function format(version: Version): string {
  return `${version.major}.${version.minor}.${version.patch}`;
}

/** Whether two versions are the same release. */
function equals(left: Version, right: Version): boolean {
  return sameMinor(left, right) && left.patch === right.patch;
}

/** Orders two versions by MAJOR, then MINOR, then PATCH. */
function compare(left: Version, right: Version): number {
  return left.major - right.major || left.minor - right.minor || left.patch - right.patch;
}

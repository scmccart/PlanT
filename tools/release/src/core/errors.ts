/**
 * The release tool's expected failures, as values.
 *
 * Every fallible core function returns one of these inside a `Result`; the core never throws for a
 * failure a user can cause. The shell turns an `Err` into a non-zero exit and a GitHub `::error::`
 * annotation built from {@linkcode describe}.
 */

import { type Language, LANGUAGE_INFO, LANGUAGES } from "./language.ts";
import { bumpMajor, bumpMinor, bumpPatch, format, type Version } from "./version.ts";

/** An expected failure of the release tool. */
export type ReleaseError =
  | {
      readonly kind: "InvalidTitle";
      /** The title as it was given. */
      readonly text: string;
      /** Why it was rejected, phrased for the PR author. */
      readonly reason: string;
    }
  | {
      readonly kind: "InvalidVersion";
      /** The text that is not a plain `X.Y.Z` version. */
      readonly text: string;
    }
  | {
      readonly kind: "MinorMismatch";
      /** Each language's version; they do not all agree on MAJOR.MINOR. */
      readonly versions: Readonly<Record<Language, Version>>;
    }
  | {
      readonly kind: "DeclarationMissing";
      /** The language whose version declaration, or one of its mirrors, is incomplete. */
      readonly language: Language;
      /** The file the expected element is absent from, relative to the repository root. */
      readonly file: string;
    }
  | {
      readonly kind: "DeclarationDrift";
      /** The language whose declared version is not a legal successor of its last release. */
      readonly language: Language;
      /** That language's last released version. */
      readonly released: Version;
      /** The version its declaration holds: gone backwards, skipped, or hand-edited. */
      readonly declared: Version;
    }
  | {
      readonly kind: "NoReleaseCommit";
      /** The language whose release ref and branch disagree about history. */
      readonly language: Language;
      /** The ref naming the last release. */
      readonly tag: string;
      /** The version that ref's name claims. */
      readonly tagged: Version;
      /** The version the declaration holds, unchanged by any first-parent commit since that ref. */
      readonly declared: Version;
    }
  | {
      readonly kind: "TagNotFound";
      /** The `<language>-vX.Y.Z` tag a manual run asked for, which was never created. */
      readonly tag: string;
    }
  | {
      readonly kind: "NotesMissing";
      /** The language whose changelog carries no section for the version about to be tagged. */
      readonly language: Language;
      /** The version with no notes — one bumped by hand rather than by the release PR. */
      readonly version: Version;
    };

/** Renders an error as the single line the shell puts in its `::error::` annotation. */
export function describe(error: ReleaseError): string {
  switch (error.kind) {
    case "InvalidTitle":
      return `Invalid PR title "${error.text}": ${error.reason}`;
    case "InvalidVersion":
      return `Invalid version "${error.text}": expected a plain X.Y.Z version`;
    case "MinorMismatch":
      return `Languages disagree on MAJOR.MINOR: ${listVersions(error.versions)}; ${correction(
        error.versions,
      )}`;
    case "DeclarationMissing":
      return `No ${error.language} version declaration in ${error.file}`;
    case "DeclarationDrift":
      return (
        `${error.language} declares ${format(error.declared)}, which is not a legal next ` +
        `version after ${format(error.released)}: expected ${format(bumpPatch(error.released))}, ${format(
          bumpMinor(error.released),
        )}, or ${format(bumpMajor(error.released))}`
      );
    case "NoReleaseCommit":
      return (
        `${error.language} declares ${format(error.declared)} but no first-parent commit ` +
        `between ${error.tag} (which claims ${format(error.tagged)}) and HEAD changed that ` +
        `declaration, so there is no commit to release at: ${error.tag} and the branch disagree ` +
        `about history. Re-cut ${error.tag} at the commit that declared ${format(
          error.tagged,
        )}, or correct ${LANGUAGE_INFO[error.language].declarationFile}`
      );
    case "TagNotFound":
      return `No tag ${error.tag}: that version was never released`;
    case "NotesMissing":
      return `No ${LANGUAGE_INFO[error.language].changelogPath} section for ${format(
        error.version,
      )}`;
  }
}

/** `dotnet 0.3.1, rust 0.4.0, typescript 0.3.2` — every language's version, in the usual order. */
function listVersions(versions: Readonly<Record<Language, Version>>): string {
  return LANGUAGES.map((language) => `${language} ${format(versions[language])}`).join(", ");
}

/**
 * Names the languages to correct: the ones off the MAJOR.MINOR the others agree on. With no such
 * agreement there is nothing to correct *towards*, so the message asks for all three.
 */
function correction(versions: Readonly<Record<Language, Version>>): string {
  const counts = new Map<string, Language[]>();
  for (const language of LANGUAGES) {
    const key = minorOf(versions[language]);
    counts.set(key, [...(counts.get(key) ?? []), language]);
  }

  const majority = [...counts.entries()].find(([, languages]) => languages.length > 1);
  if (majority === undefined) {
    return "correct all three onto one MAJOR.MINOR";
  }

  const [shared, agreeing] = majority;
  const outliers = LANGUAGES.filter((language) => !agreeing.includes(language));
  return `correct ${outliers.join(" and ")} to ${shared}.x`;
}

/** `X.Y` of a version. */
function minorOf(version: Version): string {
  return `${version.major}.${version.minor}`;
}

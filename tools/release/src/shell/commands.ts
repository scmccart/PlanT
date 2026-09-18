/**
 * The read-only commands: `plan`, `detect`, and `notes`.
 *
 * Each one gathers what the core needs through the {@linkcode Git} port, hands it to a pure
 * function, and prints the result. An `Err` is never thrown: it becomes a GitHub `::error::`
 * annotation and a non-zero exit, so a refused release changes nothing.
 */

import { extractSection } from "../core/changelog.ts";
import { detect, manualTag, type PendingTag, resolveReleased, tagFor } from "../core/detect.ts";
import { describe, type ReleaseError } from "../core/errors.ts";
import { type Language, LANGUAGE_INFO, LANGUAGES } from "../core/language.ts";
import { plan } from "../core/policy.ts";
import type { Commit, CommitsByLanguage, Released } from "../core/policy.ts";
import { renderPrBody } from "../core/pr_body.ts";
import type { Result } from "../core/result.ts";
import { parse as parseVersion, type Version } from "../core/version.ts";
import type { Git } from "./ports.ts";

/** The `$GITHUB_OUTPUT` name the release workflow reads the pending tags from. */
export const PENDING_OUTPUT = "pending";

/** What `detect` was asked for: nothing (the automatic path), or one already-tagged version. */
export interface DetectOptions {
  readonly language?: string;
  readonly version?: string;
}

/**
 * One pending tag as it crosses into the workflow. The version is the plain `X.Y.Z` token rather
 * than the parsed record, because every consumer of this JSON — job conditions, `notes`, tag and
 * release names — wants the token back.
 */
interface PendingTagJson {
  readonly language: Language;
  readonly version: string;
  readonly tag: string;
  readonly sha: string;
}

/** Prints an expected failure the way GitHub surfaces it, and gives the process its exit code. */
function fail(error: ReleaseError, write: (line: string) => void): number {
  write(`::error::${describe(error)}`);
  return 1;
}

/** Renders a version as the plain `X.Y.Z` token. */
function format(version: Version): string {
  return `${version.major}.${version.minor}.${version.patch}`;
}

/** The language a command-line argument names, or `null`. */
function parseLanguage(text: string): Language | null {
  return LANGUAGES.find((language) => language === text) ?? null;
}

/** Each language's last release, from the tags the repository carries. */
async function resolve(git: Git): Promise<Result<Released>> {
  const tagNames = {} as Record<Language, readonly string[]>;
  for (const language of LANGUAGES) {
    tagNames[language] = await git.tags(LANGUAGE_INFO[language].tagPrefix);
  }
  return resolveReleased(tagNames);
}

/** Each language's declared version at `HEAD`. */
async function declaredVersions(git: Git): Promise<Result<Readonly<Record<Language, Version>>>> {
  const declared = {} as Record<Language, Version>;
  for (const language of LANGUAGES) {
    const version = await git.declaredVersion(language, "HEAD");
    if (!version.ok) {
      return version;
    }
    declared[language] = version.value;
  }
  return { ok: true, value: declared };
}

/**
 * The dry run: what the release PR would say. Reads the repository and prints; touches nothing.
 */
export async function runPlan(
  git: Git,
  write: (line: string) => void = console.log,
): Promise<number> {
  const released = await resolve(git);
  if (!released.ok) {
    return fail(released.error, write);
  }

  const commits = {} as Record<Language, readonly Commit[]>;
  for (const language of LANGUAGES) {
    commits[language] = await git.commitsAfter(released.value[language].ref);
  }

  const computed = plan(released.value, commits as CommitsByLanguage);
  if (!computed.ok) {
    return fail(computed.error, write);
  }

  if (computed.value.releases.length === 0) {
    write("Nothing to release.");
    return 0;
  }

  write(renderPrBody(computed.value));
  return 0;
}

/**
 * The pending tags: declared versions with no tag yet, or — with `--language` and `--version` —
 * the one existing tag a manual re-publish asks for.
 */
export async function runDetect(
  git: Git,
  options: DetectOptions,
  write: (line: string) => void = console.log,
  outputPath: string | undefined = Deno.env.get("GITHUB_OUTPUT"),
): Promise<number> {
  let pending: Result<readonly PendingTag[]>;
  if (options.language === undefined && options.version === undefined) {
    pending = await detectPending(git);
  } else {
    if (options.language === undefined || options.version === undefined) {
      write("::error::detect --language and --version are given together");
      return 2;
    }
    const language = parseLanguage(options.language);
    if (language === null) {
      write(`::error::"${options.language}" is not a language: expected ${LANGUAGES.join(", ")}`);
      return 2;
    }
    const version = parseVersion(options.version);
    if (!version.ok) {
      return fail(version.error, write);
    }
    const tag = tagFor(language, version.value);
    pending = manualTag(language, version.value, await git.resolve(tag));
  }

  if (!pending.ok) {
    return fail(pending.error, write);
  }

  const json = JSON.stringify(pending.value.map(toJson));

  // The output file is written before anything is printed, so a run that fails to record its answer
  // never looks half-successful. With no `$GITHUB_OUTPUT` — the normal shape of a local dry run —
  // there is no file to write and the tags go to stdout alone.
  if (outputPath !== undefined) {
    try {
      // One `name=value` line. `JSON.stringify` escapes every newline it could emit, so the value
      // is single-line by construction and needs no heredoc.
      await Deno.writeTextFile(outputPath, `${PENDING_OUTPUT}=${json}\n`, { append: true });
    } catch (error) {
      // The shell's own failure, reported in the shell's own form: the CLI's contract is that every
      // failure is an annotation and a non-zero exit, never an unhandled exception.
      const reason = error instanceof Error ? error.message : String(error);
      write(`::error::could not write the ${PENDING_OUTPUT} output to ${outputPath}: ${reason}`);
      return 1;
    }
  }

  write(json);
  return 0;
}

/** The automatic path: every declared version the repository has not tagged. */
async function detectPending(git: Git): Promise<Result<readonly PendingTag[]>> {
  const released = await resolve(git);
  if (!released.ok) {
    return released;
  }
  const declared = await declaredVersions(git);
  if (!declared.ok) {
    return declared;
  }

  const shas = {} as Record<Language, string | null>;
  for (const language of LANGUAGES) {
    shas[language] = await git.declarationSha(language, released.value[language].ref);
  }
  return detect(released.value, declared.value, shas);
}

/** The wire form of one pending tag. */
function toJson(pending: PendingTag): PendingTagJson {
  return {
    language: pending.language,
    version: format(pending.version),
    tag: pending.tag,
    sha: pending.sha,
  };
}

/**
 * One version's changelog section — the notes a GitHub Release carries. The release job runs this
 * before its gates, so a version with no section stops before anything is tagged.
 */
export async function runNotes(
  git: Git,
  languageText: string,
  versionText: string,
  write: (line: string) => void = console.log,
): Promise<number> {
  const language = parseLanguage(languageText);
  if (language === null) {
    write(`::error::"${languageText}" is not a language: expected ${LANGUAGES.join(", ")}`);
    return 2;
  }
  const version = parseVersion(versionText);
  if (!version.ok) {
    return fail(version.error, write);
  }

  // An absent changelog has no section for the version, which is exactly `NotesMissing`.
  const changelog = await git.fileAt("HEAD", LANGUAGE_INFO[language].changelogPath) ?? "";
  const section = extractSection(changelog, version.value, language);
  if (!section.ok) {
    return fail(section.error, write);
  }

  write(section.value);
  return 0;
}

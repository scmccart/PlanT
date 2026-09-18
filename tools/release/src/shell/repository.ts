/**
 * What both read-only and writing commands need from the repository before the core can decide
 * anything: each language's last release, the commits since it, and the plan they imply.
 *
 * The gathering is the shell's job and the deciding is the core's, so everything here is an effect
 * followed by one call into `detect.ts` or `policy.ts`. An expected failure stays a value all the
 * way out; only the {@linkcode Git} port itself is fatal when the repository cannot answer — which
 * is why this module also holds the one way every command reports a failure the core hands back.
 */

import { resolveReleased } from "../core/detect.ts";
import { describe, type ReleaseError } from "../core/errors.ts";
import { type Language, LANGUAGE_INFO, LANGUAGES } from "../core/language.ts";
import {
  type Commit,
  type CommitsByLanguage,
  plan,
  type Released,
  type ReleasePlan,
} from "../core/policy.ts";
import type { Result } from "../core/result.ts";
import type { Git } from "./ports.ts";

/** Prints an expected failure the way GitHub surfaces it, and gives the process its exit code. */
export function fail(error: ReleaseError, write: (line: string) => void): number {
  write(`::error::${describe(error)}`);
  return 1;
}

/** Each language's last release, from the tags the repository carries. */
export async function resolve(git: Git): Promise<Result<Released>> {
  const tagNames = {} as Record<Language, readonly string[]>;
  for (const language of LANGUAGES) {
    tagNames[language] = await git.tags(LANGUAGE_INFO[language].tagPrefix);
  }
  return resolveReleased(tagNames);
}

/** The release plan at `HEAD`: the last releases, the commits after them, and what they imply. */
export async function computePlan(git: Git): Promise<Result<ReleasePlan>> {
  const released = await resolve(git);
  if (!released.ok) {
    return released;
  }

  const commits = {} as Record<Language, readonly Commit[]>;
  for (const language of LANGUAGES) {
    commits[language] = await git.commitsAfter(released.value[language].ref);
  }

  return plan(released.value, commits as CommitsByLanguage);
}

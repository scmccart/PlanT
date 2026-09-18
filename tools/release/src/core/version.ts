/**
 * Plain `X.Y.Z` versions. Pre-release and build metadata are a non-goal of the release policy, so
 * they are rejected rather than carried.
 */

import { err, ok, type Result } from "./result.ts";

/** A parsed `MAJOR.MINOR.PATCH` version. */
export interface Version {
  readonly major: number;
  readonly minor: number;
  readonly patch: number;
}

const VERSION_PATTERN = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/;

/** Parses plain `X.Y.Z`; anything else (suffixes, leading zeros, a `v` prefix) is rejected. */
export function parse(text: string): Result<Version> {
  const match = VERSION_PATTERN.exec(text);
  if (match === null) {
    return err({ kind: "InvalidVersion", text });
  }

  const [, major, minor, patch] = match;
  return ok({ major: Number(major), minor: Number(minor), patch: Number(patch) });
}

/** The next patch version. */
export function bumpPatch(version: Version): Version {
  return { major: version.major, minor: version.minor, patch: version.patch + 1 };
}

/** The next minor version. */
export function bumpMinor(version: Version): Version {
  return { major: version.major, minor: version.minor + 1, patch: 0 };
}

/** The next major version. */
export function bumpMajor(version: Version): Version {
  return { major: version.major + 1, minor: 0, patch: 0 };
}

/** Whether two versions agree on MAJOR.MINOR, which every language's release must. */
export function sameMinor(left: Version, right: Version): boolean {
  return left.major === right.major && left.minor === right.minor;
}

/** Renders a version as the plain `X.Y.Z` token tags, declarations, and headings carry. */
export function format(version: Version): string {
  return `${version.major}.${version.minor}.${version.patch}`;
}

/**
 * The release tool's expected failures, as values.
 *
 * Every fallible core function returns one of these inside a `Result`; the core never throws for a
 * failure a user can cause. The shell turns an `Err` into a non-zero exit and a GitHub `::error::`
 * annotation built from {@linkcode describe}.
 */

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
  };

/** Renders an error as the single line the shell puts in its `::error::` annotation. */
export function describe(error: ReleaseError): string {
  switch (error.kind) {
    case "InvalidTitle":
      return `Invalid PR title "${error.text}": ${error.reason}`;
    case "InvalidVersion":
      return `Invalid version "${error.text}": expected a plain X.Y.Z version`;
  }
}

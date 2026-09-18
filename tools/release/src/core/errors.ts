/**
 * The release tool's expected failures, as values.
 *
 * Every fallible core function returns one of these inside a `Result`; the core never throws for a
 * failure a user can cause. The shell turns an `Err` into a non-zero exit and a GitHub `::error::`
 * annotation built from {@linkcode describe}.
 */

import type { Language } from "./language.ts";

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
    readonly kind: "DeclarationMissing";
    /** The language whose version declaration, or one of its mirrors, is incomplete. */
    readonly language: Language;
    /** The file the expected element is absent from, relative to the repository root. */
    readonly file: string;
  };

/** Renders an error as the single line the shell puts in its `::error::` annotation. */
export function describe(error: ReleaseError): string {
  switch (error.kind) {
    case "InvalidTitle":
      return `Invalid PR title "${error.text}": ${error.reason}`;
    case "InvalidVersion":
      return `Invalid version "${error.text}": expected a plain X.Y.Z version`;
    case "DeclarationMissing":
      return `No ${error.language} version declaration in ${error.file}`;
  }
}

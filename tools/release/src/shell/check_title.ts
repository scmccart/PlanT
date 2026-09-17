/**
 * The `check-title` command: the imperative shell around `parseTitle`.
 *
 * It reads the title the workflow passes in `PR_TITLE`, and on failure prints a GitHub `::error::`
 * annotation followed by the grammar a PR author needs to fix it.
 */

import { describe } from "../core/errors.ts";
import { COMMIT_TYPES, parseTitle, SCOPES, TITLE_FORMAT } from "../core/title.ts";

/** Runs `check-title`, writing with `write`, and returns the process exit code. */
export function runCheckTitle(write: (line: string) => void = console.log): number {
  const text = Deno.env.get("PR_TITLE");
  if (text === undefined) {
    write("::error::PR_TITLE is not set");
    return 1;
  }

  const result = parseTitle(text);
  if (result.ok) {
    return 0;
  }

  write(`::error::${describe(result.error)}`);
  write(`Expected format: ${TITLE_FORMAT}  (scope and ! are optional)`);
  write(`Allowed types: ${COMMIT_TYPES.join(", ")}`);
  write(`Allowed scopes: ${SCOPES.join(", ")}`);
  return 1;
}

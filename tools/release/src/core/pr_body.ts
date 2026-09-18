/**
 * The body of the one release pull request: what each language is releasing, and why.
 *
 * Separate from `changelog.ts` because it is a different artifact with a different lifetime — the
 * PR body is read once by a reviewer, the changelog is kept forever — even though both are built
 * from the same rendered notes.
 */

import { renderChangelogNotes } from "./changelog.ts";
import type { LanguageRelease, ReleasePlan } from "./policy.ts";
import { format } from "./version.ts";

/** The body of an empty plan's PR. The shell closes such a PR rather than opening one. */
const NOTHING_TO_RELEASE = "No language is releasing.\n";

/**
 * The release PR's body: a table of each releasing language's old and new version, then that
 * language's changelog notes under its own heading.
 */
export function renderPrBody(plan: ReleasePlan): string {
  if (plan.releases.length === 0) {
    return NOTHING_TO_RELEASE;
  }

  const table = [
    "| Language | From | To |",
    "| --- | --- | --- |",
    ...plan.releases.map(row),
  ].join("\n");
  const sections = plan.releases.map((release) =>
    `## ${release.language} ${format(release.to)}\n\n${renderChangelogNotes(release)}`
  );
  return `${table}\n\n${sections.join("\n")}`;
}

/** One language's row: its name and the versions it moves between. */
function row(release: LanguageRelease): string {
  return `| ${release.language} | ${format(release.from)} | ${format(release.to)} |`;
}

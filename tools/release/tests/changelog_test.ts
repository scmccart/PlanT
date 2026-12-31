import { deepStrictEqual, ok } from "node:assert/strict";
import { test } from "node:test";
import {
  ALIGNMENT_ONLY_NOTE,
  CHANGELOG_HEADER,
  extractSection,
  prependChangelog,
  renderChangelogSection,
} from "../src/core/changelog.ts";
import type { Commit, LanguageRelease } from "../src/core/policy.ts";
import type { Language } from "../src/core/language.ts";
import { describe } from "../src/core/errors.ts";
import { parse, type Version } from "../src/core/version.ts";
import { parseTitle } from "../src/core/title.ts";

/** Parses a version that the test author knows is valid. */
function version(text: string): Version {
  const result = parse(text);
  ok(result.ok, `test version "${text}" should parse`);
  return result.value;
}

/** A counting commit, identified only by its title: the renderer reads nothing else. */
function commit(title: string, breakingFooter = false): Commit {
  const parsed = parseTitle(title);
  ok(parsed.ok, `test title "${title}" should parse`);
  return { sha: "0".repeat(40), title: parsed.value, breakingFooter, files: [] };
}

/** One language's pending release. */
function release(
  language: Language,
  from: string,
  to: string,
  entries: readonly Commit[],
): LanguageRelease {
  return {
    language,
    from: version(from),
    to: version(to),
    entries,
    alignmentOnly: entries.length === 0,
  };
}

test("a mixed release renders one group per change type, in the fixed order", () => {
  const section = renderChangelogSection(
    release("rust", "0.2.3", "0.3.0", [
      commit("feat(rust): add plan repair (#14)"),
      commit("fix(rust)!: rename Planner.plan (#15)"),
      commit("fix(rust): handle an empty goal (#16)"),
      commit("perf(rust): index the fact store by functor (#17)"),
      commit("deps(rust): bump serde to 1.0.210 (#18)"),
      commit("refactor(rust): extract the clobber check", true),
    ]),
    "2026-09-17",
  );

  deepStrictEqual(
    section,
    `## 0.3.0 - 2026-09-17

### Breaking Changes

- rename Planner.plan ([#15](https://github.com/scmccart/Planter/pull/15))
- extract the clobber check

### Features

- add plan repair ([#14](https://github.com/scmccart/Planter/pull/14))

### Fixes

- handle an empty goal ([#16](https://github.com/scmccart/Planter/pull/16))

### Performance

- index the fact store by functor ([#17](https://github.com/scmccart/Planter/pull/17))

### Dependencies

- bump serde to 1.0.210 ([#18](https://github.com/scmccart/Planter/pull/18))
`,
  );
});

test("an alignment-only release renders the fixed sentence and no groups", () => {
  const section = renderChangelogSection(release("dotnet", "0.2.1", "0.3.0", []), "2026-09-17");

  deepStrictEqual(section, `## 0.3.0 - 2026-09-17\n\n${ALIGNMENT_ONLY_NOTE}\n`);
  ok(!section.includes("###"), "an alignment-only section carries no group headings");
  ok(
    ALIGNMENT_ONLY_NOTE.includes("no changes") && ALIGNMENT_ONLY_NOTE.includes("MAJOR.MINOR"),
    "the sentence states there are no changes and that the release keeps MAJOR.MINOR aligned",
  );
});

test("prepending to an empty changelog writes the file header first", () => {
  const section = renderChangelogSection(release("rust", "0.1.0", "0.2.0", []), "2026-09-17");

  deepStrictEqual(prependChangelog("", section), `${CHANGELOG_HEADER}\n\n${section}`);
  deepStrictEqual(prependChangelog("   \n\n", section), `${CHANGELOG_HEADER}\n\n${section}`);
  // A file that has a header but no section yet: the header survives and the section follows it.
  deepStrictEqual(
    prependChangelog(`${CHANGELOG_HEADER}\n`, section),
    `${CHANGELOG_HEADER}\n\n${section}`,
  );
});

test("prepending to a non-empty changelog lands under the header, above the sections", () => {
  const existing = `${CHANGELOG_HEADER}

## 0.2.0 - 2026-09-01

### Features

- add the fact store ([#3](https://github.com/scmccart/Planter/pull/3))

## 0.1.0 - 2026-08-01

### Features

- unify two flat terms ([#1](https://github.com/scmccart/Planter/pull/1))
`;
  const section = renderChangelogSection(
    release("rust", "0.2.0", "0.2.1", [commit("fix(rust): handle an empty goal (#9)")]),
    "2026-09-17",
  );

  deepStrictEqual(
    prependChangelog(existing, section),
    `${CHANGELOG_HEADER}

## 0.2.1 - 2026-09-17

### Fixes

- handle an empty goal ([#9](https://github.com/scmccart/Planter/pull/9))

## 0.2.0 - 2026-09-01

### Features

- add the fact store ([#3](https://github.com/scmccart/Planter/pull/3))

## 0.1.0 - 2026-08-01

### Features

- unify two flat terms ([#1](https://github.com/scmccart/Planter/pull/1))
`,
  );
});

test("a rendered section comes back out of the file it was prepended to", () => {
  const first = renderChangelogSection(
    release("rust", "0.1.0", "0.2.0", [commit("feat(rust): add the fact store (#3)")]),
    "2026-09-01",
  );
  const second = renderChangelogSection(
    release("rust", "0.2.0", "0.2.1", [commit("fix(rust): handle an empty goal (#9)")]),
    "2026-09-17",
  );
  const file = prependChangelog(prependChangelog("", first), second);

  const newest = extractSection(file, version("0.2.1"), "rust");
  ok(newest.ok, newest.ok ? "" : describe(newest.error));
  deepStrictEqual(newest.value, second);

  const oldest = extractSection(file, version("0.2.0"), "rust");
  ok(oldest.ok, oldest.ok ? "" : describe(oldest.error));
  deepStrictEqual(oldest.value, first);
});

test("a version with no section is NotesMissing", () => {
  const file = prependChangelog(
    "",
    renderChangelogSection(release("dotnet", "0.1.0", "0.2.0", []), "2026-09-17"),
  );

  const result = extractSection(file, version("0.3.0"), "dotnet");

  ok(!result.ok, "0.3.0 has no section");
  deepStrictEqual(result.error, {
    kind: "NotesMissing",
    language: "dotnet",
    version: version("0.3.0"),
  });
  deepStrictEqual(describe(result.error), "No dotnet/CHANGELOG.md section for 0.3.0");
});

test("a version heading is matched whole, not by prefix", () => {
  const file = prependChangelog(
    "",
    renderChangelogSection(release("rust", "0.2.0", "0.3.10", []), "2026-09-17"),
  );

  const result = extractSection(file, version("0.3.1"), "rust");

  ok(!result.ok, "0.3.1 must not match the 0.3.10 heading");
});

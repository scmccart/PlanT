import { deepStrictEqual, ok } from "node:assert/strict";
import { test } from "node:test";
import { renderPrBody } from "../src/core/pr_body.ts";
import { ALIGNMENT_ONLY_NOTE } from "../src/core/changelog.ts";
import type { Commit, LanguageRelease } from "../src/core/policy.ts";
import type { Language } from "../src/core/language.ts";
import { parse, type Version } from "../src/core/version.ts";
import { parseTitle } from "../src/core/title.ts";

/** Parses a version that the test author knows is valid. */
function version(text: string): Version {
  const result = parse(text);
  ok(result.ok, `test version "${text}" should parse`);
  return result.value;
}

/** A counting commit, identified only by its title. */
function commit(title: string): Commit {
  const parsed = parseTitle(title);
  ok(parsed.ok, `test title "${title}" should parse`);
  return { sha: "0".repeat(40), title: parsed.value, breakingFooter: false, files: [] };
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

test("the PR body tables the versions and then carries each language's notes", () => {
  const body = renderPrBody({
    releases: [
      release("dotnet", "0.2.1", "0.3.0", []),
      release("rust", "0.2.3", "0.3.0", [
        commit("feat(rust): add plan repair (#14)"),
        commit("fix(rust): handle an empty goal (#16)"),
      ]),
      release("typescript", "0.2.0", "0.3.0", []),
    ],
  });

  deepStrictEqual(
    body,
    `| Language | From | To |
| --- | --- | --- |
| dotnet | 0.2.1 | 0.3.0 |
| rust | 0.2.3 | 0.3.0 |
| typescript | 0.2.0 | 0.3.0 |

## dotnet 0.3.0

${ALIGNMENT_ONLY_NOTE}

## rust 0.3.0

### Features

- add plan repair ([#14](https://github.com/scmccart/Planter/pull/14))

### Fixes

- handle an empty goal ([#16](https://github.com/scmccart/Planter/pull/16))

## typescript 0.3.0

${ALIGNMENT_ONLY_NOTE}
`,
  );
});

test("a single-language release lists only that language", () => {
  const body = renderPrBody({
    releases: [release("rust", "0.3.1", "0.3.2", [commit("fix(rust): handle an empty goal (#9)")])],
  });

  ok(body.includes("| rust | 0.3.1 | 0.3.2 |"));
  ok(!body.includes("dotnet") && !body.includes("typescript"));
  ok(body.includes("## rust 0.3.2"));
});

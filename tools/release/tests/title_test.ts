import { deepStrictEqual, ok } from "node:assert/strict";
import { test } from "node:test";
import { parseTitle, type Title } from "../src/core/title.ts";

test("parseTitle accepts every valid form, with and without a trailing (#123)", () => {
  const cases: readonly { readonly text: string; readonly expected: Title }[] = [
    {
      text: "feat: add plan repair",
      expected: { type: "feat", breaking: false, subject: "add plan repair" },
    },
    {
      text: "feat: add plan repair (#123)",
      expected: { type: "feat", breaking: false, subject: "add plan repair", pr: 123 },
    },
    {
      text: "fix(rust): handle empty goal",
      expected: { type: "fix", scope: "rust", breaking: false, subject: "handle empty goal" },
    },
    {
      text: "feat(plugins): x",
      expected: { type: "feat", scope: "plugins", breaking: false, subject: "x" },
    },
    {
      text: "fix(rust): handle empty goal (#7)",
      expected: {
        type: "fix",
        scope: "rust",
        breaking: false,
        subject: "handle empty goal",
        pr: 7,
      },
    },
    {
      text: "feat!: drop legacy planner",
      expected: { type: "feat", breaking: true, subject: "drop legacy planner" },
    },
    {
      text: "feat!: drop legacy planner (#42)",
      expected: { type: "feat", breaking: true, subject: "drop legacy planner", pr: 42 },
    },
    {
      text: "fix(dotnet)!: rename Planner.Plan",
      expected: { type: "fix", scope: "dotnet", breaking: true, subject: "rename Planner.Plan" },
    },
    {
      text: "fix(dotnet)!: rename Planner.Plan (#1024)",
      expected: {
        type: "fix",
        scope: "dotnet",
        breaking: true,
        subject: "rename Planner.Plan",
        pr: 1024,
      },
    },
    {
      text: "chore(deps): bump xunit to 2.9.3",
      expected: { type: "chore", scope: "deps", breaking: false, subject: "bump xunit to 2.9.3" },
    },
    {
      text: "fix: revert plan repair",
      expected: { type: "fix", breaking: false, subject: "revert plan repair" },
    },
    {
      text: "chore: release dotnet 0.2.0, rust 0.2.0, typescript 0.2.0",
      expected: {
        type: "chore",
        breaking: false,
        subject: "release dotnet 0.2.0, rust 0.2.0, typescript 0.2.0",
      },
    },
  ];

  for (const { text, expected } of cases) {
    const result = parseTitle(text);
    ok(result.ok, `expected ${JSON.stringify(text)} to parse`);
    deepStrictEqual(result.value, expected, text);
  }
});

test("parseTitle omits scope and pr rather than setting them undefined", () => {
  const result = parseTitle("docs: clarify corpus format");
  ok(result.ok);
  ok(!("scope" in result.value), "scope should be absent");
  ok(!("pr" in result.value), "pr should be absent");
});

test("parseTitle accepts every allowed type and scope", () => {
  const types = [
    "feat",
    "fix",
    "perf",
    "deps",
    "docs",
    "test",
    "ci",
    "chore",
    "refactor",
    "build",
    "style",
  ];
  const scopes = [
    "dotnet",
    "rust",
    "typescript",
    "corpus",
    "fixtures",
    "plugins",
    "docs",
    "ci",
    "release",
    "deps",
  ];

  for (const type of types) {
    const result = parseTitle(`${type}: do a thing`);
    ok(result.ok, `expected type ${type} to be allowed`);
    deepStrictEqual(result.value.type, type);
  }

  for (const scope of scopes) {
    const result = parseTitle(`fix(${scope}): do a thing`);
    ok(result.ok, `expected scope ${scope} to be allowed`);
    deepStrictEqual(result.value.scope, scope);
  }
});

test("parseTitle rejects every non-conforming title with its reason", () => {
  const cases: readonly { readonly text: string; readonly reason: string }[] = [
    // GitHub's default revert title: there is no `revert` type, so it is rejected like any other
    // non-conforming title. A revert PR is titled by its effect instead.
    { text: 'Revert "feat: add thing"', reason: "does not match type(scope)!: subject" },
    { text: "revert: add thing", reason: 'unknown type "revert"' },
    { text: "Feat: add thing", reason: 'unknown type "Feat"' },
    { text: "wip: add thing", reason: 'unknown type "wip"' },
    { text: "fix(planner): handle empty goal", reason: 'unknown scope "planner"' },
    { text: "fix(): handle empty goal", reason: 'unknown scope ""' },
    // Scopes are folder names: the plugin folder is `plugins/`, so the singular is not a scope.
    { text: "feat(plugin): x", reason: 'unknown scope "plugin"' },
    { text: "feat: ", reason: "empty subject" },
    { text: "feat:    ", reason: "empty subject" },
    { text: "feat: (#12)", reason: "empty subject" },
    { text: "Epic 16 stuff", reason: 'missing the ": " separator' },
    { text: "", reason: 'missing the ": " separator' },
    { text: "feat:no space", reason: "does not match type(scope)!: subject" },
    { text: " feat: leading space", reason: "does not match type(scope)!: subject" },
    { text: "feat(rust: unbalanced", reason: "does not match type(scope)!: subject" },
    { text: "feat(rust)(extra): two scopes", reason: "does not match type(scope)!: subject" },
  ];

  for (const { text, reason } of cases) {
    const result = parseTitle(text);
    ok(!result.ok, `expected ${JSON.stringify(text)} to be rejected`);
    deepStrictEqual(result.error, { kind: "InvalidTitle", text, reason }, text);
  }
});

import { execFile } from "node:child_process";
import { deepStrictEqual, ok } from "node:assert/strict";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { COMMIT_TYPES, SCOPES, TITLE_FORMAT } from "../src/core/title.ts";

const repoRoot = fileURLToPath(new URL("../../..", import.meta.url));

/**
 * `pr-title.yml`'s flags, exactly: the tool runs from the repository root under Node's permission
 * model with read access to `tools/release/` alone. Without a `package.json` that says
 * `"type": "module"` in that folder, Node cannot load the TypeScript as ES modules, so this test
 * is also what proves the workflow's invocation works.
 */
const WORKFLOW_ARGS = [
  "--permission",
  "--allow-fs-read=tools/release/",
  "tools/release/main.ts",
  "check-title",
];

type Outcome = { code: number; stdout: string; stderr: string };

/** Runs `check-title` the way `pr-title.yml` does: `PR_TITLE` (when given) is the only variable. */
async function checkTitle(prTitle: string | undefined): Promise<Outcome> {
  const env: Record<string, string> = {};
  if (prTitle !== undefined) {
    env.PR_TITLE = prTitle;
  }
  return await new Promise((resolve) => {
    execFile(
      process.execPath,
      WORKFLOW_ARGS,
      { cwd: repoRoot, env, encoding: "utf8" },
      (error, stdout, stderr) => {
        const code = error === null ? 0 : (error as { code?: unknown }).code;
        ok(typeof code === "number", `the tool could not be spawned: ${String(error)}`);
        resolve({ code, stdout, stderr });
      },
    );
  });
}

// The exact output a workflow log shows for a rejected title.
const INVALID_STDOUT = [
  '::error::Invalid PR title "bad title": missing the ": " separator',
  "Expected format: type(scope)!: subject  (scope and ! are optional)",
  "Allowed types: feat, fix, perf, deps, docs, test, ci, chore, refactor, build, style",
  "Allowed scopes: dotnet, rust, typescript, corpus, fixtures, plugins, docs, ci, release, deps",
  "",
].join("\n");

// CONTRIBUTING.md scenario: Invalid title.
test("check-title fails an invalid title and shows the format, types, and scopes", async () => {
  const { code, stdout, stderr } = await checkTitle("Epic 16 stuff");
  const output = stdout + stderr;

  ok(code !== 0, `expected a non-zero exit, got ${code}`);
  // The exact output a workflow log shows for a rejected title, on stdout alone.
  deepStrictEqual(await checkTitle("bad title"), { code: 1, stdout: INVALID_STDOUT, stderr: "" });
  ok(output.includes("::error::"));
  ok(output.includes("Epic 16 stuff"));
  ok(output.includes(TITLE_FORMAT));
  for (const type of COMMIT_TYPES) {
    ok(output.includes(type));
  }
  for (const scope of SCOPES) {
    ok(output.includes(scope));
  }
});

// CONTRIBUTING.md scenario: Scoped title.
test("check-title passes a scoped title", async () => {
  const { code, stdout, stderr } = await checkTitle("fix(rust): handle empty goal");

  deepStrictEqual(code, 0, stdout + stderr);
  // An accepted title is silent: exit 0, nothing on stdout or stderr.
  deepStrictEqual(await checkTitle("feat(typescript): x"), { code: 0, stdout: "", stderr: "" });
});

test("check-title fails when PR_TITLE is unset", async () => {
  const { code, stdout, stderr } = await checkTitle(undefined);

  ok(code !== 0, `expected a non-zero exit, got ${code}`);
  ok((stdout + stderr).includes("PR_TITLE"));
});

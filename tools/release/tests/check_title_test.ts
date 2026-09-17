import { assert, assertEquals, assertStringIncludes } from "@std/assert";
import { COMMIT_TYPES, SCOPES, TITLE_FORMAT } from "../src/core/title.ts";

const repoRoot = new URL("../../..", import.meta.url).pathname;

/** Runs `check-title` the way `pr-title.yml` does: as a process with only `PR_TITLE` in its env. */
async function checkTitle(prTitle: string): Promise<{ code: number; output: string }> {
  const command = new Deno.Command(Deno.execPath(), {
    args: ["run", "--allow-env=PR_TITLE", "tools/release/main.ts", "check-title"],
    cwd: repoRoot,
    env: { PR_TITLE: prTitle },
    clearEnv: false,
    stdout: "piped",
    stderr: "piped",
  });
  const { code, stdout, stderr } = await command.output();
  const decoder = new TextDecoder();
  return { code, output: decoder.decode(stdout) + decoder.decode(stderr) };
}

// CONTRIBUTING.md scenario: Invalid title.
Deno.test("check-title fails an invalid title and shows the format, types, and scopes", async () => {
  const { code, output } = await checkTitle("Epic 16 stuff");

  assert(code !== 0, `expected a non-zero exit, got ${code}`);
  assertStringIncludes(output, "::error::");
  assertStringIncludes(output, "Epic 16 stuff");
  assertStringIncludes(output, TITLE_FORMAT);
  for (const type of COMMIT_TYPES) {
    assertStringIncludes(output, type);
  }
  for (const scope of SCOPES) {
    assertStringIncludes(output, scope);
  }
});

// CONTRIBUTING.md scenario: Scoped title.
Deno.test("check-title passes a scoped title", async () => {
  const { code, output } = await checkTitle("fix(rust): handle empty goal");

  assertEquals(code, 0, output);
});

Deno.test("check-title fails when PR_TITLE is unset", async () => {
  const command = new Deno.Command(Deno.execPath(), {
    args: ["run", "--allow-env=PR_TITLE", "tools/release/main.ts", "check-title"],
    cwd: repoRoot,
    stdout: "piped",
    stderr: "piped",
  });
  const { code, stdout, stderr } = await command.output();
  const output = new TextDecoder().decode(stdout) + new TextDecoder().decode(stderr);

  assert(code !== 0, `expected a non-zero exit, got ${code}`);
  assertStringIncludes(output, "PR_TITLE");
});

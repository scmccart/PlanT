/**
 * The {@linkcode GitHub} port over the `gh` CLI: the four pull-request operations the single
 * release PR needs, and nothing else.
 *
 * Every invocation carries the release token in `GH_TOKEN` rather than on the command line, so a
 * failed command's message — which is printed verbatim — cannot leak it. A `gh` that exits non-zero
 * or cannot be spawned at all is a {@linkcode ProcessFailure}, the shell's fatal form: the release
 * tool's *expected* failures all come from the core.
 */

import { mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { ProcessFailure } from "./git.ts";
import { spawnAndWait } from "./process.ts";
import type { GitHub, PullRequest, PullRequestContent } from "./ports.ts";

/** The number at the end of a pull request's URL, which is all `gh pr create` prints. */
const PR_URL_PATTERN = /\/pull\/(\d+)\s*$/;

/**
 * The pull requests `gh pr list --json number,title` answered with.
 *
 * `gh` exiting 0 is not a promise about its stdout: a warning, a broken pager, or a future change
 * of shape can reach it. Everything that is not the expected list — text that does not parse, a
 * `null`, an object, an entry missing a field — is a {@linkcode ProcessFailure} naming what was
 * actually printed, because anything else escapes the CLI's fatal form as a raw stack.
 */
function parsePullRequests(output: string): readonly PullRequest[] {
  let parsed: unknown;
  try {
    parsed = JSON.parse(output);
  } catch {
    throw new ProcessFailure(`gh pr list printed no JSON: ${output.trim()}`);
  }

  if (!Array.isArray(parsed) || !parsed.every(isPullRequest)) {
    throw new ProcessFailure(`gh pr list printed no pull request list: ${output.trim()}`);
  }
  // Rebuilt rather than passed through, so nothing else `gh` chose to print rides along.
  return parsed.map((found) => ({ number: found.number, title: found.title }));
}

/** Whether one parsed entry is the pull request the release flow reads back. */
function isPullRequest(value: unknown): value is PullRequest {
  if (typeof value !== "object" || value === null) {
    return false;
  }
  const found = value as Partial<PullRequest>;
  return typeof found.number === "number" && typeof found.title === "string";
}

/**
 * The pull-request side of `gh`, authenticated with `token` and — when `repository` is given, as
 * `$GITHUB_REPOSITORY` supplies it in a workflow — scoped to that repository rather than to
 * whatever remote the current directory has.
 */
export function createGitHub(token: string, repository?: string): GitHub {
  /** The repository selector every command carries, or nothing outside a workflow. */
  const scope = repository === undefined ? [] : ["--repo", repository];

  /**
   * Spawns `gh` and waits for it. `.output()` *rejects* when the executable cannot be spawned at
   * all — there is no exit code in that case — so that becomes a {@linkcode ProcessFailure} here,
   * as a non-zero exit does below.
   */
  async function run(...args: string[]): Promise<string> {
    const result = await spawnAndWait("gh", args, { env: { GH_TOKEN: token } });
    if (!result.spawned) {
      throw new ProcessFailure(`could not run gh ${args.join(" ")}: ${result.reason}`);
    }
    if (result.code !== 0) {
      throw new ProcessFailure(
        `gh ${args.join(" ")} exited ${result.code}: ${result.stderr.trim()}`,
      );
    }
    return result.stdout;
  }

  /**
   * Runs `gh` with the body in a file. The body is markdown of arbitrary length with blank lines
   * and backticks in it; a file keeps it out of the argument list entirely.
   */
  async function withBody(body: string, build: (file: string) => string[]): Promise<string> {
    const directory = await mkdtemp(join(tmpdir(), "planter-release-body-"));
    const file = join(directory, "body.md");
    try {
      await writeFile(file, body);
      return await run(...build(file));
    } finally {
      await rm(directory, { recursive: true, force: true });
    }
  }

  return {
    async openPullRequest(head: string): Promise<PullRequest | null> {
      const output = await run(
        "pr",
        "list",
        ...scope,
        "--head",
        head,
        "--state",
        "open",
        "--limit",
        "1",
        "--json",
        "number,title",
      );
      const found = parsePullRequests(output);
      return found.length === 0 ? null : found[0];
    },

    async createPullRequest(content: PullRequestContent): Promise<PullRequest> {
      const output = await withBody(content.body, (file) => [
        "pr",
        "create",
        ...scope,
        "--head",
        content.head,
        "--base",
        content.base,
        "--title",
        content.title,
        "--body-file",
        file,
        "--label",
        content.label,
      ]);

      // `gh pr create` prints the new pull request's URL and nothing else.
      const match = PR_URL_PATTERN.exec(output);
      if (match === null) {
        throw new ProcessFailure(`gh pr create printed no pull request URL: ${output.trim()}`);
      }
      return { number: Number(match[1]), title: content.title };
    },

    async editPullRequest(number: number, content: PullRequestContent): Promise<void> {
      // The label is re-added rather than assumed: a maintainer may have taken it off, and adding a
      // label the pull request already carries is a no-op.
      await withBody(content.body, (file) => [
        "pr",
        "edit",
        String(number),
        ...scope,
        "--title",
        content.title,
        "--body-file",
        file,
        "--add-label",
        content.label,
      ]);
    },

    async closePullRequest(number: number): Promise<void> {
      await run("pr", "close", String(number), ...scope);
    },
  };
}

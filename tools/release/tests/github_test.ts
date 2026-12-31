/**
 * The `GitHub` adapter against a stub `gh` on `PATH`. The stub prints whatever
 * `$GH_STUB_OUTPUT` holds and exits 0, which is how the adapter's reading of untrusted stdout is
 * exercised without touching the GitHub API.
 *
 * Only `openPullRequest` reads `gh`'s stdout structurally; the other three commands are covered
 * here for the exit-code path they share.
 */

import { deepStrictEqual } from "node:assert/strict";
import { chmod, mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { rejectsWith } from "./rejects_with.ts";
import { createGitHub } from "../src/shell/github.ts";
import { ProcessFailure } from "../src/shell/git.ts";
import type { PullRequest, PullRequestContent } from "../src/shell/ports.ts";

/** Runs `work` with a `gh` on `PATH` that prints `output` and exits 0. */
async function withStubGh<T>(output: string, work: () => Promise<T>): Promise<T> {
  const dir = await mkdtemp(join(tmpdir(), "planter-release-gh-"));
  await writeFile(`${dir}/gh`, '#!/bin/sh\nprintf "%s\\n" "$GH_STUB_OUTPUT"\n');
  await chmod(`${dir}/gh`, 0o700);

  const path = process.env.PATH ?? "";
  process.env.PATH = `${dir}:${path}`;
  process.env.GH_STUB_OUTPUT = output;
  try {
    return await work();
  } finally {
    process.env.PATH = path;
    delete process.env.GH_STUB_OUTPUT;
    await rm(dir, { recursive: true, force: true });
  }
}

/** The open pull request the adapter reads back from a stub that printed `output`. */
function openPullRequest(output: string): Promise<PullRequest | null> {
  return withStubGh(output, () => createGitHub("token").openPullRequest("release/next"));
}

test("an empty list is no open release pull request", async () => {
  deepStrictEqual(await openPullRequest("[]"), null);
});

test("a populated list is its first pull request", async () => {
  deepStrictEqual(await openPullRequest('[{"number":7,"title":"chore: release rust 0.1.1"}]'), {
    number: 7,
    title: "chore: release rust 0.1.1",
  });
});

// The regression guard: output that parses but is not the expected list must not reach a property
// access. `main.ts` rethrows anything that is not a `ProcessFailure`, so a `TypeError` here would
// end the run in a stack trace with no `::error::` annotation at all.
test("gh output that is not a list of pull requests is a process failure", async () => {
  const shapes = [
    "null",
    '{"number":1}',
    "[null]",
    '[{"number":"7","title":"t"}]',
    '[{"number":7}]',
    "a pager wrote this",
    "",
  ];

  for (const shape of shapes) {
    const failure = await rejectsWith(
      () => openPullRequest(shape),
      ProcessFailure,
      "gh pr list printed",
    );
    // The message says what `gh` actually printed, which is what a maintainer needs to see.
    deepStrictEqual(failure.message.includes(shape.trim()), true, failure.message);
  }
});

test("a gh command that exits non-zero is a process failure", async () => {
  const dir = await mkdtemp(join(tmpdir(), "planter-release-gh-"));
  await writeFile(`${dir}/gh`, '#!/bin/sh\necho "could not resolve to a Repository" >&2\nexit 1\n');
  await chmod(`${dir}/gh`, 0o700);

  const path = process.env.PATH ?? "";
  process.env.PATH = `${dir}:${path}`;
  try {
    const github = createGitHub("token", "scmccart/Planter");
    await rejectsWith(
      () => github.closePullRequest(7),
      ProcessFailure,
      "gh pr close 7 --repo scmccart/Planter exited 1",
    );
    await rejectsWith(() => github.editPullRequest(7, content()), ProcessFailure, "exited 1");
    // `gh pr create` prints the new pull request's URL; a run that printed none is a failure too,
    // rather than a pull request numbered `NaN`.
    await rejectsWith(() => github.createPullRequest(content()), ProcessFailure, "exited 1");
  } finally {
    process.env.PATH = path;
    await rm(dir, { recursive: true, force: true });
  }
});

test("a create that prints no pull request URL is a process failure", async () => {
  await withStubGh("nothing useful", async () => {
    await rejectsWith(
      () => createGitHub("token").createPullRequest(content()),
      ProcessFailure,
      "gh pr create printed no pull request URL",
    );
  });
});

/** The release PR's content, as the command builds it. */
function content(): PullRequestContent {
  return {
    title: "chore: release rust 0.1.1",
    body: "| Language | From | To |\n",
    head: "release/next",
    base: "main",
    label: "release",
  };
}

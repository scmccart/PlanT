/**
 * The `release-pr` command: the one place the release tool writes anything.
 *
 * It computes the plan from the repository (read-only, through the {@linkcode Git} port), and then
 * — from a fresh checkout of the commit it planned against — applies the version edits, the
 * changelog sections, and the .NET public-API move, commits them under one conventional subject,
 * force-pushes `release/next`, and opens or updates the single release PR. The branch is rebuilt
 * every time, so it never conflicts and never carries a manual commit.
 *
 * Every decision here comes from the core: which languages release and at which version
 * (`plan`), what each file's new text is (the declaration editors, `prependChangelog`,
 * `shipPublicApi`), and what the PR says (`renderPrBody`). This module supplies the effects and the
 * order they happen in.
 */

import { prependChangelog, renderChangelogSection } from "../core/changelog.ts";
import {
  RUST_LOCK_FILE,
  setDenoVersion,
  setDotnetVersion,
  setRustLockVersion,
  setRustVersion,
} from "../core/declarations.ts";
import { resolveReleased } from "../core/detect.ts";
import { describe, type ReleaseError } from "../core/errors.ts";
import { type Language, LANGUAGE_INFO, LANGUAGES } from "../core/language.ts";
import { type Commit, type CommitsByLanguage, plan, type ReleasePlan } from "../core/policy.ts";
import { renderPrBody } from "../core/pr_body.ts";
import { shipPublicApi } from "../core/public_api.ts";
import type { Result } from "../core/result.ts";
import type { Version } from "../core/version.ts";
import { ProcessFailure } from "./git.ts";
import type { Git, GitHub, PullRequestContent } from "./ports.ts";

/** The branch the release commit is force-pushed to, and the one release PR's head. */
export const RELEASE_BRANCH = "release/next";

/** The branch the release PR targets. */
export const RELEASE_BASE = "main";

/** The label every release PR carries. */
export const RELEASE_LABEL = "release";

/** The remote the release branch is pushed to. */
const REMOTE = "origin";

/**
 * The identity the release commit is authored under. Set per command rather than in the
 * repository's config, because a workflow runner has no identity of its own.
 */
const AUTHOR = {
  name: "github-actions[bot]",
  email: "41898282+github-actions[bot]@users.noreply.github.com",
};

/** The three .NET packages whose public API the release ships, by their project folder. */
const DOTNET_PACKAGES: readonly string[] = [
  "dotnet/src/PlanT",
  "dotnet/src/PlanT.Storage",
  "dotnet/src/PlanT.Storage.Files",
];

/** What the command needs beyond the ports: where to work, what to push with, and today's date. */
export interface ReleasePrOptions {
  /** The checkout the plan is computed from and the fresh checkout is taken from. */
  readonly repository: string;
  /** `$RELEASE_PR_TOKEN`, or `undefined` when the secret is not configured. */
  readonly token: string | undefined;
  /** Today, as `YYYY-MM-DD`: the date the changelog sections carry. The core has no clock. */
  readonly date: string;
}

/** One file to write in the fresh checkout. */
interface FileEdit {
  /** The path, relative to the repository root — also what is staged. */
  readonly path: string;
  readonly text: string;
}

/**
 * The variable the credential helper below reads the release token from. The helper names it; only
 * the child process's environment ever holds the value.
 */
const TOKEN_ENV = "PLANT_RELEASE_PR_TOKEN";

/**
 * A credential helper that answers `get` with the release token, and nothing else — no store, no
 * erase, no prompt. Written as a shell snippet because that is the only form `credential.helper`
 * takes; it dereferences the variable by name, so the token itself is never an argument.
 */
const CREDENTIAL_HELPER =
  `!f() { test "$1" = get && printf 'username=x-access-token\npassword=%s\n' "$${TOKEN_ENV}"; }; f`;

/**
 * The push that publishes the release branch, as the arguments and the environment it runs with.
 *
 * The token reaches `git` through the environment alone: a process's arguments are world-readable
 * on `/proc` for as long as it runs, so a credential there would be exposed before any message
 * could redact it. That is the same rule `github.ts` follows with `GH_TOKEN`.
 *
 * The two resets before it matter as much as the helper. An empty `credential.helper` clears the
 * ones the system and global configs carry, so only this one answers; an empty
 * `http.extraHeader` clears the credential `actions/checkout` persists in the repository's config,
 * which would otherwise authenticate the push as `GITHUB_TOKEN` — the very thing the dedicated
 * token exists to avoid.
 */
export function pushCommand(token: string): {
  readonly args: readonly string[];
  readonly env: Readonly<Record<string, string>>;
} {
  return {
    args: [
      "-c",
      "credential.helper=",
      "-c",
      `credential.helper=${CREDENTIAL_HELPER}`,
      "-c",
      "http.https://github.com/.extraheader=",
      "push",
      "--force",
      "--quiet",
      REMOTE,
      `HEAD:refs/heads/${RELEASE_BRANCH}`,
    ],
    env: { [TOKEN_ENV]: token },
  };
}

/**
 * The release commit's subject, which is also the PR's title: `chore: release rust 0.3.2`, listing
 * only the releasing languages. It is a conventional commit because it becomes a subject on `main`,
 * where the title check and the policy both read it — and `chore` releases nothing, so the release
 * commit cannot itself ask for a release.
 */
export function releaseTitle(computed: ReleasePlan): string {
  const languages = computed.releases.map((release) => `${release.language} ${format(release.to)}`);
  return `chore: release ${languages.join(", ")}`;
}

/** Renders a version as the plain `X.Y.Z` token. */
function format(version: Version): string {
  return `${version.major}.${version.minor}.${version.patch}`;
}

/** Hides a token that reached a command line, so a failure message can be printed verbatim. */
export function redact(text: string): string {
  return text.replace(/\/\/[^/@\s]*@/g, "//***@");
}

/** Prints an expected failure the way GitHub surfaces it, and gives the process its exit code. */
function fail(error: ReleaseError, write: (line: string) => void): number {
  write(`::error::${describe(error)}`);
  return 1;
}

/**
 * Runs one `git` command in `cwd`, with `env` added to the environment it inherits. Mirrors
 * `git.ts`'s guard — a command that cannot be spawned rejects rather than exiting, and neither form
 * may escape as a raw crash — and additionally redacts the messages, as defence in depth for
 * anything credential-shaped that reaches one.
 */
async function runGit(
  cwd: string,
  args: readonly string[],
  env: Readonly<Record<string, string>> = {},
): Promise<string> {
  let result: Deno.CommandOutput;
  try {
    result = await new Deno.Command("git", {
      args: [...args],
      cwd,
      env,
      stdout: "piped",
      stderr: "piped",
    }).output();
  } catch (error) {
    const reason = error instanceof Error ? error.message : String(error);
    throw new ProcessFailure(redact(`could not run git ${args.join(" ")}: ${reason}`));
  }

  const decoder = new TextDecoder();
  if (result.code !== 0) {
    throw new ProcessFailure(
      redact(
        `git ${args.join(" ")} exited ${result.code}: ${decoder.decode(result.stderr).trim()}`,
      ),
    );
  }
  return decoder.decode(result.stdout);
}

/** Each language's last release, from the tags the repository carries. */
async function resolve(git: Git) {
  const tagNames = {} as Record<Language, readonly string[]>;
  for (const language of LANGUAGES) {
    tagNames[language] = await git.tags(LANGUAGE_INFO[language].tagPrefix);
  }
  return resolveReleased(tagNames);
}

/**
 * A file's text in the fresh checkout, or `""` when it is not there. An absent file is empty
 * rather than an error: a language's first release creates its `CHANGELOG.md`, and a package whose
 * Shipped surface has never been written starts from nothing. A file a *declaration* must be read
 * from is the core's business — the editors answer `DeclarationMissing` for empty text.
 */
async function read(checkout: string, path: string): Promise<string> {
  return await readOrNull(checkout, path) ?? "";
}

/** A file's text in the fresh checkout, or `null` when it is not there at all. */
async function readOrNull(checkout: string, path: string): Promise<string | null> {
  try {
    return await Deno.readTextFile(`${checkout}/${path}`);
  } catch (error) {
    if (error instanceof Deno.errors.NotFound) {
      return null;
    }
    throw error;
  }
}

/** One language's version-declaration edits, mirrors included. */
async function declarationEdits(
  checkout: string,
  language: Language,
  version: Version,
): Promise<Result<readonly FileEdit[]>> {
  const file = LANGUAGE_INFO[language].declarationFile;
  const declaration = await read(checkout, file);

  if (language === "dotnet") {
    return single(setDotnetVersion(declaration, version), file);
  }
  if (language === "typescript") {
    return single(setDenoVersion(declaration, version), file);
  }

  // Rust's version lives in three files' worth of tokens; they move in one edit or not at all, so
  // the lockfile can never disagree with the manifest a `--locked` build checks it against.
  const manifest = setRustVersion(declaration, version);
  if (!manifest.ok) {
    return manifest;
  }
  const lock = setRustLockVersion(await read(checkout, RUST_LOCK_FILE), version);
  if (!lock.ok) {
    return lock;
  }
  return {
    ok: true,
    value: [{ path: file, text: manifest.value }, { path: RUST_LOCK_FILE, text: lock.value }],
  };
}

/** One edited file, or the failure that stopped it. */
function single(edited: Result<string>, path: string): Result<readonly FileEdit[]> {
  return edited.ok ? { ok: true, value: [{ path, text: edited.value }] } : edited;
}

/**
 * The .NET API diff: every package's Unshipped entries moved into its Shipped file.
 *
 * A package with no `PublicAPI.Unshipped.txt` has nothing to ship and is skipped, so the release
 * never creates the analyzer's files for a project that does not track its API surface. A package
 * whose Unshipped file holds only its header produces the text it already has, which stages as no
 * change at all.
 */
async function publicApiEdits(checkout: string): Promise<readonly FileEdit[]> {
  const edits: FileEdit[] = [];
  for (const project of DOTNET_PACKAGES) {
    const shipped = `${project}/PublicAPI.Shipped.txt`;
    const unshipped = `${project}/PublicAPI.Unshipped.txt`;
    const pending = await readOrNull(checkout, unshipped);
    if (pending === null) {
      continue;
    }
    const api = shipPublicApi(await read(checkout, shipped), pending);
    edits.push({ path: shipped, text: api.shipped }, { path: unshipped, text: api.unshipped });
  }
  return edits;
}

/**
 * Every file the release changes: each releasing language's declaration (and mirrors) and
 * changelog, plus the .NET API diff when .NET releases. A language that is not releasing appears
 * nowhere, which is what keeps a Rust-only release out of `dotnet/` and `typescript/`.
 */
async function releaseEdits(
  checkout: string,
  computed: ReleasePlan,
  date: string,
): Promise<Result<readonly FileEdit[]>> {
  const edits: FileEdit[] = [];
  for (const release of computed.releases) {
    const declarations = await declarationEdits(checkout, release.language, release.to);
    if (!declarations.ok) {
      return declarations;
    }
    edits.push(...declarations.value);

    const path = LANGUAGE_INFO[release.language].changelogPath;
    const section = renderChangelogSection(release, date);
    edits.push({ path, text: prependChangelog(await read(checkout, path), section) });

    if (release.language === "dotnet") {
      edits.push(...await publicApiEdits(checkout));
    }
  }
  return { ok: true, value: edits };
}

/** Writes one edit into the fresh checkout, creating the directories above it. */
async function apply(checkout: string, edit: FileEdit): Promise<void> {
  const full = `${checkout}/${edit.path}`;
  await Deno.mkdir(full.slice(0, full.lastIndexOf("/")), { recursive: true });
  await Deno.writeTextFile(full, edit.text);
}

/**
 * Runs `work` against a fresh checkout of `base`, and removes it either way.
 *
 * The checkout is a detached `git worktree` under `$TMPDIR`: it shares the repository's objects and
 * remotes — so the push goes to the same `origin` the workflow checked out — without touching the
 * invoking checkout's working tree, index, or current branch.
 */
async function withCheckout<T>(
  repository: string,
  base: string,
  work: (checkout: string) => Promise<T>,
): Promise<T> {
  const parent = await Deno.makeTempDir({ prefix: "plant-release-checkout-" });
  const checkout = `${parent}/release`;
  await runGit(repository, ["worktree", "add", "--detach", "--quiet", checkout, base]);
  try {
    return await work(checkout);
  } finally {
    await runGit(repository, ["worktree", "remove", "--force", checkout]);
    await Deno.remove(parent, { recursive: true });
  }
}

/** Commits the edits in the fresh checkout and force-pushes them as the release branch. */
async function pushRelease(
  checkout: string,
  edits: readonly FileEdit[],
  title: string,
  token: string,
): Promise<void> {
  for (const edit of edits) {
    await apply(checkout, edit);
  }

  // Only the edited paths are staged. Whatever else a workflow runner has left in the tree —
  // build output, restored packages — cannot reach the release commit.
  await runGit(checkout, ["add", "--", ...edits.map((edit) => edit.path)]);
  await runGit(checkout, [
    "-c",
    `user.name=${AUTHOR.name}`,
    "-c",
    `user.email=${AUTHOR.email}`,
    "commit",
    "--quiet",
    "-m",
    title,
  ]);

  // The remote is named rather than spelled out, so the release token has no URL to hide in: `git`
  // resolves `origin` itself and asks the credential helper for the rest.
  const push = pushCommand(token);
  await runGit(checkout, push.args, push.env);
}

/**
 * The release PR: the plan, the release commit, and the one pull request that carries it.
 *
 * Nothing is written until the plan succeeds and the token is present, so a refused release — and a
 * misconfigured repository — leaves the branch and the PR exactly as they were.
 */
export async function runReleasePr(
  git: Git,
  github: GitHub,
  options: ReleasePrOptions,
  write: (line: string) => void = console.log,
): Promise<number> {
  const released = await resolve(git);
  if (!released.ok) {
    return fail(released.error, write);
  }

  const commits = {} as Record<Language, readonly Commit[]>;
  for (const language of LANGUAGES) {
    commits[language] = await git.commitsAfter(released.value[language].ref);
  }

  const computed = plan(released.value, commits as CommitsByLanguage);
  if (!computed.ok) {
    return fail(computed.error, write);
  }

  // Every path below touches GitHub, and the closing path touches it first.
  if (options.token === undefined || options.token === "") {
    write("::error::RELEASE_PR_TOKEN is not set: the release PR cannot be pushed or opened");
    return 1;
  }

  if (computed.value.releases.length === 0) {
    const open = await github.openPullRequest(RELEASE_BRANCH);
    if (open !== null) {
      await github.closePullRequest(open.number);
    }
    write("Nothing to release.");
    return 0;
  }

  // The plan was computed from `HEAD`, which on the workflow's push to `main` *is* `main`; building
  // the commit on that same sha is what keeps the release PR's contents and its plan in agreement.
  const base = await git.resolve("HEAD");
  if (base === null) {
    throw new ProcessFailure("HEAD does not resolve to a commit");
  }

  const title = releaseTitle(computed.value);
  const token = options.token;
  const pushed = await withCheckout(options.repository, base, async (checkout) => {
    // The edits are read out of the fresh checkout and, when every one of them applies, written
    // back into it. An edit that fails stops the whole release: nothing is committed or pushed, so
    // the branch never carries a half-applied version bump.
    const edits = await releaseEdits(checkout, computed.value, options.date);
    if (!edits.ok) {
      return edits;
    }
    await pushRelease(checkout, edits.value, title, token);
    return edits;
  });
  if (!pushed.ok) {
    return fail(pushed.error, write);
  }

  const content: PullRequestContent = {
    title,
    body: renderPrBody(computed.value),
    head: RELEASE_BRANCH,
    base: RELEASE_BASE,
    label: RELEASE_LABEL,
  };
  const open = await github.openPullRequest(RELEASE_BRANCH);
  if (open === null) {
    const created = await github.createPullRequest(content);
    write(`Opened #${created.number}: ${title}`);
  } else {
    await github.editPullRequest(open.number, content);
    write(`Updated #${open.number}: ${title}`);
  }
  return 0;
}

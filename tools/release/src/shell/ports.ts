/**
 * The shell's two effect ports. Everything the release tool learns about the world, and everything
 * it changes outside its own process, goes through one of these; the core sees only the values they
 * return (see `docs/reference/imperative-shell-functional-core.md`).
 *
 * Both are faked in tests. Only `Git` has an adapter today; `GitHub` is written against `gh` by the
 * `release-pr` command.
 */

import type { Language } from "../core/language.ts";
import type { Commit } from "../core/policy.ts";
import type { Result } from "../core/result.ts";
import type { Version } from "../core/version.ts";

/** Read-only access to the repository's tags, first-parent history, and file contents. */
export interface Git {
  /** The names of the tags beginning with `prefix`, in no particular order. */
  tags(prefix: string): Promise<readonly string[]>;

  /** The commit a ref points at (peeling annotated tags), or `null` when the ref does not exist. */
  resolve(ref: string): Promise<string | null>;

  /** A file's text at a commit, or `null` when the file does not exist there. */
  fileAt(ref: string, path: string): Promise<string | null>;

  /** The version a language declares at a commit; `DeclarationMissing` when it declares none. */
  declaredVersion(language: Language, ref: string): Promise<Result<Version>>;

  /**
   * The first-parent commits after `ref` up to `HEAD`, oldest first. First-parent only, because
   * `main` takes squash merges: a merge's own subject is the release-relevant one.
   */
  commitsAfter(ref: string): Promise<readonly Commit[]>;

  /**
   * The newest first-parent commit after `ref` whose declared version differs from its parent's —
   * the commit to release that language at. `null` when the declaration did not change in the
   * window.
   */
  declarationSha(language: Language, ref: string): Promise<string | null>;
}

/** One pull request, as much of it as the release flow reads back. */
export interface PullRequest {
  readonly number: number;
  readonly title: string;
}

/** What the release PR says; the same shape creates it and edits it. */
export interface PullRequestContent {
  readonly title: string;
  readonly body: string;
  /** The branch the release commit is pushed to. */
  readonly head: string;
  /** The branch it targets. */
  readonly base: string;
  /** The label every release PR carries. */
  readonly label: string;
}

/** The pull-request side of `gh`: exactly what the single release PR needs. */
export interface GitHub {
  /** The open pull request from `head`, or `null` when there is none. */
  openPullRequest(head: string): Promise<PullRequest | null>;

  /** Opens the release PR and returns it. */
  createPullRequest(content: PullRequestContent): Promise<PullRequest>;

  /** Rewrites an open release PR's title and body in place. */
  editPullRequest(number: number, content: PullRequestContent): Promise<void>;

  /** Closes the release PR, which an empty plan does. */
  closePullRequest(number: number): Promise<void>;
}

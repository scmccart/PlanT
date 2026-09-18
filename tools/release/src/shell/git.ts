/**
 * The `Git` port over the `git` CLI.
 *
 * Output is read with NUL separators throughout (`git log -z`, `git diff-tree -z`), because commit
 * bodies and paths are arbitrary text: a body may hold blank lines, `---`, or anything that a
 * newline-delimited format would turn into a second record. The one assumption left is that a
 * commit body contains no `\x1f` (ASCII unit separator), which separates the fields *within* one
 * NUL-terminated record.
 *
 * A `git` invocation that exits non-zero — or that cannot be spawned at all — is a process failure,
 * not a release failure: it throws {@linkcode ProcessFailure}, which the CLI surfaces verbatim and
 * fatally. The expected failures
 * this module can produce come from the core (`DeclarationMissing`, via the declaration readers).
 */

import { readDenoVersion, readDotnetVersion, readRustVersion } from "../core/declarations.ts";
import { type Language, LANGUAGE_INFO } from "../core/language.ts";
import type { Commit } from "../core/policy.ts";
import type { Result } from "../core/result.ts";
import { parseTitle } from "../core/title.ts";
import type { Version } from "../core/version.ts";
import type { Git } from "./ports.ts";

/**
 * The repository could not answer. Fatal, and surfaced verbatim: a `git` command that exited
 * non-zero, or a checkout that does not hold the history the tool must read.
 */
export class ProcessFailure extends Error {
  constructor(message: string) {
    super(message);
    this.name = "ProcessFailure";
  }

  /** A `git` invocation that exited non-zero. */
  static ofCommand(args: readonly string[], code: number, stderr: string): ProcessFailure {
    return new ProcessFailure(`git ${args.join(" ")} exited ${code}: ${stderr.trim()}`);
  }
}

/** Each language's declaration reader, keyed the way the rest of the tool keys everything. */
const READERS: Readonly<Record<Language, (text: string) => Result<Version>>> = {
  dotnet: readDotnetVersion,
  rust: readRustVersion,
  typescript: readDenoVersion,
};

/** Separates a record's fields inside one NUL-terminated `git log` record. */
const FIELD = "\x1f";

/**
 * A `BREAKING CHANGE:` / `BREAKING-CHANGE:` footer, anchored to the start of a line as
 * Conventional Commits requires of a footer token.
 *
 * Anchoring is the whole distinction from prose: `we considered a BREAKING CHANGE: but did not`
 * does not match, because the token is not where a footer's token can be. A line that *begins*
 * with the token counts wherever it sits in the body — the tool does not try to find where the
 * footer section starts, since a body has no reliable marker for it. That errs towards releasing a
 * breaking change that was only discussed, which is the safe direction: the alternative is
 * shipping a breaking change as a patch.
 */
export function breakingFooter(body: string): boolean {
  return /^(BREAKING CHANGE|BREAKING-CHANGE): /m.test(body);
}

/** The `Git` port, reading the repository rooted at `repository`. */
export function createGit(repository: string): Git {
  /**
   * Spawns `git` and waits for it. `.output()` *rejects* when the executable cannot be spawned at
   * all — there is no exit code in that case, so neither caller below could see it as a command
   * that failed. It becomes a {@linkcode ProcessFailure} here, which is the shell's fatal form, and
   * so is kept distinct from a command that ran and exited non-zero.
   */
  async function output(
    args: readonly string[],
    stderr: "piped" | "null",
  ): Promise<Deno.CommandOutput> {
    try {
      return await new Deno.Command("git", {
        args: ["-C", repository, ...args],
        stdout: "piped",
        stderr,
      }).output();
    } catch (error) {
      const reason = error instanceof Error ? error.message : String(error);
      throw new ProcessFailure(`could not run git ${args.join(" ")}: ${reason}`);
    }
  }

  /** Runs `git` and returns its stdout, or throws when it exits non-zero. */
  async function run(...args: string[]): Promise<string> {
    const { code, stdout, stderr } = await output(args, "piped");
    const decoder = new TextDecoder();
    if (code !== 0) {
      throw ProcessFailure.ofCommand(args, code, decoder.decode(stderr));
    }
    return decoder.decode(stdout);
  }

  /** Runs `git` where a non-zero exit is an answer — "no such ref", "no such path" — not a fault. */
  async function tryRun(...args: string[]): Promise<string | null> {
    const { code, stdout } = await output(args, "null");
    return code === 0 ? new TextDecoder().decode(stdout) : null;
  }

  /**
   * Refuses a shallow checkout. Every history question this port answers walks first-parent commits
   * and their parents; at a graft boundary `git` simply reports no parent, so a shallow clone would
   * silently name the boundary commit as the one that changed a declared version — the wrong commit
   * to tag. The workflow must check out with `fetch-depth: 0`.
   */
  async function requireFullHistory(): Promise<void> {
    const output = await run("rev-parse", "--is-shallow-repository");
    if (output.trim() === "true") {
      throw new ProcessFailure(
        "the repository is a shallow clone; the release tool needs full history (fetch-depth: 0)",
      );
    }
  }

  /** The files one commit changed against its first parent, or against the empty tree at a root. */
  async function filesOf(sha: string): Promise<readonly string[]> {
    // The two-tree form, because single-argument `diff-tree` prints nothing for a merge commit.
    const parent = await tryRun("rev-parse", "--verify", "--quiet", `${sha}^1`);
    const output = parent === null
      ? await run("diff-tree", "-r", "-z", "--no-commit-id", "--name-only", "--root", sha)
      : await run("diff-tree", "-r", "-z", "--name-only", parent.trim(), sha);
    return output.split("\0").filter((path) => path !== "");
  }

  /**
   * The declared version at a commit as a comparable token. A declaration that is absent, or
   * present but unparseable, is `null`, which differs from every version — so the commit that first
   * declares a version is found as the commit that changed it.
   */
  async function declaredToken(language: Language, ref: string): Promise<string | null> {
    const text = await fileAt(ref, LANGUAGE_INFO[language].declarationFile);
    if (text === null) {
      return null;
    }
    const version = READERS[language](text);
    return version.ok
      ? `${version.value.major}.${version.value.minor}.${version.value.patch}`
      : null;
  }

  async function fileAt(ref: string, path: string): Promise<string | null> {
    return await tryRun("cat-file", "blob", `${ref}:${path}`);
  }

  /** The first-parent shas of `ref..HEAD`, newest first, as `git log` orders them. */
  async function firstParentShas(ref: string): Promise<readonly string[]> {
    const output = await run("rev-list", "--first-parent", `${ref}..HEAD`);
    return output.split("\n").filter((line) => line !== "");
  }

  return {
    async tags(prefix: string): Promise<readonly string[]> {
      const output = await run("tag", "--list", `${prefix}*`);
      return output.split("\n").filter((line) => line !== "");
    },

    async resolve(ref: string): Promise<string | null> {
      const output = await tryRun("rev-list", "-n", "1", ref);
      const sha = output?.trim();
      return sha === undefined || sha === "" ? null : sha;
    },

    fileAt,

    async declaredVersion(language: Language, ref: string): Promise<Result<Version>> {
      const text = await fileAt(ref, LANGUAGE_INFO[language].declarationFile);
      // An absent file declares nothing, which is the same `DeclarationMissing` as an absent
      // element — and keeps the error's production in the core.
      return READERS[language](text ?? "");
    },

    async commitsAfter(ref: string): Promise<readonly Commit[]> {
      await requireFullHistory();
      const output = await run(
        "log",
        "--first-parent",
        "--reverse",
        "-z",
        `--format=%H${FIELD}%s${FIELD}%b`,
        `${ref}..HEAD`,
      );

      const commits: Commit[] = [];
      for (const record of output.split("\0")) {
        if (record === "") {
          continue;
        }
        const firstField = record.indexOf(FIELD);
        const secondField = record.indexOf(FIELD, firstField + 1);
        const sha = record.slice(0, firstField);
        const subject = record.slice(firstField + 1, secondField);
        const body = record.slice(secondField + 1);
        const title = parseTitle(subject);
        commits.push({
          sha,
          title: title.ok ? title.value : null,
          breakingFooter: breakingFooter(body),
          files: await filesOf(sha),
        });
      }
      return commits;
    },

    async declarationSha(language: Language, ref: string): Promise<string | null> {
      await requireFullHistory();
      // Newest first: the first differing pair found is the newest version change. The window is
      // bounded by the language's last release ref, at which the declaration held the released
      // version by construction.
      for (const sha of await firstParentShas(ref)) {
        const parent = await tryRun("rev-parse", "--verify", "--quiet", `${sha}^1`);
        const here = await declaredToken(language, sha);
        const before = parent === null ? null : await declaredToken(language, parent.trim());
        if (here !== before) {
          return sha;
        }
      }
      return null;
    },
  };
}

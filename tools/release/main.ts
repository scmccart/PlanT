/**
 * The release tool's command line. Each command is a thin shell over the pure core.
 *
 * An expected failure is a value all the way out: the command prints a GitHub `::error::`
 * annotation and returns a non-zero exit code. A `git` invocation that fails is a process failure,
 * which is fatal and surfaced verbatim; anything else that throws is a defect and keeps its stack.
 */

import { runCheckTitle } from "./src/shell/check_title.ts";
import { runDetect, runNotes, runPlan } from "./src/shell/commands.ts";
import { createGit, ProcessFailure } from "./src/shell/git.ts";
import type { Git } from "./src/shell/ports.ts";
import { createGitHub } from "./src/shell/github.ts";
import { runReleasePr } from "./src/shell/release_pr.ts";

const USAGE = [
  "usage: main.ts <command>",
  "  check-title                              check env PR_TITLE against the title grammar",
  "  plan                                     print the release plan; touches nothing",
  "  detect [--language L --version X.Y.Z]    print the pending tags as JSON",
  "  notes <language> <version>               print that version's changelog section",
  "  release-pr                               push the release branch and open or update the PR",
].join("\n");

/** The only form `detect` accepts beyond no arguments at all. */
const DETECT_USAGE = "usage: main.ts detect [--language <language> --version <version>]";

/**
 * Reads the `--language` and `--version` flags `detect`'s manual path takes, or `null` for anything
 * else. Nothing is ignored: a maintainer running the documented recovery procedure must not have an
 * abbreviated or misspelled flag quietly turn their re-publish into automatic detection, which
 * finds nothing pending (the tag already exists) and so does nothing at all.
 */
function detectOptions(args: readonly string[]): { language?: string; version?: string } | null {
  const options: { language?: string; version?: string } = {};
  for (let index = 0; index < args.length; index += 2) {
    const flag = args[index];
    const value = args[index + 1];
    if (flag !== "--language" && flag !== "--version") {
      return null;
    }
    if (value === undefined || value.startsWith("--")) {
      return null;
    }
    if (flag === "--language") {
      if (options.language !== undefined) {
        return null;
      }
      options.language = value;
    } else {
      if (options.version !== undefined) {
        return null;
      }
      options.version = value;
    }
  }
  return options;
}

/** Today as `YYYY-MM-DD`, in UTC: the date the changelog sections carry. */
function today(): string {
  return new Date().toISOString().slice(0, 10);
}

/** Dispatches one command and returns its exit code. */
export async function run(args: readonly string[]): Promise<number> {
  const [command, ...rest] = args;
  const git = (): Git => createGit(process.cwd());
  switch (command) {
    case "check-title":
      return runCheckTitle();
    case "plan":
      return await runPlan(git());
    case "detect": {
      const options = detectOptions(rest);
      if (options === null) {
        console.log(`::error::${DETECT_USAGE}`);
        return 2;
      }
      return await runDetect(git(), options);
    }
    case "notes": {
      const [language, version] = rest;
      if (language === undefined || version === undefined) {
        console.log(USAGE);
        return 2;
      }
      return await runNotes(git(), language, version);
    }
    case "release-pr": {
      // The only command that writes. Its token is the one secret the tool reads, and it is used
      // for nothing but the release branch's push and the release PR itself.
      const token = process.env.RELEASE_PR_TOKEN;
      const repository = process.cwd();
      return await runReleasePr(
        createGit(repository),
        createGitHub(token ?? "", process.env.GITHUB_REPOSITORY),
        { repository, token, date: today() },
      );
    }
    default:
      console.log(USAGE);
      return 2;
  }
}

if (import.meta.main) {
  try {
    process.exitCode = await run(process.argv.slice(2));
  } catch (error) {
    if (!(error instanceof ProcessFailure)) {
      throw error;
    }
    console.log(`::error::${error.message}`);
    process.exitCode = 1;
  }
}

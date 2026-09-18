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

const USAGE = [
  "usage: main.ts <command>",
  "  check-title                              check env PR_TITLE against the title grammar",
  "  plan                                     print the release plan; touches nothing",
  "  detect [--language L --version X.Y.Z]    print the pending tags as JSON",
  "  notes <language> <version>               print that version's changelog section",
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

/** Dispatches one command and returns its exit code. */
export async function run(args: readonly string[]): Promise<number> {
  const [command, ...rest] = args;
  const git = () => createGit(Deno.cwd());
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
    default:
      console.log(USAGE);
      return 2;
  }
}

if (import.meta.main) {
  try {
    Deno.exit(await run(Deno.args));
  } catch (error) {
    if (!(error instanceof ProcessFailure)) {
      throw error;
    }
    console.log(`::error::${error.message}`);
    Deno.exit(1);
  }
}

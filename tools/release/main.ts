/**
 * The release tool's command line. Each command is a thin shell over the pure core.
 */

import { runCheckTitle } from "./src/shell/check_title.ts";

/** Dispatches one command and returns its exit code. */
export function run(args: readonly string[]): number {
  const [command] = args;
  switch (command) {
    case "check-title":
      return runCheckTitle();
    default:
      console.log("usage: main.ts check-title");
      return 2;
  }
}

if (import.meta.main) {
  Deno.exit(run(Deno.args));
}

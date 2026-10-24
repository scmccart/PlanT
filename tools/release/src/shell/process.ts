/**
 * Spawning an external program, as the shell's one primitive: the program ran and answered with an
 * exit code, or it could not be spawned at all. Callers decide what each means.
 */

import { execFile } from "node:child_process";

/** Large enough that `git log` / `git show` output is never truncated (the Node default is 1 MiB). */
const MAX_BUFFER = 64 * 1024 * 1024;

/** Decodes as `TextDecoder` does: UTF-8, with a leading byte-order mark dropped, as before. */
const DECODER = new TextDecoder();

/** A program that ran to completion: its exit code and its decoded output. */
export type Exited = { readonly spawned: true; code: number; stdout: string; stderr: string };

/** A program that could not be spawned at all (for instance, not on `PATH`): there is no exit code. */
export type NotSpawned = { readonly spawned: false; reason: string };

/**
 * Runs `file` with `args` and waits for it. The environment is `env` added to the inherited one, as
 * the process API this replaces did. Output is UTF-8 text; a non-zero exit is a value, not a throw.
 */
export async function spawnAndWait(
  file: string,
  args: readonly string[],
  options: { cwd?: string; env?: Readonly<Record<string, string>> } = {},
): Promise<Exited | NotSpawned> {
  return await new Promise((resolve) => {
    execFile(
      file,
      [...args],
      {
        cwd: options.cwd,
        env: { ...process.env, ...options.env },
        encoding: "buffer",
        maxBuffer: MAX_BUFFER,
      },
      (error, stdout, stderr) => {
        if (error === null) {
          resolve({
            spawned: true,
            code: 0,
            stdout: DECODER.decode(stdout),
            stderr: DECODER.decode(stderr),
          });
          return;
        }
        const failure = error as NodeJS.ErrnoException & { code?: number | string };
        if (typeof failure.code === "number") {
          resolve({
            spawned: true,
            code: failure.code,
            stdout: DECODER.decode(stdout),
            stderr: DECODER.decode(stderr),
          });
          return;
        }
        // A string `code` (ENOENT, EACCES, ...) is a spawn failure; so is a signal kill (code null).
        resolve({ spawned: false, reason: failure.message });
      },
    );
  });
}

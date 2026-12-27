/**
 * The solve-rate tool: generates and checks the reference answers of the worlds under
 * `fixtures/solve-rate/`, and generates their baselines (openspec change `solve-rate-yardstick`,
 * design decisions 4 and 8).
 *
 * - `reference` regenerates every world's `<problem>.<model>.reference.json`. A world that breaks
 *   a pool rule or a world rule gets no file.
 * - `check` regenerates in memory and fails on a recorded reference that differs, is missing, or
 *   has no world, and on any broken rule of the fixture. It writes nothing.
 * - `baseline` plans every measured goal with the TypeScript port under `bounds.json`, once for
 *   each configuration in `configurations.json`, and rewrites every world's
 *   `<problem>.<model>.baseline.json`. It is the one command that plans.
 *
 * Usage, from the repository root on the Node pinned in `typescript/.nvmrc`:
 *
 * ```text
 * node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
 *   --allow-fs-read=fixtures/solve-rate/ tools/solve-rate/main.ts check [fixture]
 * node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
 *   --allow-fs-read=fixtures/solve-rate/ --allow-fs-write=fixtures/solve-rate/ \
 *   tools/solve-rate/main.ts reference [fixture]
 * node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
 *   --allow-fs-read=fixtures/solve-rate/ --allow-fs-write=fixtures/solve-rate/ \
 *   tools/solve-rate/main.ts baseline [fixture]
 * ```
 *
 * `fixture` is the fixture folder (default `fixtures/solve-rate`). Exit codes: 0 when no rule is
 * broken, 1 when one is, 2 on a usage error, which includes a fixture folder that cannot be read.
 *
 * This file is the shell: it reads the folder into a value, hands it to the pure functions in
 * `src/`, and writes and prints what they return.
 *
 * @module
 */

import { readdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { baselineFixture } from "./src/baseline.ts";
import { checkFixture, type FixtureSnapshot, regenerate, type TypeFolder } from "./src/fixture.ts";
import { describe, type Violation, worldPath } from "./src/violation.ts";

/** The fixture folder, from the repository root. */
export const DEFAULT_FIXTURE = "fixtures/solve-rate";

/** Everything the tool does to the world outside it. Tests pass their own. */
export interface Io {
  /** Reads the fixture folder at `root` into a value, or `undefined` when it cannot be read. */
  readFixture(root: string): FixtureSnapshot | undefined;
  /** Writes `bytes` to the file at `path`, replacing it. */
  writeFile(path: string, bytes: Uint8Array): void;
  /** Prints one line. */
  out(line: string): void;
}

/** Reads the fixture folder at `root`: its files, and each of its folders one level deep. */
export function readFixture(root: string): FixtureSnapshot | undefined {
  try {
    const top = readdirSync(root, { withFileTypes: true });
    const folders: TypeFolder[] = top
      .filter((entry) => entry.isDirectory())
      .map((entry) => {
        const inside = readdirSync(join(root, entry.name), { withFileTypes: true });
        return {
          name: entry.name,
          files: inside
            .filter((file) => !file.isDirectory())
            .map((file) => ({
              name: file.name,
              bytes: readFileSync(join(root, entry.name, file.name)),
            })),
          folders: inside.filter((file) => file.isDirectory()).map((file) => file.name),
        };
      });
    const files = top
      .filter((entry) => !entry.isDirectory())
      .map((entry) => ({ name: entry.name, bytes: readFileSync(join(root, entry.name)) }));
    return { files, folders };
  } catch {
    return undefined;
  }
}

/** The real file system and standard output. */
export const NODE_IO: Io = {
  readFixture,
  writeFile: (path: string, bytes: Uint8Array): void => writeFileSync(path, bytes),
  out: (line: string): void => console.log(line),
};

/** One command: what it does with the fixture at `root`, and the exit code. */
type Command = (root: string, snapshot: FixtureSnapshot, io: Io) => number;

function plural(count: number, noun: string): string {
  return `${count} ${noun}${count === 1 ? "" : "s"}`;
}

function report(violations: readonly Violation[], io: Io): void {
  for (const violation of violations) io.out(describe(violation));
}

function check(_root: string, snapshot: FixtureSnapshot, io: Io): number {
  const { worlds, violations } = checkFixture(snapshot);
  report(violations, io);
  io.out(`checked ${plural(worlds, "world")}: ${plural(violations.length, "broken rule")}`);
  return violations.length === 0 ? 0 : 1;
}

function reference(root: string, snapshot: FixtureSnapshot, io: Io): number {
  const { worlds, writes, unchanged, violations } = regenerate(snapshot);
  for (const write of writes) {
    io.writeFile(join(root, ...write.path.split("/")), write.bytes);
    io.out(`wrote ${write.path}`);
  }
  report(violations, io);
  io.out(
    `${plural(worlds, "world")}: wrote ${plural(writes.length, "reference file")}, ` +
      `${unchanged} unchanged, ${plural(violations.length, "broken rule")}`,
  );
  return violations.length === 0 ? 0 : 1;
}

function baseline(root: string, snapshot: FixtureSnapshot, io: Io): number {
  const { worlds, runs, writes, unchanged, violations } = baselineFixture(snapshot);
  for (const run of runs) {
    io.out(
      `${worldPath(run.world)} [${run.configuration}]: solved ${run.solved} of ${run.planned} planned goals`,
    );
  }
  for (const write of writes) {
    io.writeFile(join(root, ...write.path.split("/")), write.bytes);
    io.out(`wrote ${write.path}`);
  }
  report(violations, io);
  io.out(
    `${plural(worlds, "world")}: wrote ${plural(writes.length, "baseline file")}, ` +
      `${unchanged} unchanged, ${plural(violations.length, "broken rule")}`,
  );
  return violations.length === 0 ? 0 : 1;
}

/** The commands by name. `baseline` is the one command that plans. */
const COMMANDS: ReadonlyMap<string, Command> = new Map([
  ["reference", reference],
  ["check", check],
  ["baseline", baseline],
]);

const USAGE = `usage: main.ts <${[...COMMANDS.keys()].join("|")}> [fixture]  (default fixture: ${DEFAULT_FIXTURE})`;

/**
 * Runs the tool over `args` (the command, then an optional fixture folder) and returns the exit
 * code: 0 when no rule is broken, 1 when one is, 2 on a usage error.
 */
export function run(args: readonly string[], io: Io = NODE_IO): number {
  const [name, root = DEFAULT_FIXTURE, ...extra] = args;
  const command = name === undefined ? undefined : COMMANDS.get(name);
  if (command === undefined || extra.length > 0 || root.startsWith("-")) {
    io.out(USAGE);
    return 2;
  }
  const snapshot = io.readFixture(root);
  if (snapshot === undefined) {
    io.out(`error: cannot read the fixture folder '${root}'`);
    io.out(USAGE);
    return 2;
  }
  return command(root, snapshot, io);
}

if (import.meta.main) {
  process.exitCode = run(process.argv.slice(2));
}

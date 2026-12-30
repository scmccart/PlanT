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
 *   `<problem>.<model>.baseline.json`.
 * - `strategies` tries every measured goal of every plain world with each host strategy and
 *   rewrites every `<problem>.plain.strategies.json`.
 * - `guide` rewrites the generated tables of the modelling guide from the recorded files.
 * - `check-guide` measures the host strategies again and fails when a recorded result, the guide,
 *   or the agent plugin's modelling reference is out of date or breaks a rule. It writes nothing.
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
 * `strategies` takes the grants of `baseline`. `guide` and `check-guide` also read the two
 * documents, and `guide` writes the first; the tool's `CLAUDE.md` has the commands.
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
import { guideData, type RenderedGuide, referenceFaults, renderGuide } from "./src/guide.ts";
import { measureStrategies, staleStrategies } from "./src/strategies.ts";
import { describe, type Violation, worldPath } from "./src/violation.ts";

/** The fixture folder, from the repository root. */
export const DEFAULT_FIXTURE = "fixtures/solve-rate";
/** The modelling guide, from the repository root. */
export const DEFAULT_GUIDE = "docs/guide/modelling.md";
/** The agent plugin's modelling reference, from the repository root. */
export const DEFAULT_MODELLING_REFERENCE =
  "plugins/src/plugins/planter/skills/planter-language/references/modeling.md";

/** Everything the tool does to the world outside it. Tests pass their own. */
export interface Io {
  /** Reads the fixture folder at `root` into a value, or `undefined` when it cannot be read. */
  readFixture(root: string): FixtureSnapshot | undefined;
  /** Reads the text file at `path`, or gives `undefined` when it cannot be read. */
  readText(path: string): string | undefined;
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
  readText: (path: string): string | undefined => {
    try {
      return readFileSync(path, "utf8");
    } catch {
      return undefined;
    }
  },
  writeFile: (path: string, bytes: Uint8Array): void => writeFileSync(path, bytes),
  out: (line: string): void => console.log(line),
};

/** The paths of the two documents the guide commands read. */
interface Documents {
  /** The modelling guide. */
  readonly guide: string;
  /** The agent plugin's modelling reference. */
  readonly reference: string;
}

/** One command: what it does with the fixture at `root`, and the exit code. */
type Command = (root: string, snapshot: FixtureSnapshot, io: Io, documents: Documents) => number;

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
      `${worldPath(run.world)} [${run.configuration}]: ` +
        (run.refused
          ? "refused the world"
          : `solved ${run.solved} of ${run.planned} planned goals`),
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

function strategies(root: string, snapshot: FixtureSnapshot, io: Io): number {
  const { worlds, runs, writes, unchanged, violations } = measureStrategies(snapshot);
  for (const run of runs) {
    io.out(
      `${worldPath(run.world)} [${run.strategy}]: ` +
        (run.refused
          ? "refused the world"
          : `solved ${run.solved} of ${run.planned} planned goals`),
    );
  }
  for (const write of writes) {
    io.writeFile(join(root, ...write.path.split("/")), write.bytes);
    io.out(`wrote ${write.path}`);
  }
  report(violations, io);
  io.out(
    `${plural(worlds, "world")}: wrote ${plural(writes.length, "strategies file")}, ` +
      `${unchanged} unchanged, ${plural(violations.length, "broken rule")}`,
  );
  return violations.length === 0 ? 0 : 1;
}

function finish(faults: readonly string[], io: Io): number {
  for (const fault of faults) io.out(fault);
  io.out(`${plural(faults.length, "broken rule")}`);
  return faults.length === 0 ? 0 : 1;
}

/** The guide's text and what it is written from, or a fault when either cannot be read. */
function loadGuide(
  snapshot: FixtureSnapshot,
  path: string,
  io: Io,
): { readonly text: string; readonly rendered: RenderedGuide } | { readonly faults: string[] } {
  const text = io.readText(path);
  if (text === undefined) return { faults: [`${path}: the file cannot be read`] };
  const { data, faults } = guideData(snapshot);
  if (data === undefined || faults.length > 0) return { faults: [...faults] };
  return { text, rendered: renderGuide(path, text, data) };
}

function guide(_root: string, snapshot: FixtureSnapshot, io: Io, documents: Documents): number {
  const loaded = loadGuide(snapshot, documents.guide, io);
  if ("faults" in loaded) return finish(loaded.faults, io);
  if (loaded.rendered.text !== loaded.text) {
    io.writeFile(documents.guide, new TextEncoder().encode(loaded.rendered.text));
    io.out(`wrote ${documents.guide}`);
  }
  return finish(loaded.rendered.faults, io);
}

function checkGuide(
  _root: string,
  snapshot: FixtureSnapshot,
  io: Io,
  documents: Documents,
): number {
  const measured = measureStrategies(snapshot);
  const faults = [
    ...measured.violations.map(describe),
    ...staleStrategies(snapshot, measured.writes).map((fault) => `${fault} (run 'strategies')`),
  ];
  const loaded = loadGuide(snapshot, documents.guide, io);
  if ("faults" in loaded) return finish([...new Set([...faults, ...loaded.faults])], io);
  const { text, rendered } = loaded;
  if (rendered.text !== text) {
    faults.push(`${documents.guide}: a generated table is out of date (run 'guide')`);
  }
  faults.push(...rendered.faults);
  const modelling = io.readText(documents.reference);
  if (modelling === undefined) faults.push(`${documents.reference}: the file cannot be read`);
  else faults.push(...referenceFaults(documents.reference, modelling, rendered.helping));
  return finish(faults, io);
}

/** The commands by name. `baseline`, `strategies`, and `check-guide` plan. */
const COMMANDS: ReadonlyMap<string, Command> = new Map([
  ["reference", reference],
  ["check", check],
  ["baseline", baseline],
  ["strategies", strategies],
  ["guide", guide],
  ["check-guide", checkGuide],
]);

/** The commands that also take the paths of the guide and the plugin's modelling reference. */
const TAKES_DOCUMENTS: ReadonlySet<string> = new Set(["guide", "check-guide"]);

const USAGE =
  `usage: main.ts <${[...COMMANDS.keys()].join("|")}> [fixture]  (default fixture: ${DEFAULT_FIXTURE}; ` +
  "guide and check-guide also take [guide] [modelling reference])";

/**
 * Runs the tool over `args` (the command, an optional fixture folder, and for the guide commands
 * the optional paths of the two documents) and returns the exit code: 0 when no rule is broken,
 * 1 when one is, 2 on a usage error.
 */
export function run(args: readonly string[], io: Io = NODE_IO): number {
  const [name = "", root = DEFAULT_FIXTURE, ...paths] = args;
  const command = COMMANDS.get(name);
  const allowed = TAKES_DOCUMENTS.has(name) ? 2 : 0;
  if (command === undefined || paths.length > allowed || root.startsWith("-")) {
    io.out(USAGE);
    return 2;
  }
  const snapshot = io.readFixture(root);
  if (snapshot === undefined) {
    io.out(`error: cannot read the fixture folder '${root}'`);
    io.out(USAGE);
    return 2;
  }
  const [guidePath = DEFAULT_GUIDE, referencePath = DEFAULT_MODELLING_REFERENCE] = paths;
  return command(root, snapshot, io, { guide: guidePath, reference: referencePath });
}

if (import.meta.main) {
  process.exitCode = run(process.argv.slice(2));
}

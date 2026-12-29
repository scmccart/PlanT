/**
 * The solve-rate fixture as a value, and the two things done with it: regenerating every world's
 * reference file and checking that the recorded ones are current (openspec change
 * `solve-rate-yardstick`, design decisions 1, 4, 10, and 13).
 *
 * Everything here is a pure function of a {@link FixtureSnapshot}. Reading the folder into a
 * snapshot and writing the files back belong to the shell in `main.ts`.
 *
 * @module
 */

import { unification } from "../../../typescript/src/mod.ts";
import { type Reference, referenceOf, serializeReference } from "./reference.ts";
import { inWorld, type Violation, type WorldFault, type WorldId, worldName } from "./violation.ts";
import { MAX_REACHABLE_STATES, World } from "./world.ts";

/** One file of the fixture: its name within its folder and its bytes. */
export interface FixtureFile {
  /** The file's name, without a folder. */
  readonly name: string;
  /** The file's content, byte for byte. */
  readonly bytes: Uint8Array;
}

/** One folder at the top of the fixture: a type and what is in it. */
export interface TypeFolder {
  /** The folder's name: the type. */
  readonly name: string;
  /** The files directly in the folder. */
  readonly files: readonly FixtureFile[];
  /** The names of the folders directly in the folder; a type folder should hold none. */
  readonly folders: readonly string[];
}

/** What the fixture folder holds, read once. */
export interface FixtureSnapshot {
  /** The files at the top of the fixture folder. */
  readonly files: readonly FixtureFile[];
  /** The folders at the top of the fixture folder, one for each type. */
  readonly folders: readonly TypeFolder[];
}

/** A file to write, at a path inside the fixture folder with `/` between its parts. */
export interface FileWrite {
  /** The path, relative to the fixture folder. */
  readonly path: string;
  /** The bytes to write. */
  readonly bytes: Uint8Array;
}

/** One world of the fixture, as far as the rules let it be judged. */
export interface WorldEntry {
  /** The world's type, problem, and model. */
  readonly id: WorldId;
  /** The world, when its text loads and keeps the pool rules and world rules 1 and 2. */
  readonly world: World | undefined;
  /** The regenerated reference, when the world also keeps world rules 3 and 4. */
  readonly reference: Reference | undefined;
}

/** Every world of a fixture and every rule broken that does not concern a recorded reference. */
export interface Analysis {
  /** The worlds, by type and then by name. */
  readonly worlds: readonly WorldEntry[];
  /** The broken rules, layout first, then world by world, then problem by problem. */
  readonly violations: readonly Violation[];
}

/** What `check` found. */
export interface CheckReport {
  /** How many worlds the fixture holds. */
  readonly worlds: number;
  /** Every broken rule; the check passes when there is none. */
  readonly violations: readonly Violation[];
}

/** What `reference` is to write, and what writing cannot put right. */
export interface Regeneration {
  /** How many worlds the fixture holds. */
  readonly worlds: number;
  /** The reference files whose recorded bytes are missing or differ. */
  readonly writes: readonly FileWrite[];
  /** How many recorded reference files are already current. */
  readonly unchanged: number;
  /** Every broken rule that remains once the files are written. */
  readonly violations: readonly Violation[];
}

/** The fixture's document, which lists the types. */
export const README = "README.md";

/** The files the fixture holds at its top, beside the type folders. */
const OWN_FILES: ReadonlySet<string> = new Set([README, "bounds.json", "configurations.json"]);

const WORDS = "[a-z0-9]+(?:-[a-z0-9]+)*";
const WORLD_FILE = new RegExp(`^(${WORDS})\\.(${WORDS})\\.plant$`);
const REFERENCE_SUFFIX = ".reference.json";
/** The suffix of a world's baseline file. */
export const BASELINE_SUFFIX = ".baseline.json";
/** The suffix of a file of host-strategy results, which a world of {@link REPORTED_MODELS} has. */
export const STRATEGIES_SUFFIX = ".strategies.json";
/** The model every problem has: the problem written the direct way. */
export const PLAIN = "plain";
/** The model that is the plain one with limits stated, and differs from it in nothing else. */
export const WITH_LIMITS = "with-limits";
/** The model that lists every value a number can take as facts, where the plain one computes. */
export const LEVELS_AS_FACTS = "levels-as-facts";
/** The models whose figures under every configuration are recorded for the modelling guide. */
export const REPORTED_MODELS: readonly string[] = [PLAIN, WITH_LIMITS, LEVELS_AS_FACTS];

const encoder = new TextEncoder();
const decoder = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });

/** A fixture file holding `text` as UTF-8, for building a snapshot from values. */
export function textFile(name: string, text: string): FixtureFile {
  return { name, bytes: encoder.encode(text) };
}

function decode(bytes: Uint8Array): string | undefined {
  try {
    return decoder.decode(bytes);
  } catch {
    return undefined;
  }
}

/** Orders names as strings by code unit. */
function byName(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/** Whether two byte strings are equal. */
export function sameBytes(a: Uint8Array, b: Uint8Array): boolean {
  return a.length === b.length && a.every((byte, position) => byte === b[position]);
}

/** The world a `.plant` file name gives, or `undefined` when the name is malformed. */
export function worldOfFile(type: string, fileName: string): WorldId | undefined {
  const match = WORLD_FILE.exec(fileName);
  if (match === null) return undefined;
  return { type, problem: match[1], model: match[2] };
}

const TABLE_ROW = /^\s*\|/;
const SEPARATOR_ROW = /^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$/;
const TYPE_CELL = /^`([^`]+)`$/;

/**
 * The type folder names the README lists, in order. Its `## Types` section holds one Markdown
 * table with a folder name in backticks in the first column of each row. The header row and the
 * separator row are skipped. Fails with a sentence saying what is wrong with the section.
 */
export function listedTypes(readme: string): unification.Result<string[], string> {
  const lines = readme.split("\n").map((line) => line.replace(/\r$/, ""));
  const heading = lines.findIndex((line) => /^##\s+Types\s*$/.test(line));
  if (heading < 0) return unification.err("README.md has no '## Types' section");
  const rest = lines.slice(heading + 1);
  const end = rest.findIndex((line) => /^#{1,2}\s/.test(line));
  const section = end < 0 ? rest : rest.slice(0, end);

  const first = section.findIndex((line) => TABLE_ROW.test(line));
  if (first < 0) return unification.err("the '## Types' section of README.md has no table");
  const after = section.slice(first).findIndex((line) => !TABLE_ROW.test(line));
  const table = after < 0 ? section.slice(first) : section.slice(first, first + after);
  if (after >= 0 && section.slice(first + after).some((line) => TABLE_ROW.test(line))) {
    return unification.err("the '## Types' section of README.md holds more than one table");
  }
  if (table.length < 2 || !SEPARATOR_ROW.test(table[1])) {
    return unification.err(
      "the table in the '## Types' section of README.md has no header and separator rows",
    );
  }

  const types: string[] = [];
  for (const row of table.slice(2)) {
    const cell = row.trim().replace(/^\|/, "").split("|")[0].trim();
    const name = TYPE_CELL.exec(cell)?.[1];
    if (name === undefined) {
      return unification.err(
        `a row of the table in the '## Types' section of README.md does not start with a folder name in backticks: '${row.trim()}'`,
      );
    }
    if (types.includes(name)) {
      return unification.err(
        `the table in the '## Types' section of README.md lists '${name}' twice`,
      );
    }
    types.push(name);
  }
  return unification.ok(types);
}

function judgeWorld(
  id: WorldId,
  bytes: Uint8Array,
  limit: number,
): { readonly entry: WorldEntry; readonly faults: readonly WorldFault[] } {
  const text = decode(bytes);
  if (text === undefined) {
    return {
      entry: { id, world: undefined, reference: undefined },
      faults: [{ rule: "worldDoesNotLoad", errors: ["the file is not UTF-8 text"] }],
    };
  }
  const world = World.load(text);
  if (!world.ok)
    return { entry: { id, world: undefined, reference: undefined }, faults: world.error };
  const reference = referenceOf(worldName(id), world.value, limit);
  if (!reference.ok) {
    return { entry: { id, world: world.value, reference: undefined }, faults: [reference.error] };
  }
  return { entry: { id, world: world.value, reference: reference.value }, faults: [] };
}

/** The models of one problem, `plain` first and the rest by name. */
function modelOrder(a: WorldEntry, b: WorldEntry): number {
  if (a.id.model === b.id.model) return 0;
  if (a.id.model === PLAIN) return -1;
  if (b.id.model === PLAIN) return 1;
  return byName(a.id.model, b.id.model);
}

/** The rules of design decision 13 for the models of one problem. */
function problemViolations(
  type: string,
  problem: string,
  entries: readonly WorldEntry[],
): Violation[] {
  const violations: Violation[] = [];
  const models = [...entries].sort(modelOrder);
  if (!models.some((entry) => entry.id.model === PLAIN)) {
    violations.push({
      rule: "noPlainModel",
      type,
      problem,
      models: models.map((entry) => entry.id.model),
    });
  }

  // Rule 1: a pool goal name carries the identical condition in every model that has it.
  const pools = models.flatMap((entry) =>
    entry.world === undefined ? [] : [{ model: entry.id.model, pool: entry.world.pool }],
  );
  const firstUse = new Map<string, { model: string; condition: unification.Fact }>();
  for (const { model, pool } of pools) {
    for (const goal of pool) {
      const earlier = firstUse.get(goal.name);
      if (earlier === undefined) {
        firstUse.set(goal.name, { model, condition: goal.condition });
      } else if (!earlier.condition.equals(goal.condition)) {
        violations.push({
          rule: "poolGoalConditionsDiffer",
          type,
          problem,
          goal: goal.name,
          models: [earlier.model, model],
          conditions: [String(earlier.condition), String(goal.condition)],
        });
      }
    }
  }

  // Rule 2: a shared goal is a measured goal whose pool names every model of the problem has.
  const shared = new Set(
    [...firstUse.keys()].filter((name) =>
      pools.every(({ pool }) => pool.some((goal) => goal.name === name)),
    ),
  );

  // Rule 3: on every shared goal the models' answers agree in kind. Least costs may differ.
  const judged = models.flatMap((entry) =>
    entry.reference === undefined ? [] : [{ model: entry.id.model, reference: entry.reference }],
  );
  const [base, ...others] = judged;
  if (base === undefined) return violations;
  // Two models may write the pool in different orders, so a goal is looked up by its set of names.
  const setKey = (goal: readonly string[]): string => JSON.stringify([...goal].sort(byName));
  for (const other of others) {
    const answers = new Map(
      other.reference.goals.map((entry) => [setKey(entry.goal), entry.answer]),
    );
    for (const entry of base.reference.goals) {
      if (!entry.goal.every((name) => shared.has(name))) continue;
      const theirs = answers.get(setKey(entry.goal));
      if (theirs === undefined || theirs === entry.answer) continue;
      violations.push({
        rule: "sharedGoalAnswersDiffer",
        type,
        problem,
        goal: entry.goal,
        models: [base.model, other.model],
        answers: [entry.answer, theirs],
      });
    }
  }
  return violations;
}

/**
 * Judges every world of `snapshot` and applies every rule but the comparison with the recorded
 * references: the layout, the README's table of types, the pool rules, the four world rules, and
 * the rules for the models of one problem. A world with more than `limit` reachable states breaks
 * world rule 3.
 */
export function analyse(snapshot: FixtureSnapshot, limit: number = MAX_REACHABLE_STATES): Analysis {
  const violations: Violation[] = [];
  const worlds: WorldEntry[] = [];

  const readme = snapshot.files.find((file) => file.name === README);
  const readmeText = readme === undefined ? undefined : decode(readme.bytes);
  const listed =
    readmeText === undefined
      ? unification.err(
          readme === undefined ? "README.md is missing" : "README.md is not UTF-8 text",
        )
      : listedTypes(readmeText);
  if (!listed.ok) violations.push({ rule: "typesTableUnreadable", detail: listed.error });

  for (const name of snapshot.files.map((file) => file.name).sort(byName)) {
    if (!OWN_FILES.has(name)) violations.push({ rule: "strayFile", path: name });
  }

  const folders = [...snapshot.folders].sort((a, b) => byName(a.name, b.name));
  for (const folder of folders) {
    const type = folder.name;
    if (listed.ok && !listed.value.includes(type)) violations.push({ rule: "unlistedType", type });

    const files = [...folder.files].sort((a, b) => byName(a.name, b.name));
    const found = files.flatMap((file) => {
      const id = worldOfFile(type, file.name);
      return id === undefined ? [] : [{ id, bytes: file.bytes }];
    });
    const names = new Set(found.map(({ id }) => worldName(id)));

    for (const file of files) {
      const path = `${type}/${file.name}`;
      if (file.name.endsWith(".plant")) {
        if (worldOfFile(type, file.name) === undefined) {
          violations.push({ rule: "malformedWorldName", path });
        }
      } else if (file.name.endsWith(REFERENCE_SUFFIX)) {
        if (!names.has(file.name.slice(0, -REFERENCE_SUFFIX.length))) {
          violations.push({ rule: "orphanReference", path });
        }
      } else {
        const baselineOf = file.name.endsWith(BASELINE_SUFFIX)
          ? file.name.slice(0, -BASELINE_SUFFIX.length)
          : undefined;
        // Only these models are measured for the guide, so no other world has a result file.
        const strategiesOf = REPORTED_MODELS.some((model) =>
          file.name.endsWith(`.${model}${STRATEGIES_SUFFIX}`),
        )
          ? file.name.slice(0, -STRATEGIES_SUFFIX.length)
          : undefined;
        if (!names.has(baselineOf ?? strategiesOf ?? "")) {
          violations.push({ rule: "strayFile", path });
        }
      }
    }
    for (const name of [...folder.folders].sort(byName)) {
      violations.push({ rule: "strayFile", path: `${type}/${name}/` });
    }

    const judged = found
      .map(({ id, bytes }) => judgeWorld(id, bytes, limit))
      .sort((a, b) => byName(worldName(a.entry.id), worldName(b.entry.id)));
    for (const { entry, faults } of judged) {
      worlds.push(entry);
      for (const fault of faults) violations.push(inWorld(entry.id, fault));
    }
  }

  if (listed.ok) {
    for (const type of listed.value) {
      if (!worlds.some((entry) => entry.id.type === type)) {
        violations.push({ rule: "typeWithoutProblem", type });
      }
    }
  }

  const problems = new Map<string, WorldEntry[]>();
  for (const entry of worlds) {
    const key = JSON.stringify([entry.id.type, entry.id.problem]);
    problems.set(key, [...(problems.get(key) ?? []), entry]);
  }
  const ordered = [...problems.values()].sort(
    ([a], [b]) => byName(a.id.type, b.id.type) || byName(a.id.problem, b.id.problem),
  );
  for (const entries of ordered) {
    const { type, problem } = entries[0].id;
    violations.push(...problemViolations(type, problem, entries));
  }

  return { worlds, violations };
}

function referencePath(id: WorldId): string {
  return `${id.type}/${worldName(id)}${REFERENCE_SUFFIX}`;
}

/** Each world's regenerated reference bytes beside its recorded ones, for the worlds that have a reference. */
function compare(
  snapshot: FixtureSnapshot,
  analysis: Analysis,
): { id: WorldId; expected: Uint8Array; recorded: Uint8Array | undefined }[] {
  return analysis.worlds.flatMap((entry) => {
    if (entry.reference === undefined) return [];
    const name = `${worldName(entry.id)}${REFERENCE_SUFFIX}`;
    const recorded = snapshot.folders
      .find((folder) => folder.name === entry.id.type)
      ?.files.find((file) => file.name === name)?.bytes;
    return [
      { id: entry.id, expected: encoder.encode(serializeReference(entry.reference)), recorded },
    ];
  });
}

/**
 * The `check` command as a function: regenerates every reference in memory and reports every
 * broken rule, among them a recorded reference that differs from the regenerated one, a world
 * with no recorded reference, and a recorded reference with no world. It writes nothing.
 */
export function checkFixture(
  snapshot: FixtureSnapshot,
  limit: number = MAX_REACHABLE_STATES,
): CheckReport {
  const analysis = analyse(snapshot, limit);
  const violations: Violation[] = [...analysis.violations];
  for (const { id, expected, recorded } of compare(snapshot, analysis)) {
    if (recorded === undefined) violations.push({ rule: "missingReference", world: id });
    else if (!sameBytes(recorded, expected)) violations.push({ rule: "staleReference", world: id });
  }
  return { worlds: analysis.worlds.length, violations };
}

/**
 * The `reference` command as a function: the reference files to write, one for each world that
 * keeps every rule of its own and whose recorded file is missing or differs. A world that breaks
 * a pool rule or a world rule gets no file. The violations are the rules still broken after the
 * writes, so a recorded reference with no world is among them and a stale one is not.
 */
export function regenerate(
  snapshot: FixtureSnapshot,
  limit: number = MAX_REACHABLE_STATES,
): Regeneration {
  const analysis = analyse(snapshot, limit);
  const writes: FileWrite[] = [];
  let unchanged = 0;
  for (const { id, expected, recorded } of compare(snapshot, analysis)) {
    if (recorded !== undefined && sameBytes(recorded, expected)) unchanged += 1;
    else writes.push({ path: referencePath(id), bytes: expected });
  }
  return { worlds: analysis.worlds.length, writes, unchanged, violations: analysis.violations };
}

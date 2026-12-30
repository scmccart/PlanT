// The solve-rate fixture as a value: reading a snapshot of `fixtures/solve-rate/` into the things a
// run measures, and naming every file that is missing or malformed. It follows
// `fixtures/solve-rate/README.md`. Everything here is a pure function of a `FixtureSnapshot`;
// reading the folder is the shell's job (`shell.ts`).
//
// It does not repeat the three world rules or the rules for the models of one problem, which the
// tool's `check` enforces in continuous integration.

import { load } from "../../../src/language/mod.ts";
import { ComputedFact, type PlanningStrategyName } from "../../../src/planner/mod.ts";
import { type Fact, isVariable } from "../../../src/unification/mod.ts";
import { type Json, parseJson } from "../../corpus/model.ts";

/** One file of the fixture: its name within its folder and its bytes. */
export interface FixtureFile {
  readonly name: string;
  readonly bytes: Uint8Array;
}

/** One folder at the top of the fixture: a type and what is in it. */
export interface TypeFolder {
  readonly name: string;
  readonly files: ReadonlyArray<FixtureFile>;
  /** The names of the folders directly in it; a type folder should hold none. */
  readonly folders: ReadonlyArray<string>;
}

/** What the fixture folder holds, read once. */
export interface FixtureSnapshot {
  readonly files: ReadonlyArray<FixtureFile>;
  readonly folders: ReadonlyArray<TypeFolder>;
}

/** The two limits every planning call runs under. */
export interface Bounds {
  readonly maxIterations: number;
  readonly maxNodesCreated: number;
}

/** The planner options a configuration may set in this port. */
export interface ConfigurationOptions {
  readonly strategy?: PlanningStrategyName;
  readonly maxPlanLength?: number;
  readonly branchOverTiedConditions?: boolean;
}

/** One way of calling the planner. */
export interface Configuration {
  readonly name: string;
  readonly options: ConfigurationOptions;
}

/** A measured goal: one to three pool names, in pool order. */
export type GoalNames = ReadonlyArray<string>;

/** One entry of a reference file. */
export type ReferenceGoal =
  | { readonly goal: GoalNames; readonly answer: "solvable"; readonly leastCost: number }
  | { readonly goal: GoalNames; readonly answer: "impossible" | "holdsAtStart" };

/** A world with its reference and, when it has a sound one, its baseline. */
export interface WorldCase {
  /** `<problem>.<model>`. */
  readonly world: string;
  readonly type: string;
  readonly problem: string;
  readonly model: string;
  /** The world's Planter language text. */
  readonly text: string;
  /** Whether an operator holds a comparison or a sum, so that a strategy may refuse the world. */
  readonly usesNumbers: boolean;
  /** One entry for each measured goal, in goal order. */
  readonly goals: ReadonlyArray<ReferenceGoal>;
  /** The goals each recorded configuration solves; absent when the file is missing or malformed. */
  readonly baseline: ReadonlyMap<string, ReadonlyArray<GoalNames>> | undefined;
}

/** Everything a run measures. `worlds` is ordered by type and then by world name. */
export interface Measurement {
  readonly bounds: Bounds;
  readonly configurations: ReadonlyArray<Configuration>;
  readonly worlds: ReadonlyArray<WorldCase>;
}

/** What reading the fixture found. Every fault is a sentence naming a file, and fails the run. */
export interface FixtureReading {
  /**
   * Absent when a fault leaves something that cannot be measured or counted: the bounds, the
   * configurations, a world, or a reference. A baseline or a stray file does not, so a search
   * with no sound baseline still gets a summary.
   */
  readonly measurement: Measurement | undefined;
  readonly faults: ReadonlyArray<string>;
}

/** Orders names as strings by code unit. */
export function byName(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/** A measured goal as a failure message and a lookup key show it. */
export function goalText(goal: GoalNames): string {
  return `[${goal.map((name) => JSON.stringify(name)).join(", ")}]`;
}

/**
 * Every combination of one to three of the positions `0` to `count - 1`: by size, and within one
 * size in the order of the positions compared one by one.
 */
export function combinations(count: number): number[][] {
  const found: number[][] = [];
  const extend = (chosen: ReadonlyArray<number>, from: number, size: number): void => {
    if (chosen.length === size) {
      found.push([...chosen]);
      return;
    }
    for (let position = from; position < count; position++) {
      extend([...chosen, position], position + 1, size);
    }
  };
  for (let size = 1; size <= Math.min(3, count); size++) extend([], 0, size);
  return found;
}

/** A fault found while decoding one file; thrown and caught inside this module only. */
class Malformed {
  readonly detail: string;

  constructor(detail: string) {
    this.detail = detail;
  }
}

function fail(detail: string): never {
  throw new Malformed(detail);
}

type JsonObject = ReadonlyMap<string, Json>;

function object(value: Json | undefined, what: string): JsonObject {
  if (value?.kind !== "object") fail(`${what} is not an object`);
  return value.entries;
}

/** An object with exactly the named properties, and no other. */
function record(value: Json | undefined, what: string, names: ReadonlyArray<string>): JsonObject {
  const entries = object(value, what);
  for (const key of entries.keys()) {
    if (!names.includes(key))
      fail(`${what} holds the property '${key}', which the format does not define`);
  }
  for (const name of names) {
    if (!entries.has(name)) fail(`${what} has no property '${name}'`);
  }
  return entries;
}

function list(value: Json | undefined, what: string): ReadonlyArray<Json> {
  if (value?.kind !== "array") fail(`${what} is not a list`);
  return value.items;
}

function string(value: Json | undefined, what: string): string {
  if (value?.kind !== "string") fail(`${what} is not a string`);
  return value.value;
}

function count(value: Json | undefined, what: string): number {
  if (value?.kind !== "number" || !/^(0|[1-9][0-9]*)$/.test(value.raw)) {
    fail(`${what} is not a whole number of 0 or more`);
  }
  const number = Number(value.raw);
  if (!Number.isSafeInteger(number)) fail(`${what} is too large`);
  return number;
}

function goalNames(value: Json | undefined, what: string): GoalNames {
  return list(value, what).map((item) => string(item, `a name in ${what}`));
}

const decoder = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });

function decode(bytes: Uint8Array): string {
  try {
    return decoder.decode(bytes);
  } catch {
    return fail("is not UTF-8 text");
  }
}

function json(file: FixtureFile | undefined): Json {
  if (file === undefined) fail("is missing");
  const parsed = parseJson(decode(file.bytes));
  if (!parsed.ok) fail(parsed.error);
  return parsed.value;
}

/** Runs `read`, turning what it finds malformed into a fault naming `path`. */
function reading<T>(faults: string[], path: string, read: () => T): T | undefined {
  try {
    return read();
  } catch (error) {
    if (!(error instanceof Malformed)) throw error;
    faults.push(`${path}: ${error.detail}`);
    return undefined;
  }
}

function readBounds(file: FixtureFile | undefined): Bounds {
  const entries = record(json(file), "the file", ["maxIterations", "maxNodesCreated"]);
  return {
    maxIterations: count(entries.get("maxIterations"), "'maxIterations'"),
    maxNodesCreated: count(entries.get("maxNodesCreated"), "'maxNodesCreated'"),
  };
}

const WORDS = "[a-z0-9]+(?:-[a-z0-9]+)*";
const NAME = new RegExp(`^${WORDS}$`);
const WORLD_FILE = new RegExp(`^(${WORDS})\\.(${WORDS})\\.plant$`);
const DEFAULT = "default";
/**
 * The bounds are shared, and the ground-step limit, the clock and the candidate ordering are never
 * set.
 */
const FIXED_OPTIONS: ReadonlySet<string> = new Set([
  "maxIterations",
  "maxNodesCreated",
  "maxGroundSteps",
  "timeoutMs",
  "candidateOrdering",
]);

function readOptions(name: string, entries: JsonObject): ConfigurationOptions {
  let strategy: PlanningStrategyName | undefined;
  let maxPlanLength: number | undefined;
  let branchOverTiedConditions: boolean | undefined;
  for (const [option, value] of entries) {
    const what = `configuration '${name}', option '${option}'`;
    if (name === DEFAULT) fail(`${what}: '${DEFAULT}' sets no option`);
    if (FIXED_OPTIONS.has(option)) fail(`${what}: no configuration may set it`);
    if (option === "strategy") {
      const named = string(value, what);
      if (named !== "forward" && named !== "forwardFast" && named !== "backward") {
        fail(`${what}: there is no strategy '${named}'`);
      }
      strategy = named;
    } else if (option === "maxPlanLength") {
      maxPlanLength = count(value, what);
    } else if (option === "branchOverTiedConditions") {
      if (value.kind !== "bool") fail(`${what} is not true or false`);
      branchOverTiedConditions = value.value;
    } else {
      fail(`${what}: this port does not have the option`);
    }
  }
  if (branchOverTiedConditions !== undefined && strategy !== "backward") {
    fail(
      `configuration '${name}', option 'branchOverTiedConditions': only the strategy ` +
        "'backward' reads it",
    );
  }
  return {
    ...(strategy === undefined ? {} : { strategy }),
    ...(maxPlanLength === undefined ? {} : { maxPlanLength }),
    ...(branchOverTiedConditions === undefined ? {} : { branchOverTiedConditions }),
  };
}

function readConfigurations(file: FixtureFile | undefined): Configuration[] {
  const entries = record(json(file), "the file", ["configurations"]);
  const seen = new Set<string>();
  const found = list(entries.get("configurations"), "'configurations'").map((item, index) => {
    const entry = record(item, `entry ${index + 1}`, ["name", "options"]);
    const name = string(entry.get("name"), `the name of entry ${index + 1}`);
    if (!NAME.test(name)) fail(`configuration '${name}': the name is not of the form of a name`);
    if (seen.has(name)) fail(`configuration '${name}' is listed twice`);
    seen.add(name);
    if (name === DEFAULT && index !== 0) fail(`configuration '${DEFAULT}' is not first`);
    const options = object(entry.get("options"), `the options of configuration '${name}'`);
    return { name, options: readOptions(name, options) };
  });
  if (!seen.has(DEFAULT)) fail(`there is no configuration '${DEFAULT}'`);
  return found;
}

/** What a run needs of a world's text. */
interface Loaded {
  readonly goals: GoalNames[];
  readonly usesNumbers: boolean;
}

/** The measured goals of a world's text, or what stops it from being a world. */
function loadWorld(text: string): Loaded {
  const loaded = load(text);
  if (!loaded.ok) fail(`does not load: ${loaded.error}`);
  const pool: string[] = [];
  const variables = new Map<string, string>();
  for (const { name, goal } of loaded.value.goals) {
    if (name === undefined) fail("holds an unnamed goal");
    const condition: Fact | undefined = goal.conditions[0];
    if (condition === undefined || goal.conditions.length !== 1 || goal.comparisons.length > 0) {
      fail(`pool goal '${name}' does not have exactly one condition`);
    }
    for (const term of condition.args) {
      if (!isVariable(term)) continue;
      const earlier = variables.get(term.name);
      if (earlier !== undefined && earlier !== name) {
        fail(`variable '?${term.name}' is in the pool goals '${earlier}' and '${name}'`);
      }
      variables.set(term.name, name);
    }
    pool.push(name);
  }
  if (pool.length === 0) fail("has no goal");
  return {
    goals: combinations(pool.length).map((positions) => positions.map((at) => pool[at])),
    usesNumbers: loaded.value.schemas.schemas.some(
      (schema) =>
        schema.comparisons.length > 0 ||
        schema.addList.some((effect) => effect instanceof ComputedFact),
    ),
  };
}

function readWorldField(entries: JsonObject, world: string): void {
  const recorded = string(entries.get("world"), "'world'");
  if (recorded !== world)
    fail(`'world' is '${recorded}', which is not the file's own name '${world}'`);
}

function readReferenceGoal(value: Json, index: number): ReferenceGoal {
  const what = `goal ${index + 1}`;
  const answer = string(object(value, what).get("answer"), `the answer of ${what}`);
  if (answer === "solvable") {
    const entry = record(value, what, ["goal", "answer", "leastCost"]);
    return {
      goal: goalNames(entry.get("goal"), what),
      answer,
      leastCost: count(entry.get("leastCost"), `'leastCost' of ${what}`),
    };
  }
  if (answer !== "impossible" && answer !== "holdsAtStart") fail(`${what} answers '${answer}'`);
  const entry = record(value, what, ["goal", "answer"]);
  return { goal: goalNames(entry.get("goal"), what), answer };
}

function readReference(
  file: FixtureFile | undefined,
  world: string,
  measured: ReadonlyArray<GoalNames> | undefined,
): ReferenceGoal[] {
  const entries = record(json(file), "the file", ["world", "reachableStates", "goals"]);
  readWorldField(entries, world);
  count(entries.get("reachableStates"), "'reachableStates'");
  const goals = list(entries.get("goals"), "'goals'").map(readReferenceGoal);
  if (measured !== undefined) {
    const expected = measured.map(goalText).join("\n");
    if (goals.map((entry) => goalText(entry.goal)).join("\n") !== expected) {
      fail("does not hold one answer for each measured goal of its world, in goal order");
    }
  }
  return goals;
}

function readBaseline(
  file: FixtureFile | undefined,
  world: string,
  configurations: ReadonlyArray<Configuration>,
  goals: ReadonlyArray<ReferenceGoal>,
): ReadonlyMap<string, ReadonlyArray<GoalNames>> {
  const entries = record(json(file), "the file", ["world", "solved"]);
  readWorldField(entries, world);
  const solved = object(entries.get("solved"), "'solved'");
  const recorded = configurations.map((configuration) => configuration.name);
  for (const name of recorded) {
    if (!solved.has(name)) fail(`world '${world}' has no entry for configuration '${name}'`);
  }
  const measured = new Set(goals.map((entry) => goalText(entry.goal)));
  const found = new Map<string, ReadonlyArray<GoalNames>>();
  for (const [name, value] of solved) {
    if (!recorded.includes(name)) {
      fail(
        `world '${world}' has an entry for configuration '${name}', which is not in configurations.json`,
      );
    }
    const listed = new Set<string>();
    const baseline = list(value, `'solved.${name}'`).map((item) => {
      const goal = goalNames(item, `a goal of 'solved.${name}'`);
      const key = goalText(goal);
      if (!measured.has(key)) fail(`'solved.${name}' holds ${key}, which is not a measured goal`);
      if (listed.has(key)) fail(`'solved.${name}' holds ${key} twice`);
      listed.add(key);
      return goal;
    });
    found.set(name, baseline);
  }
  return found;
}

const REFERENCE_SUFFIX = ".reference.json";
const BASELINE_SUFFIX = ".baseline.json";
/** The solve-rate tool's host-strategy results. The tool checks them; a runner does not read them. */
const STRATEGIES_SUFFIX = ".strategies.json";
const TOP_FILES: ReadonlySet<string> = new Set(["README.md", "bounds.json", "configurations.json"]);

/** Reads the whole fixture, collecting every fault rather than stopping at the first. */
export function readFixture(snapshot: FixtureSnapshot): FixtureReading {
  /** Faults that leave no summary to write. */
  const blocking: string[] = [];
  const faults: string[] = [];

  const top = (name: string): FixtureFile | undefined =>
    snapshot.files.find((file) => file.name === name);
  const bounds = reading(blocking, "bounds.json", () => readBounds(top("bounds.json")));
  const configurations = reading(blocking, "configurations.json", () =>
    readConfigurations(top("configurations.json")),
  );
  for (const file of snapshot.files) {
    if (!TOP_FILES.has(file.name)) faults.push(`${file.name}: is not a file of the fixture`);
  }

  const worlds: WorldCase[] = [];
  for (const folder of [...snapshot.folders].sort((a, b) => byName(a.name, b.name))) {
    const type = folder.name;
    if (!NAME.test(type)) blocking.push(`${type}/: the folder's name is not of the form of a type`);
    for (const inner of folder.folders) {
      faults.push(`${type}/${inner}/: a type folder holds no folder`);
    }
    const found = folder.files
      .flatMap((file) => {
        const match = WORLD_FILE.exec(file.name);
        if (match === null) return [];
        const [, problem, model] = match;
        return [{ world: `${problem}.${model}`, problem, model, file }];
      })
      .sort((a, b) => byName(a.world, b.world));
    const belonging = new Set(
      found.flatMap(({ world }) => [
        `${world}.plant`,
        `${world}${REFERENCE_SUFFIX}`,
        `${world}${BASELINE_SUFFIX}`,
        `${world}${STRATEGIES_SUFFIX}`,
      ]),
    );
    for (const file of folder.files) {
      if (!belonging.has(file.name)) faults.push(`${type}/${file.name}: belongs to no world`);
    }

    for (const { world, problem, model, file } of found) {
      const sibling = (suffix: string): FixtureFile | undefined =>
        folder.files.find((other) => other.name === `${world}${suffix}`);
      const text = reading(blocking, `${type}/${file.name}`, () => decode(file.bytes));
      const loaded =
        text === undefined
          ? undefined
          : reading(blocking, `${type}/${file.name}`, () => loadWorld(text));
      const goals = reading(blocking, `${type}/${world}${REFERENCE_SUFFIX}`, () =>
        readReference(sibling(REFERENCE_SUFFIX), world, loaded?.goals),
      );
      const baseline =
        configurations === undefined || goals === undefined
          ? undefined
          : reading(faults, `${type}/${world}${BASELINE_SUFFIX}`, () =>
              readBaseline(sibling(BASELINE_SUFFIX), world, configurations, goals),
            );
      if (text !== undefined && goals !== undefined) {
        const usesNumbers = loaded?.usesNumbers ?? false;
        worlds.push({ world, type, problem, model, text, usesNumbers, goals, baseline });
      }
    }
  }
  if (worlds.length === 0 && blocking.length === 0) blocking.push("the fixture holds no world");

  const measurement =
    blocking.length === 0 && bounds !== undefined && configurations !== undefined
      ? { bounds, configurations, worlds }
      : undefined;
  return { measurement, faults: [...blocking, ...faults] };
}

// Shared by the solve-rate unit tests: made-up outcomes and worlds, and scratch copies of the
// fixture held in memory. Nothing here writes a file.

import type { PlanningFailureKind } from "../../../src/planner/mod.ts";
import {
  type FixtureFile,
  type FixtureSnapshot,
  type GoalNames,
  type ReferenceGoal,
  readFixture,
  type WorldCase,
} from "./fixture.ts";
import type { Observation } from "./planning.ts";
import type { SummarySink } from "./run.ts";
import { FIXTURE_ROOT, readSnapshot } from "./shell.ts";

export function solved(cost: number, nodesExpanded = 1, nodesCreated = 2): Observation {
  return { kind: "solved", cost, nodesExpanded, nodesCreated };
}

export function failed(
  failureKind: PlanningFailureKind,
  nodesExpanded = 1,
  nodesCreated = 2,
): Observation {
  return { kind: "failed", failureKind, nodesExpanded, nodesCreated };
}

export function invalid(nodesExpanded = 1, nodesCreated = 2): Observation {
  return { kind: "invalidPlan", detail: "stepNotApplicable", nodesExpanded, nodesCreated };
}

export function can(goal: GoalNames, leastCost: number): ReferenceGoal {
  return { goal, answer: "solvable", leastCost };
}

export function cannot(...goal: string[]): ReferenceGoal {
  return { goal, answer: "impossible" };
}

export function atStart(...goal: string[]): ReferenceGoal {
  return { goal, answer: "holdsAtStart" };
}

/** A world with made-up reference goals; its text is never loaded. */
export function world(
  type: string,
  problem: string,
  model: string,
  goals: ReadonlyArray<ReferenceGoal>,
): WorldCase {
  return {
    world: `${problem}.${model}`,
    type,
    problem,
    model,
    text: "",
    usesNumbers: false,
    goals,
    baseline: undefined,
  };
}

const encoder = new TextEncoder();

export function textFile(name: string, text: string): FixtureFile {
  return { name, bytes: encoder.encode(text) };
}

export function textOf(file: FixtureFile): string {
  return new TextDecoder().decode(file.bytes);
}

/** A copy of the real fixture that keeps only the named worlds. */
export function scratch(...worlds: string[]): FixtureSnapshot {
  const real = readSnapshot(FIXTURE_ROOT);
  const belongs = (file: FixtureFile): boolean =>
    worlds.some((name) => file.name.startsWith(`${name}.`));
  return {
    files: real.files,
    folders: real.folders
      .map((folder) => ({ ...folder, files: folder.files.filter(belongs) }))
      .filter((folder) => folder.files.length > 0),
  };
}

/** `snapshot` with the file at `path` replaced, added, or (with `undefined`) removed. */
export function edit(
  snapshot: FixtureSnapshot,
  path: string,
  text: string | undefined,
): FixtureSnapshot {
  const [first, second] = path.split("/");
  const change = (files: ReadonlyArray<FixtureFile>, name: string): ReadonlyArray<FixtureFile> => [
    ...files.filter((file) => file.name !== name),
    ...(text === undefined ? [] : [textFile(name, text)]),
  ];
  if (second === undefined) return { ...snapshot, files: change(snapshot.files, first) };
  const present = snapshot.folders.some((folder) => folder.name === first);
  const folders = present
    ? snapshot.folders
    : [...snapshot.folders, { name: first, files: [], folders: [] }];
  return {
    ...snapshot,
    folders: folders.map((folder) =>
      folder.name === first ? { ...folder, files: change(folder.files, second) } : folder,
    ),
  };
}

/** The text of the file at `path`, which must exist. */
export function read(snapshot: FixtureSnapshot, path: string): string {
  const [first, second] = path.split("/");
  const files =
    second === undefined
      ? snapshot.files
      : snapshot.folders.find((folder) => folder.name === first)?.files;
  const file = files?.find((candidate) => candidate.name === (second ?? first));
  if (file === undefined) throw new Error(`no file ${path}`);
  return textOf(file);
}

/** The measurement of a fixture that must be sound. */
export function sound(snapshot: FixtureSnapshot): {
  readonly worlds: ReadonlyArray<WorldCase>;
} {
  const reading = readFixture(snapshot);
  if (reading.measurement === undefined || reading.faults.length > 0) {
    throw new Error(`expected a sound fixture: ${reading.faults.join("; ")}`);
  }
  return reading.measurement;
}

/** A sink that keeps what it is given. */
export class MemorySink implements SummarySink {
  text: string | undefined;
  cleared = 0;

  clear(): void {
    this.cleared += 1;
    this.text = undefined;
  }

  write(text: string): void {
    this.text = text;
  }
}

// The effects of the measurement: reading the fixture folder, planning in worker threads, and
// writing the summary.

import { mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { availableParallelism } from "node:os";
import { Worker } from "node:worker_threads";
import type { FixtureFile, FixtureSnapshot, TypeFolder } from "./fixture.ts";
import type { Observation, PlanningTask } from "./planning.ts";
import { type Execute, inLanes, type SummarySink } from "./run.ts";

const here: string | undefined = import.meta.dirname;
if (here === undefined) throw new Error("import.meta.dirname is unavailable");

/** The shared fixture, read in place. */
export const FIXTURE_ROOT: string = resolve(here, "../../../../fixtures/solve-rate");

/** Where this port writes its summary; git-ignored, and the only folder the run may write. */
export const SUMMARY_PATH: string = resolve(here, "../../../solve-rate-out/summary.json");

/** The most worlds planned at once. */
const MAX_WORKERS = 4;

function entries(folder: string): { files: FixtureFile[]; folders: string[] } {
  const found = readdirSync(folder, { withFileTypes: true });
  return {
    files: found
      .filter((entry) => !entry.isDirectory())
      .map((entry) => ({ name: entry.name, bytes: readFileSync(join(folder, entry.name)) })),
    folders: found.filter((entry) => entry.isDirectory()).map((entry) => entry.name),
  };
}

/** Reads the fixture folder into a value. */
export function readSnapshot(root: string): FixtureSnapshot {
  const top = entries(root);
  const folders: TypeFolder[] = top.folders.map((name) => ({ name, ...entries(join(root, name)) }));
  return { files: top.files, folders };
}

function inWorker(task: PlanningTask): Promise<Observation[]> {
  return new Promise((done, failed) => {
    // No `execArgv`: a worker given one does not inherit the permission flags.
    const worker = new Worker(new URL("./worker.ts", import.meta.url), { workerData: task });
    worker.once("message", done);
    worker.once("error", failed);
    worker.once("exit", (code) => failed(new Error(`a planning worker exited with code ${code}`)));
  });
}

/** Plans each task in a worker thread of its own, a few at a time. */
export const planInWorkers: Execute = (tasks: ReadonlyArray<PlanningTask>) =>
  inLanes(tasks, Math.min(MAX_WORKERS, availableParallelism()), inWorker);

/** The summary file. */
export const summaryFile: SummarySink = {
  clear(): void {
    rmSync(SUMMARY_PATH, { force: true });
  },
  write(text: string): void {
    mkdirSync(dirname(SUMMARY_PATH), { recursive: true });
    writeFileSync(SUMMARY_PATH, text);
  },
};

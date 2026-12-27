// The solve-rate measurement (ADR-0018): plans every measured goal of `fixtures/solve-rate/`,
// writes the summary, and compares what was solved with the recorded baselines. The file name does
// not end in `_test.ts` on purpose: the `test` script runs it in a process of its own, the only one
// with the worker and write grants.

import { test } from "node:test";
import { runMeasurement } from "./run.ts";
import { FIXTURE_ROOT, planInWorkers, readSnapshot, summaryFile } from "./shell.ts";

test("solve-rate/measurement", async () => {
  const failures = await runMeasurement(readSnapshot(FIXTURE_ROOT), planInWorkers, summaryFile);
  if (failures.length > 0) {
    throw new Error(`the measurement failed:\n${failures.join("\n")}`);
  }
});

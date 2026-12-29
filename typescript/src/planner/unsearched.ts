// The diagnostics of a planning call that ran no search.

import type { State } from "../fact_store/state.ts";
import { compareCanonical } from "../unification/fact.ts";
import { type CheckpointOptions, elapsedSince } from "./checkpoint.ts";
import { type Goal, unmetConditions } from "./goal.ts";
import { PlanningDiagnostics } from "./outcome.ts";

/**
 * The start state is the closest one, and what it lacks is each goal condition that no fact of it
 * matches.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function unsearchedDiagnostics(
  initial: State,
  goal: Goal,
  groundSteps: number,
  options: CheckpointOptions,
  start: number,
): PlanningDiagnostics {
  const missing = unmetConditions(goal, initial);
  return new PlanningDiagnostics(
    0,
    0,
    elapsedSince(options, start),
    missing.sort(compareCanonical),
    0,
    false,
    groundSteps,
  );
}

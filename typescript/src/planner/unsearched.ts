// The diagnostics of a planning call that ran no search.

import { matchesUnordered, type State } from "../fact_store/state.ts";
import { compareCanonical } from "../unification/fact.ts";
import { Substitution } from "../unification/substitution.ts";
import { elapsedSince } from "./checkpoint.ts";
import type { Goal } from "./goal.ts";
import type { PlannerOptions } from "./options.ts";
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
  options: PlannerOptions,
  start: number,
): PlanningDiagnostics {
  const missing = goal.conditions.filter(
    (condition) => matchesUnordered(initial, condition, Substitution.EMPTY).next().done === true,
  );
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

/**
 * A world's reference answers and the bytes of its reference file (openspec change
 * `solve-rate-yardstick`, design decision 5).
 *
 * @module
 */

import { unification } from "../../../typescript/src/mod.ts";
import type { Answer } from "./answer.ts";
import { judge } from "./oracle.ts";
import type { WorldFault } from "./violation.ts";
import { MAX_REACHABLE_STATES, type World } from "./world.ts";

/** One measured goal with its answer, as a reference file lists it. */
export type ReferenceGoal = {
  /** The measured goal: one to three pool names, in pool order. */
  readonly goal: readonly string[];
} & Answer;

/** The content of one `<problem>.<model>.reference.json`. */
export interface Reference {
  /** The world's name, `<problem>.<model>`. */
  readonly world: string;
  /** How many ground states the search reached from the start state. */
  readonly reachableStates: number;
  /** One entry for each measured goal, by size and then by pool position. */
  readonly goals: readonly ReferenceGoal[];
}

/**
 * Generates the reference of `world` under the name `name`: the oracle's answer for each of its
 * measured goals. Fails with world rule 3 when the world has more than `limit` reachable states, and
 * with world rule 4 when a reachable state breaks a limit the world states.
 */
export function referenceOf(
  name: string,
  world: World,
  limit: number = MAX_REACHABLE_STATES,
): unification.Result<Reference, WorldFault> {
  const measured = world.measuredGoals();
  const judged = judge(
    world,
    measured.map((goal) => goal.conditions),
    limit,
  );
  if (!judged.ok) return judged;
  return unification.ok({
    world: name,
    reachableStates: judged.value.reachableStates,
    goals: measured.map((goal, position) => ({
      goal: goal.names,
      ...judged.value.answers[position],
    })),
  });
}

function goalLine(entry: ReferenceGoal): string {
  const names = entry.goal.map((name) => JSON.stringify(name)).join(", ");
  const cost = entry.answer === "solvable" ? `, "leastCost": ${entry.leastCost}` : "";
  return `    { "goal": [${names}], "answer": ${JSON.stringify(entry.answer)}${cost} }`;
}

/**
 * The text of a reference file. This function defines the layout, and the staleness check
 * compares its bytes: LF line endings, two-space indentation, `world`, `reachableStates`, and
 * `goals` in that order, each goal on one line, and one newline at the end.
 */
export function serializeReference(reference: Reference): string {
  const goals =
    reference.goals.length === 0 ? "[]" : `[\n${reference.goals.map(goalLine).join(",\n")}\n  ]`;
  return (
    "{\n" +
    `  "world": ${JSON.stringify(reference.world)},\n` +
    `  "reachableStates": ${reference.reachableStates},\n` +
    `  "goals": ${goals}\n` +
    "}\n"
  );
}

// What a run checks (`fixtures/solve-rate/README.md`, "What a run checks"), as a pure function of
// the reference, the baseline, and the observed outcomes.

import { type GoalNames, goalText, type ReferenceGoal } from "./fixture.ts";
import type { Guarantees, Observation } from "./planning.ts";

/**
 * The outcomes of one world under one configuration: one for each reference goal, in the same
 * order, and `undefined` for a goal that holds at the start, which is not planned.
 */
export type Outcomes = ReadonlyArray<Observation | undefined>;

/** Why an outcome is not a solved goal. */
function describe(observation: Observation | undefined): string {
  if (observation === undefined) return "holds at the start, so it is not planned";
  switch (observation.kind) {
    case "solved":
      return "solved";
    case "invalidPlan":
      return `invalid plan: ${observation.detail}`;
    case "failed":
      return observation.failureKind;
  }
}

/**
 * Every way one world's outcomes under one configuration fail the run, each as a sentence naming
 * the goal by its pool names. A goal is solved when a valid plan was returned for it. A plan that
 * costs more than the least cost fails the run only when the configuration promises the cheapest
 * plan, and a solvable goal reported as exhausted only when it promises that exhaustion is proof.
 * With no baseline the solved set is not compared; the missing file is a fault of its own.
 */
export function compare(
  guarantees: Guarantees,
  goals: ReadonlyArray<ReferenceGoal>,
  baseline: ReadonlyArray<GoalNames> | undefined,
  outcomes: Outcomes,
): string[] {
  const listed = baseline === undefined ? undefined : new Set(baseline.map(goalText));
  const lost: string[] = [];
  const gained: string[] = [];
  const wrong: string[] = [];
  for (const [position, entry] of goals.entries()) {
    const observation = outcomes[position];
    const goal = goalText(entry.goal);
    const solved = observation?.kind === "solved";
    if (listed?.has(goal) && !solved) lost.push(`lost ${goal}: ${describe(observation)}`);
    if (listed !== undefined && !listed.has(goal) && solved) gained.push(`gained ${goal}`);
    if (observation?.kind === "invalidPlan") {
      wrong.push(`invalid plan for ${goal}: ${observation.detail}`);
    } else if (observation?.kind === "solved") {
      if (entry.answer === "impossible") {
        wrong.push(`plan for the impossible goal ${goal}: the reference is contradicted`);
      } else if (entry.answer === "solvable" && observation.cost < entry.leastCost) {
        wrong.push(
          `plan for ${goal} costs ${observation.cost}, below the least cost ${entry.leastCost}: ` +
            "the reference is contradicted",
        );
      } else if (
        entry.answer === "solvable" &&
        guarantees.cheapest &&
        observation.cost > entry.leastCost
      ) {
        wrong.push(
          `plan for ${goal} costs ${observation.cost}, above the least cost ${entry.leastCost}: ` +
            "the strategy promises the cheapest plan",
        );
      }
    } else if (
      observation?.failureKind === "searchExhausted" &&
      guarantees.exhaustionIsProof &&
      entry.answer === "solvable"
    ) {
      wrong.push(
        `the solvable goal ${goal} is reported as exhausted: ` +
          "the strategy promises that exhaustion is proof",
      );
    }
  }
  return [...lost, ...gained, ...wrong];
}

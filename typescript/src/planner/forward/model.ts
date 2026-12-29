// What the search of forward progression asks about the planning problem.

import type { Constant } from "../../unification/term.ts";
import type { Guard, Operator, Step } from "./setup.ts";

/** A checkpoint or a limit that ends the call. */
export type Stop = "cancelled" | "timeoutReached" | "groundStepLimitReached";

/**
 * The planning problem as the search sees it. A state is the numbers of the changeable facts it
 * holds, ascending. A step is known by its position, which never changes.
 */
export interface Model {
  /** The start state. */
  start(): ReadonlyArray<number>;
  /** The estimate for a state, or `undefined` when the goal cannot be reached from it. */
  estimate(state: ReadonlyArray<number>, guard: Guard): number | undefined | Stop;
  /** Makes the steps that a state needs, before it is expanded. */
  open(state: ReadonlyArray<number>, guard: Guard): Stop | undefined;
  /** The steps whose preconditions all hold in an opened state, in step order. */
  applicable(state: ReadonlyArray<number>): number[];
  /** The step at this position. */
  step(position: number): Step;
  /** Which interchangeable objects a step may name in this state. */
  firstInSituation(state: ReadonlyArray<number>): boolean[];
  /** The positions of the goal conditions that no fact of the state meets, each on its own. */
  missingConditions(state: ReadonlyArray<number>): number[];
  /** Whether the state satisfies the whole goal. */
  isGoal(state: ReadonlyArray<number>, guard: Guard): boolean | Stop;
  /** The number that `maxGroundSteps` limits. */
  readonly groundSteps: number;
  /** The constants that the values of a step number. */
  readonly constants: ReadonlyArray<Constant>;
  /** The operator at this position in the schema set. */
  operator(schema: number): Operator;
}

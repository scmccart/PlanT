// The refusal of a model with numbers, by a strategy that cannot plan with them.

import type { Goal } from "./goal.ts";
import { StrategyRefusal } from "./outcome.ts";
import { computes, type OperatorSchema } from "./schema.ts";
import type { PlanningStrategyName } from "./strategy.ts";

/**
 * Refuses a model that compares or computes numbers, naming the first operator in registration
 * order that does, or else the goal.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function refuseNumbers(
  schemas: ReadonlyArray<OperatorSchema>,
  goal: Goal,
  strategy: PlanningStrategyName,
): StrategyRefusal | undefined {
  const operator = schemas.find(
    (schema) => schema.comparisons.length > 0 || computes(schema),
  )?.name;
  if (operator === undefined && goal.comparisons.length === 0) return undefined;
  return new StrategyRefusal(strategy, operator, { kind: "numbers" });
}

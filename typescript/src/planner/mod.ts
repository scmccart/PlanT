/**
 * The planner layer: costs, operator schemas and their registration, goals, plan values, and the
 * bounded regressive A* search itself. It depends on the unification and fact store layers.
 *
 * @module
 */

export { Cost, CostError } from "./cost.ts";
export { ActionCost, OperatorSchema, SchemaShapeError } from "./schema.ts";
export type { OperatorSchemaOptions } from "./schema.ts";
export { SchemaSet, SchemaValidationError, SchemaValidationErrors } from "./schema_set.ts";
export type { SchemaValidationErrorKind } from "./schema_set.ts";
export { Goal } from "./goal.ts";
export { unsatisfiedConditionCount } from "./heuristics.ts";
export type { PlanningHeuristic } from "./heuristics.ts";
export { PlannerOptions, PlannerOptionsError } from "./options.ts";
export type { BoundOption, CancellationSignal, Clock, PlannerOptionsInit } from "./options.ts";
export {
  plan,
  PlanningDiagnostics,
  PlanningFailure,
  PlanningSuccess,
  UngroundedStep,
} from "./planner.ts";
export type { PlanningFailureKind, PlanningOutcome } from "./planner.ts";
export type {
  RejectionReason,
  SearchCandidate,
  SearchEvent,
  SearchMove,
  SearchObserver,
} from "./search_event.ts";
export { Plan, PlanStep, SimulationFailure, SimulationTrace } from "./plan.ts";
export type { PlanStepOptions, PlanValidity } from "./plan.ts";

/**
 * The planner layer: costs, operator schemas and their registration, goals, plan values, and the
 * bounded searches: forward progression and regressive A*. It depends on the unification and fact
 * store layers.
 *
 * @module
 */

export { Cost, CostError } from "./cost.ts";
export { ActionCost, OperatorSchema, SchemaShapeError, StepArguments } from "./schema.ts";
export type { OperatorSchemaOptions, StepArgument } from "./schema.ts";
export { PlanningStrategy } from "./strategy.ts";
export type {
  BackwardSettings,
  BackwardStrategy,
  ForwardFastStrategy,
  ForwardStrategy,
  PlanningStrategyName,
  ResolvedBackwardStrategy,
  ResolvedPlanningStrategy,
} from "./strategy.ts";
export { SchemaSet, SchemaValidationError, SchemaValidationErrors } from "./schema_set.ts";
export type { SchemaValidationErrorKind } from "./schema_set.ts";
export { Goal, GoalShapeError } from "./goal.ts";
export { Comparison, ComputedFact, Effect, Expression } from "./numbers.ts";
export type {
  EffectArgument,
  NumberConstant,
  Operand,
  Relation,
  Sign,
  SignedOperand,
  ValueOf,
} from "./numbers.ts";
export { Limit, LimitBreach } from "./limit.ts";
export { unsatisfiedConditionCount } from "./heuristics.ts";
export type { PlanningHeuristic } from "./heuristics.ts";
export { PlannerOptions, PlannerOptionsError } from "./options.ts";
export type { BoundOption, CancellationSignal, Clock, PlannerOptionsInit } from "./options.ts";
export {
  plan,
  PlanningDiagnostics,
  PlanningFailure,
  PlanningSuccess,
  StrategyRefusal,
  UngroundedStep,
} from "./planner.ts";
export type { PlanningFailureKind, PlanningOutcome, RefusalReason } from "./planner.ts";
export type {
  RejectionReason,
  SearchCandidate,
  SearchEvent,
  SearchMove,
  SearchObserver,
} from "./search_event.ts";
export { Plan, PlanStep, SimulationFailure, SimulationTrace } from "./plan.ts";
export type { PlanStepOptions, PlanValidity } from "./plan.ts";

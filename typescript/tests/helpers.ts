import type { State } from "../src/fact_store/mod.ts";
import {
  type BackwardSettings,
  type Goal,
  plan,
  PlannerOptions,
  type PlannerOptionsInit,
  type PlanningOutcome,
  PlanningStrategy,
  type PlanningStrategyName,
  type SchemaSet,
} from "../src/planner/mod.ts";
import { Constant, Fact, type Result, type Term, Variable } from "../src/unification/mod.ts";
import type { StringConstant } from "../src/unification/term.ts";

/** Unwraps an `ok` result, failing the test with the error's text otherwise. */
export function unwrap<T, E>(r: Result<T, E>): T {
  if (!r.ok) {
    const e = r.error as { message?: string };
    throw new Error(`unexpected err: ${e.message ?? String(r.error)}`);
  }
  return r.value;
}

/** Builds a string constant, failing the test on an invalid value. */
export const c = (s: string): StringConstant => unwrap(Constant.string(s));

/** Builds a variable, failing the test on an invalid name. */
export const v = (name: string): Variable => unwrap(Variable.create(name));

/** Builds a fact, failing the test on an invalid functor. */
export const fact = (functor: string, ...args: Term[]): Fact => unwrap(Fact.create(functor, args));

/**
 * Planner options for the `backward` strategy, written flat: the settings of the strategy beside
 * the other options. A `strategy` name, as the options of a corpus scenario carry, is replaced.
 */
export type BackwardInit = Omit<PlannerOptionsInit, "strategy"> &
  BackwardSettings & { readonly strategy?: PlanningStrategyName };

/** `init` with its backward settings moved onto a `backward` strategy. */
export function backwardInit(init: BackwardInit = {}): PlannerOptionsInit {
  const {
    heuristic,
    candidateOrdering,
    branchOverTiedConditions,
    maxSelectionRevisits,
    strategy: _replaced,
    ...rest
  } = init;
  return {
    ...rest,
    strategy: PlanningStrategy.backward({
      ...(heuristic === undefined ? {} : { heuristic }),
      ...(candidateOrdering === undefined ? {} : { candidateOrdering }),
      ...(branchOverTiedConditions === undefined ? {} : { branchOverTiedConditions }),
      ...(maxSelectionRevisits === undefined ? {} : { maxSelectionRevisits }),
    }),
  };
}

/** The default options, naming `backward`. */
export const BACKWARD: PlannerOptions = unwrap(PlannerOptions.create(backwardInit()));

/** Plans with {@link BACKWARD} unless the options of the call say otherwise. */
export function planBackward(
  initial: State,
  schemas: SchemaSet,
  goal: Goal,
  options: PlannerOptions = BACKWARD,
): PlanningOutcome {
  return plan(initial, schemas, goal, options);
}

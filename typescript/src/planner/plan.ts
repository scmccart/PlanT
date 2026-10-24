import type { State } from "../fact_store/state.ts";
import type { Fact, GroundFact } from "../unification/fact.ts";
import { err, ok, type Result } from "../unification/result.ts";
import { Substitution } from "../unification/substitution.ts";
import { type Constant, isBlank, TermError } from "../unification/term.ts";
import type { Cost } from "./cost.ts";
import type { Goal } from "./goal.ts";

/** The inputs to {@link PlanStep.create}; every field but `schemaName` and `cost` is optional. */
export interface PlanStepOptions {
  /** The originating schema's name; must not be empty or whitespace-only. */
  readonly schemaName: string;
  /** The ground arguments, in schema parameter order. Defaults to none. */
  readonly arguments?: ReadonlyArray<Constant>;
  /** The ground preconditions under the plan's final substitution. Defaults to none. */
  readonly preconditions?: ReadonlyArray<GroundFact>;
  /** The ground add list under the plan's final substitution. Defaults to none. */
  readonly addList?: ReadonlyArray<GroundFact>;
  /** The ground delete list under the plan's final substitution. Defaults to none. */
  readonly deleteList?: ReadonlyArray<GroundFact>;
  /** The cost actually incurred by applying the step. */
  readonly cost: Cost;
}

/**
 * One ground operator instance in a returned plan: a schema name, its constant arguments in
 * schema parameter order, the ground preconditions and add/delete lists under the plan's final
 * substitution, and the cost actually incurred. Groundness is carried by the element types;
 * {@link PlanStep.create} validates only the local shape (a non-empty name).
 */
export class PlanStep {
  /** The originating schema's name. */
  readonly schemaName: string;
  /** The ground arguments, in schema parameter order. */
  readonly arguments: ReadonlyArray<Constant>;
  /** The ground preconditions under the plan's final substitution. */
  readonly preconditions: ReadonlyArray<GroundFact>;
  /** The ground add list under the plan's final substitution. */
  readonly addList: ReadonlyArray<GroundFact>;
  /** The ground delete list under the plan's final substitution. */
  readonly deleteList: ReadonlyArray<GroundFact>;
  /** The cost actually incurred by applying this step. */
  readonly cost: Cost;

  private constructor(options: PlanStepOptions) {
    this.schemaName = options.schemaName;
    this.arguments = Object.freeze([...(options.arguments ?? [])]);
    this.preconditions = Object.freeze([...(options.preconditions ?? [])]);
    this.addList = Object.freeze([...(options.addList ?? [])]);
    this.deleteList = Object.freeze([...(options.deleteList ?? [])]);
    this.cost = options.cost;
    Object.freeze(this);
  }

  /** Builds a step, copying every array; fails only when the name is empty or whitespace. */
  static create(options: PlanStepOptions): Result<PlanStep, TermError> {
    if (isBlank(options.schemaName)) return err(TermError.emptySymbol(options.schemaName));
    return ok(new PlanStep(options));
  }

  /** Structural equality over every component. */
  equals(other: PlanStep): boolean {
    return (
      this === other ||
      (this.schemaName === other.schemaName &&
        this.cost.equals(other.cost) &&
        sameConstants(this.arguments, other.arguments) &&
        sameFacts(this.preconditions, other.preconditions) &&
        sameFacts(this.addList, other.addList) &&
        sameFacts(this.deleteList, other.deleteList))
    );
  }

  /** Reference notation: `ChopLog(oak3)`, or just the schema name when zero-arity. */
  toString(): string {
    return this.arguments.length === 0
      ? this.schemaName
      : `${this.schemaName}(${this.arguments.map(String).join(", ")})`;
  }
}

// Checks the step's preconditions as ground membership in `state` (no unification) and, when all
// hold, applies the effects; otherwise returns the missing preconditions in declared order.
function tryApplyStep(step: PlanStep, state: State): Result<State, ReadonlyArray<GroundFact>> {
  const missing = step.preconditions.filter((fact) => !state.contains(fact));
  if (missing.length > 0) return err(Object.freeze(missing));
  return ok(state.apply(step.deleteList, step.addList));
}

function sameConstants(a: ReadonlyArray<Constant>, b: ReadonlyArray<Constant>): boolean {
  return a.length === b.length && a.every((x, i) => x.equals(b[i]));
}

function sameFacts(
  a: ReadonlyArray<Fact | GroundFact>,
  b: ReadonlyArray<Fact | GroundFact>,
): boolean {
  return a.length === b.length && a.every((x, i) => x.equals(b[i]));
}

let makeTrace: (states: ReadonlyArray<State>) => SimulationTrace;
let makeFailure: (
  failedStepIndex: number,
  failedStep: PlanStep,
  missingPreconditions: ReadonlyArray<GroundFact>,
  statesBeforeFailure: ReadonlyArray<State>,
) => SimulationFailure;

/**
 * The successful result of {@link Plan.simulate}: every state passed through, starting state
 * first, so `states.length === steps.length + 1` and `states` is never empty.
 */
export class SimulationTrace {
  /** Every state passed through, starting state first. */
  readonly states: ReadonlyArray<State>;

  private constructor(states: ReadonlyArray<State>) {
    this.states = states;
    Object.freeze(this);
  }

  static {
    makeTrace = (states: ReadonlyArray<State>): SimulationTrace =>
      new SimulationTrace(Object.freeze([...states]));
  }

  /** The last state reached: the state after every step applied. */
  get finalState(): State {
    return this.states[this.states.length - 1];
  }
}

/**
 * The failure result of {@link Plan.simulate}: the first step whose preconditions did not hold,
 * the missing facts, and the states reached before it.
 */
export class SimulationFailure {
  /** The index, within {@link Plan.steps}, of the first step whose preconditions did not hold. */
  readonly failedStepIndex: number;
  /** The step that failed. */
  readonly failedStep: PlanStep;
  /** The preconditions of the failed step absent from the state reached just before it. */
  readonly missingPreconditions: ReadonlyArray<GroundFact>;
  /** The states reached before the failing step, starting state first; never empty. */
  readonly statesBeforeFailure: ReadonlyArray<State>;

  private constructor(
    failedStepIndex: number,
    failedStep: PlanStep,
    missingPreconditions: ReadonlyArray<GroundFact>,
    statesBeforeFailure: ReadonlyArray<State>,
  ) {
    this.failedStepIndex = failedStepIndex;
    this.failedStep = failedStep;
    this.missingPreconditions = Object.freeze([...missingPreconditions]);
    this.statesBeforeFailure = Object.freeze([...statesBeforeFailure]);
    Object.freeze(this);
  }

  static {
    makeFailure = (
      index: number,
      step: PlanStep,
      missing: ReadonlyArray<GroundFact>,
      states: ReadonlyArray<State>,
    ): SimulationFailure => new SimulationFailure(index, step, missing, states);
  }
}

/**
 * The answer {@link Plan.validate} gives: valid, or invalid with the first-failure detail. A
 * union rather than an error type: "invalid" is an expected, successful answer, and the shape
 * makes illegal combinations (a goal failure carrying a step index) unrepresentable.
 */
export type PlanValidity =
  | {
      /** Discriminant: every step applies and the goal holds at the end. */
      readonly kind: "valid";
    }
  | {
      /** Discriminant: a step's preconditions do not hold when it is reached. */
      readonly kind: "preconditionsNotMet";
      /** The index of the first step whose preconditions failed. */
      readonly firstFailingStep: number;
      /** The missing ground preconditions of that step; never empty. */
      readonly missing: ReadonlyArray<GroundFact>;
    }
  | {
      /** Discriminant: every step applies but the goal does not hold in the final state. */
      readonly kind: "goalNotSatisfied";
      /**
       * Every goal condition with no individual match in the final state, or, when each matches
       * but the conjunction still fails, every goal condition; never empty.
       */
      readonly missing: ReadonlyArray<Fact>;
    };

const VALID: PlanValidity = Object.freeze({ kind: "valid" });

/**
 * A returned plan: ground {@link PlanStep}s in execution order, the {@link Goal} they achieve,
 * and the total cost. An empty plan is legal: the goal already held in the initial state.
 */
export class Plan {
  /** The plan's steps, in execution order. */
  readonly steps: ReadonlyArray<PlanStep>;
  /** The goal this plan achieves. */
  readonly goal: Goal;
  /** The total cost of applying every step. */
  readonly totalCost: Cost;

  private constructor(steps: ReadonlyArray<PlanStep>, goal: Goal, totalCost: Cost) {
    this.steps = steps;
    this.goal = goal;
    this.totalCost = totalCost;
    Object.freeze(this);
  }

  /** Builds a plan from its steps (copied), the goal they achieve, and their total cost. */
  static create(steps: Iterable<PlanStep>, goal: Goal, totalCost: Cost): Plan {
    return new Plan(Object.freeze([...steps]), goal, totalCost);
  }

  /** True when the goal was already satisfied and no step was needed. */
  get isEmpty(): boolean {
    return this.steps.length === 0;
  }

  /**
   * Folds `State.apply` over the steps after checking each step's preconditions as ground
   * membership. Succeeds with every state passed through (starting state first), or fails with
   * the first step whose preconditions did not hold. Never mutates `initial` or this plan.
   */
  simulate(initial: State): Result<SimulationTrace, SimulationFailure> {
    const states: State[] = [initial];
    let state = initial;
    for (let index = 0; index < this.steps.length; index++) {
      const step = this.steps[index];
      const next = tryApplyStep(step, state);
      if (!next.ok) {
        return err(makeFailure(index, step, next.error, states));
      }
      state = next.value;
      states.push(state);
    }
    return ok(makeTrace(states));
  }

  /**
   * Checks this plan against a current, possibly drifted `current` state without building a
   * trace: walks the steps like {@link Plan.simulate}, then checks the goal against the final
   * state, since a goal condition resolved against the original initial state can drift false
   * while every step still executes. Never mutates its inputs.
   */
  validate(current: State): PlanValidity {
    let state = current;
    for (let index = 0; index < this.steps.length; index++) {
      const next = tryApplyStep(this.steps[index], state);
      if (!next.ok) {
        return Object.freeze({
          kind: "preconditionsNotMet",
          firstFailingStep: index,
          missing: next.error,
        });
      }
      state = next.value;
    }

    if (this.goal.isSatisfiedBy(state) !== undefined) return VALID;

    // Report every condition with no match at all; if each matches individually but the
    // conjunction fails (shared variables), no condition is the culprit, so report them all.
    const final = state;
    const unmatched = this.goal.conditions.filter(
      (condition) => final.matches(condition, Substitution.EMPTY).next().done === true,
    );
    return Object.freeze({
      kind: "goalNotSatisfied",
      missing: Object.freeze(unmatched.length === 0 ? [...this.goal.conditions] : unmatched),
    });
  }

  /** Structural equality over steps, goal, and total cost. */
  equals(other: Plan): boolean {
    return (
      this === other ||
      (this.totalCost.equals(other.totalCost) &&
        this.goal.equals(other.goal) &&
        this.steps.length === other.steps.length &&
        this.steps.every((step, i) => step.equals(other.steps[i])))
    );
  }

  /** `GetAxe → ChopLog(oak3)`, or `∅ (goal already satisfied)`; for logging, not parsing. */
  toString(): string {
    return this.isEmpty ? "∅ (goal already satisfied)" : this.steps.map(String).join(" → ");
  }
}

import type { State } from "../fact_store/state.js";
import type { Fact, GroundFact } from "../unification/fact.js";
import { type Result } from "../unification/result.js";
import { type Constant, TermError } from "../unification/term.js";
import { Cost } from "./cost.js";
import type { Goal } from "./goal.js";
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
export declare class PlanStep {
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
    private constructor();
    /** Builds a step, copying every array; fails only when the name is empty or whitespace. */
    static create(options: PlanStepOptions): Result<PlanStep, TermError>;
    /** Structural equality over every component. */
    equals(other: PlanStep): boolean;
    /** Reference notation: `ChopLog(oak3)`, or just the schema name when zero-arity. */
    toString(): string;
}
/**
 * The successful result of {@link Plan.simulate}: every state passed through, starting state
 * first, so `states.length === steps.length + 1` and `states` is never empty.
 */
export declare class SimulationTrace {
    /** Every state passed through, starting state first. */
    readonly states: ReadonlyArray<State>;
    private constructor();
    /** The last state reached: the state after every step applied. */
    get finalState(): State;
}
/**
 * The failure result of {@link Plan.simulate}: the first step whose preconditions did not hold,
 * the missing facts, and the states reached before it.
 */
export declare class SimulationFailure {
    /** The index, within {@link Plan.steps}, of the first step whose preconditions did not hold. */
    readonly failedStepIndex: number;
    /** The step that failed. */
    readonly failedStep: PlanStep;
    /** The preconditions of the failed step absent from the state reached just before it. */
    readonly missingPreconditions: ReadonlyArray<GroundFact>;
    /** The states reached before the failing step, starting state first; never empty. */
    readonly statesBeforeFailure: ReadonlyArray<State>;
    private constructor();
}
/**
 * The answer {@link Plan.validate} gives: valid, or invalid with the first-failure detail. A
 * union rather than an error type: "invalid" is an expected, successful answer, and the shape
 * makes illegal combinations (a goal failure carrying a step index) unrepresentable.
 */
export type PlanValidity = {
    readonly kind: "valid";
} | {
    readonly kind: "preconditionsNotMet";
    /** The index of the first step whose preconditions failed. */
    readonly firstFailingStep: number;
    /** The missing ground preconditions of that step; never empty. */
    readonly missing: ReadonlyArray<GroundFact>;
} | {
    readonly kind: "goalNotSatisfied";
    /**
     * Every goal condition with no individual match in the final state, or, when each matches
     * but the conjunction still fails, every goal condition; never empty.
     */
    readonly missing: ReadonlyArray<Fact>;
};
/**
 * A returned plan: ground {@link PlanStep}s in execution order, the {@link Goal} they achieve,
 * and the total cost. An empty plan is legal: the goal already held in the initial state.
 */
export declare class Plan {
    /** The plan's steps, in execution order. */
    readonly steps: ReadonlyArray<PlanStep>;
    /** The goal this plan achieves. */
    readonly goal: Goal;
    /** The total cost of applying every step. */
    readonly totalCost: Cost;
    private constructor();
    /** Builds a plan from its steps (copied), the goal they achieve, and their total cost. */
    static create(steps: Iterable<PlanStep>, goal: Goal, totalCost: Cost): Plan;
    /** True when the goal was already satisfied and no step was needed. */
    get isEmpty(): boolean;
    /**
     * Folds `State.apply` over the steps after checking each step's preconditions as ground
     * membership. Succeeds with every state passed through (starting state first), or fails with
     * the first step whose preconditions did not hold. Never mutates `initial` or this plan.
     */
    simulate(initial: State): Result<SimulationTrace, SimulationFailure>;
    /**
     * Checks this plan against a current, possibly drifted `current` state without building a
     * trace: walks the steps like {@link Plan.simulate}, then checks the goal against the final
     * state, since a goal condition resolved against the original initial state can drift false
     * while every step still executes. Never mutates its inputs.
     */
    validate(current: State): PlanValidity;
    /** Structural equality over steps, goal, and total cost. */
    equals(other: Plan): boolean;
    /** `GetAxe → ChopLog(oak3)`, or `∅ (goal already satisfied)`; for logging, not parsing. */
    toString(): string;
}

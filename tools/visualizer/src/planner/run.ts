import { planner } from "planter";
import { factView, readGoal, readWorld, stateView } from "./load.ts";
import { createRecorder } from "./trace.ts";
import type { DiagnosticsView, FalseLimitView, RunInput, RunResult, StepView } from "./views.ts";

/** The library's own default iteration limit. */
export const DEFAULT_MAX_ITERATIONS = 20_000;

/**
 * Plans one goal in one world: text and options in, plain data out. Pure, apart from the clock the
 * planner reads for its diagnostics. The outcome is the planner's own and is never adjusted.
 */
export function run(input: RunInput): RunResult {
  const world = readWorld(input.world);
  if (!world.ok) return { kind: "worldErrors", errors: world.errors };
  const goal = readGoal(input.goal);
  if (!goal.ok) return { kind: "goalErrors", errors: goal.errors };
  const recorder = createRecorder();
  const options = planner.PlannerOptions.create({
    maxIterations: input.options.maxIterations,
    maxPlanLength: input.options.maxPlanLength ?? undefined,
    // Not the library's default: `backward` is the search whose events the search view draws.
    strategy: planner.PlanningStrategy.backward({
      maxSelectionRevisits: input.options.maxSelectionRevisits ?? undefined,
      branchOverTiedConditions: input.options.branchOverTiedConditions,
    }),
    observer: recorder.observe,
  });
  if (!options.ok) return { kind: "optionsError", message: options.error.message };

  const { state, schemas } = world.document;
  const outcome = planner.plan(state, schemas, goal.goal, options.value);
  const diagnostics = diagnosticsView(outcome.diagnostics);
  if (outcome.kind === "failure") {
    const { ungrounded, refusal } = outcome;
    return {
      kind: "failure",
      failureKind: outcome.failureKind,
      ungrounded:
        ungrounded === undefined
          ? null
          : { operator: ungrounded.schemaName, symbol: ungrounded.offendingSymbol },
      falseLimit: outcome.breach === undefined ? null : falseLimitView(outcome.breach),
      impossibleBy: outcome.impossibleBy === undefined ? null : String(outcome.impossibleBy),
      refusedNumbers:
        refusal?.reason.kind === "numbers" ? { operator: refusal.operator ?? null } : null,
      initial: stateView(state),
      diagnostics,
      search: recorder.trace(),
    };
  }

  const trace = outcome.plan.simulate(state);
  if (!trace.ok) {
    // The planner's contract is that its plans execute, so this is a bug and not an outcome.
    throw new Error(`Planner bug: step ${trace.error.failedStep} does not apply`);
  }
  return {
    kind: "success",
    steps: outcome.plan.steps.map(stepView),
    states: trace.value.states.map(stateView),
    totalCost: outcome.plan.totalCost.value,
    diagnostics,
    search: recorder.trace(),
  };
}

function falseLimitView({ limit, facts, stepIndex, step }: planner.LimitBreach): FalseLimitView {
  return {
    limit: String(limit),
    facts: facts.map(factView),
    after:
      stepIndex === undefined || step === undefined
        ? null
        : { number: stepIndex + 1, step: step.toString() },
  };
}

function stepView(step: planner.PlanStep): StepView {
  return {
    text: step.toString(),
    operator: step.schemaName,
    args: step.arguments.map(String),
    cost: step.cost.value,
    needs: step.preconditions.map(factView),
    adds: step.addList.map(factView),
    drops: step.deleteList.map(factView),
  };
}

function diagnosticsView(diagnostics: planner.PlanningDiagnostics): DiagnosticsView {
  return {
    nodesExpanded: diagnostics.nodesExpanded,
    nodesCreated: diagnostics.nodesCreated,
    elapsedMs: diagnostics.elapsedMs,
    closestGoalSet: diagnostics.closestGoalSet.map(factView),
    closestPartialPlanLength: diagnostics.closestPartialPlanLength,
    planLengthBoundPruned: diagnostics.planLengthBoundPruned,
  };
}

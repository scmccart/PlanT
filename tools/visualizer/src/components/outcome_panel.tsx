import { ChevronDownIcon } from "lucide-react";
import { type ReactElement, type ReactNode, useState } from "react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";
import type { FinishedRun } from "../hooks/use_planner.ts";
import type { DiagnosticsView, FalseLimitView, NoPlanFound } from "../planner/views.ts";
import type { Preset } from "../worlds/lumberjack/presets.ts";
import { FactList } from "./fact_list.tsx";

/** What the planner returned, in words. */
export function OutcomePanel({
  run,
  stale,
  running,
  cancelled,
  preset,
}: {
  readonly run: FinishedRun | null;
  /** Whether the world, goal, or options have changed since the run. */
  readonly stale: boolean;
  readonly running: boolean;
  readonly cancelled: boolean;
  /** The preset whose notes apply to the current inputs, if any. */
  readonly preset: Preset | null;
}): ReactElement {
  return (
    <section aria-label="Outcome" className="space-y-3">
      <div aria-live="polite" className="space-y-3">
        {running ? <p>Planning. You can keep editing, or cancel.</p> : null}
        {cancelled ? <p>Cancelled. Nothing was planned, and you can plan again.</p> : null}
        {run === null ? (
          running || cancelled ? null : (
            <p className="text-muted-foreground">
              Enter a goal, or try one from the list, to see a plan.
            </p>
          )
        ) : (
          <div className="space-y-2">
            <p className="flex flex-wrap items-center gap-2 text-muted-foreground">
              <span>
                For the goal <code className="font-mono text-foreground">{run.input.goal}</code>
              </span>
              {stale ? (
                <Badge variant="outline" className="border-marker text-marker">
                  Out of date
                </Badge>
              ) : null}
            </p>
            {stale ? (
              <p>The world, goal, or options have changed. Plan again to bring this up to date.</p>
            ) : null}
            <Settled run={run} />
          </div>
        )}
      </div>
      {preset?.lookFor === undefined ? null : <LookFor {...preset.lookFor} />}
    </section>
  );
}

function Settled({ run }: { readonly run: FinishedRun }): ReactElement {
  const { settled } = run;
  if (settled.kind === "crashed") {
    return (
      <Problem title="Planning stopped because of a fault in the tool">
        <code className="font-mono">{settled.message}</code>
      </Problem>
    );
  }
  const { result } = settled;
  switch (result.kind) {
    case "success":
      return (
        <div>
          <p className="font-heading text-2xl font-semibold">
            {result.steps.length === 0
              ? "No steps are needed"
              : `${result.steps.length} ${result.steps.length === 1 ? "step" : "steps"}, total cost ${result.totalCost}`}
          </p>
          <p className="text-muted-foreground">
            {result.steps.length === 0
              ? "The goal is already true in this world."
              : effort(result.diagnostics)}
          </p>
        </div>
      );
    case "failure":
      return <NoPlan failure={result} />;
    case "optionsError":
      return <Problem title="The planner rejected the options">{result.message}</Problem>;
    case "worldErrors":
      return <Problem title="The world does not load">Nothing was planned.</Problem>;
    case "goalErrors":
      return <Problem title="The goal does not load">Nothing was planned.</Problem>;
  }
}

function Problem({
  title,
  children,
}: {
  readonly title: string;
  readonly children: ReactNode;
}): ReactElement {
  return (
    <Alert variant="destructive">
      <AlertTitle>{title}</AlertTitle>
      <AlertDescription>{children}</AlertDescription>
    </Alert>
  );
}

function effort({ nodesExpanded, nodesCreated, elapsedMs }: DiagnosticsView): string {
  const time = elapsedMs < 1 ? "under 1 ms" : `${Math.round(elapsedMs).toLocaleString("en")} ms`;
  const nodes = nodesExpanded === 1 ? "node" : "nodes";
  return `The search expanded ${nodesExpanded.toLocaleString("en")} ${nodes} and created ${nodesCreated.toLocaleString("en")} in ${time}.`;
}

function reason(failure: NoPlanFound): string {
  switch (failure.failureKind) {
    case "searchExhausted":
      return "It ran out of possibilities it could try.";
    case "iterationLimitReached":
      return "It reached the iteration limit. A higher limit gives it longer.";
    case "nodeLimitReached":
      return "It reached the limit on the nodes a search may create, so it stopped before it had tried everything.";
    case "ungroundPlanStep":
      return failure.ungrounded === null
        ? "Every plan it found left a value open."
        : `Every plan it found left a value open: ${failure.ungrounded.symbol} in ${failure.ungrounded.operator}. Name that value in the goal, or add a fact that supplies it.`;
    default:
      return "The planner gave no further reason.";
  }
}

/** Whether a limit stopped the search before it had tried everything. */
function stoppedAtLimit({ failureKind }: NoPlanFound): boolean {
  return failureKind === "iterationLimitReached" || failureKind === "nodeLimitReached";
}

/** A world whose own facts or operators break a limit it states. The search is not to blame. */
function FalseLimit({ falseLimit }: { readonly falseLimit: FalseLimitView }): ReactElement {
  const { limit, facts, after } = falseLimit;
  return (
    <div className="space-y-2">
      <p className="font-heading text-2xl font-semibold">A limit in the world is false</p>
      <p>
        The world states <code className="font-mono">{limit}</code>, but{" "}
        {after === null
          ? "its own facts break it."
          : `the plan found breaks it after step ${after.number}, ${after.step}, so the plan is not shown.`}{" "}
        <code className="font-mono">limitBroken</code>
      </p>
      <div className="space-y-1.5">
        <h3 className="font-medium">These hold together, and the limit says they cannot</h3>
        <FactList facts={facts} label="Facts that break the limit" />
      </div>
      <p>Correct the limit, the facts, or the operators, and plan again.</p>
    </div>
  );
}

/** A goal that a limit rules out. Nothing was searched, and no other strategy finds a plan. */
function RuledOut({ limit }: { readonly limit: string }): ReactElement {
  return (
    <div className="space-y-2">
      <p className="font-heading text-2xl font-semibold">A limit rules this goal out</p>
      <p>
        The world states <code className="font-mono">{limit}</code>, and the goal asks for more than
        that at once. If the limit is true, no plan exists under any strategy, so the planner did
        not search. <code className="font-mono">searchExhausted</code>
      </p>
    </div>
  );
}

/** A world or goal with comparisons or sums. Nothing was searched, and the default can plan it. */
function RefusedNumbers({ operator }: { readonly operator: string | null }): ReactElement {
  return (
    <div className="space-y-2">
      <p className="font-heading text-2xl font-semibold">This tool cannot plan with numbers</p>
      <p>
        {operator === null ? (
          "The goal compares numbers."
        ) : (
          <>
            The operator <code className="font-mono">{operator}</code> compares or computes numbers.
          </>
        )}{" "}
        This tool always searches backward, and the <code className="font-mono">backward</code>{" "}
        strategy refuses that before it searches.{" "}
        <code className="font-mono">strategyCannotHandleModel</code>
      </p>
      <p>
        The library’s default strategy, <code className="font-mono">forward</code>, plans with
        comparisons and sums. Call it from code to plan this goal.
      </p>
    </div>
  );
}

function NoPlan({ failure }: { readonly failure: NoPlanFound }): ReactElement {
  const [open, setOpen] = useState(false);
  const { diagnostics } = failure;
  if (failure.falseLimit !== null) return <FalseLimit falseLimit={failure.falseLimit} />;
  if (failure.impossibleBy !== null) return <RuledOut limit={failure.impossibleBy} />;
  if (failure.refusedNumbers !== null) return <RefusedNumbers {...failure.refusedNumbers} />;
  return (
    <div className="space-y-2">
      <p className="font-heading text-2xl font-semibold">This search found no plan</p>
      <p>
        {reason(failure)} <code className="font-mono">{failure.failureKind}</code>
      </p>
      {stoppedAtLimit(failure) ? (
        <p>
          This tool always searches backward. Another strategy, such as the library’s default, which
          searches forward, may find a plan for this goal.
        </p>
      ) : null}
      <p className="text-muted-foreground">
        {effort(diagnostics)}
        {diagnostics.planLengthBoundPruned ? " Some plans were cut off as too long." : null}
      </p>
      {diagnostics.closestGoalSet.length === 0 ? null : (
        <div className="space-y-1.5">
          <h3 className="font-medium">
            The closest it came, with {diagnostics.closestPartialPlanLength}{" "}
            {diagnostics.closestPartialPlanLength === 1 ? "step" : "steps"} worked out, still needed
          </h3>
          <FactList facts={diagnostics.closestGoalSet} label="Conditions still needed" />
        </div>
      )}
      <Collapsible open={open} onOpenChange={setOpen}>
        <CollapsibleTrigger asChild>
          <Button variant="link" className="h-auto p-0">
            A plan may still exist. Why the planner can miss one
            <ChevronDownIcon aria-hidden="true" className={open ? "rotate-180" : undefined} />
          </Button>
        </CollapsibleTrigger>
        <CollapsibleContent className="max-w-prose space-y-2 pt-2">
          <p>
            This search works backward from the goal. At each point it picks one open condition and
            makes the operator that supplies it the last step still to be placed. If that step
            removes something another condition needs, the branch ends, and the planner does not go
            back to try the conditions in a different order.
          </p>
          <p>
            So a goal can be possible and still get this answer. Three things to try: plan the
            conditions one at a time, leave out a “drops” the world does not depend on, or add a
            second operator that supplies the condition.
          </p>
          <p className="text-muted-foreground">
            The full account is under “Completeness Boundary” in docs/designs/planner.md.
          </p>
        </CollapsibleContent>
      </Collapsible>
    </div>
  );
}

function LookFor({ note, validPlan }: NonNullable<Preset["lookFor"]>): ReactElement {
  return (
    <Alert className="border-l-4 border-l-marker">
      <AlertTitle>What to look for</AlertTitle>
      <AlertDescription className="max-w-prose space-y-2">
        <p>{note}</p>
        {validPlan === undefined ? null : (
          <div>
            <p>A valid plan costing {validPlan.cost}:</p>
            <ol
              aria-label="A valid plan"
              className="mt-1 list-decimal pl-6 font-mono text-foreground sm:columns-2"
            >
              {validPlan.steps.map((step) => (
                <li key={step}>{step}</li>
              ))}
            </ol>
          </div>
        )}
      </AlertDescription>
    </Alert>
  );
}

# Tutorial 05: The Execution Loop

**This tutorial's code**: [`examples/Planter.Examples.Firewood/Program.cs`](../../../dotnet/examples/Planter.Examples.Firewood/Program.cs)
— the same example as [Tutorials 02](02-costs.md) and [03](03-candidate-ordering.md); this
tutorial covers its `Simulate` and `Validate` calls at the bottom of the file.

Planter does not execute plans. A `Plan` is a value — an ordered list of ground operator
instances — and what happens next (running each step against the real world, deciding when to
replan) is entirely the host's job (see
[`docs/designs/planner.md` § Plan Output and Execution](../../designs/planner.md#plan-output-and-execution)
and [GOAP § Integration with Finite State Machines](../../reference/goap.md#integration-with-finite-state-machines)
for the standard shape of that loop). Two helper methods on `Plan` support it.

## `Simulate`: what the plan *would* do

```csharp
var simulationResult = plan.Simulate(world);
```

`Simulate` applies the plan's effects step by step against a given starting state and returns
every intermediate state reached — useful for debugging a plan before running it for real, or for
a UI preview ("here's what the world looks like after each step"). It never touches the live
world; it's pure computation over immutable values.

`Simulate` returns a `Result<SimulationTrace, SimulationFailure>`. It can fail even for a plan the
planner itself just returned, if you simulate it against a *different* state than the one it was
planned from — the failure names the step whose preconditions weren't met, which ground
preconditions were missing, and every state reached up to that point:

```csharp
if (!simulationResult.IsSuccess)
{
    var simulationFailure = simulationResult.Error;
    Console.Error.WriteLine(
        $"Simulation failed at step {simulationFailure.FailedStepIndex} ('{simulationFailure.FailedStep}'); "
        + $"missing [{string.Join(", ", simulationFailure.MissingPreconditions)}].");
    return 1;
}
```

On success, `simulationResult.Value.States` holds the starting state followed by one state per
completed step — walk it to see the world evolve, or check `simulationResult.Value.Final` against
the goal (`goal.IsSatisfiedBy(...)`) as a soundness check.

## `Validate`: has the world drifted?

```csharp
var validity = plan.Validate(currentState);
```

`Validate` is the **replan signal**. It checks whether the plan's preconditions still hold against
a *current* state — which may not be the state the plan was built from, because time has passed
and the world may have changed. `PlanValidity.IsValid` is `false` for exactly two reasons,
distinguished by `PlanInvalidityKind`:

- **`PreconditionsNotMet`** — some step's ground preconditions no longer hold in the state reached
  so far; `FirstFailingStepIndex` names which step.
- **`GoalNotSatisfied`** — every step *would* still execute cleanly, but the plan's own goal
  no longer holds in the resulting state. This happens when a goal condition was resolved directly
  against the original initial state (a "protected" condition, in the design's terms) and nothing
  in the plan re-establishes it — so it can go stale even though every step still runs.

Both are answers, not errors — `Validate` never throws; a `false` `IsValid` is exactly the signal
a host uses to trigger replanning rather than blindly executing a plan that's no longer valid.

The Firewood example demonstrates this by removing `axeAvailable` from the world *after* the plan
was built (simulating time passing and something consuming the axe), then validating against that
drifted state:

```csharp
var driftedWorld = world.Remove(new GroundFact("axeAvailable"));
var validity = plan.Validate(driftedWorld);

Console.WriteLine(
    validity.IsValid
        ? "Validate: plan still valid against the current state."
        : $"Validate: plan is STALE — {validity.Kind} at step {validity.FirstFailingStepIndex}, "
            + $"missing [{string.Join(", ", validity.MissingConditions)}]. Replan.");
```

Because `GetAxe`'s precondition `axeAvailable` no longer holds, `Validate` reports
`PreconditionsNotMet` at step 0 — exactly the drift a host's execution loop is meant to catch
before it wastes effort executing a plan doomed to fail partway through.

## The loop, put together

A host's execution loop, in shape:

1. Call `Planner.Plan` for the current goal; on success, get a `Plan`.
2. Before (or periodically during) execution, call `plan.Validate(currentState)`.
3. If `IsValid`, execute the next step and update `currentState` with its effects (or re-observe
   the real world, if it's not purely simulation-driven).
4. If not `IsValid`, discard the plan and call `Planner.Plan` again against the current state and
   goal — a fresh plan, accounting for whatever changed. This is the same *goal drift* concern
   `GoalNotSatisfied` exists to catch: the world moved out from under a protected condition the
   plan was relying on.
5. Repeat until the goal holds or the host decides to give up (see
   [Tutorial 04](04-performance-controls.md) for what "give up" looks like as a `PlanningFailure`).

`Simulate` is the tool for previewing this loop's steps without live effects; `Validate` is the
tool for deciding, at any point, whether the loop should keep going or replan.

## Run it

```bash
dotnet run --project dotnet/examples/Planter.Examples.Firewood
```

The tail of the output shows the simulated intermediate states, then the `Validate` call against
the drifted world reporting `PreconditionsNotMet`.

## Where to go next

- [Tutorial 06: Numbers](06-numbers.md) — operators that count health and ammunition, and what a
  drifted number does to a plan.
- [`docs/designs/planner.md`](../../designs/planner.md) — the full design behind everything in
  this series.
- [`docs/reference/`](../../reference/) — the underlying theory (GOAP, STRIPS, unification) for
  deeper background independent of this implementation.
- [`examples/Planter.Examples.BlocksWorld`](../../../dotnet/examples/Planter.Examples.BlocksWorld) and
  [`examples/Planter.Examples.Kettle`](../../../dotnet/examples/Planter.Examples.Kettle) — two more worked
  domains to read once the core loop feels familiar.

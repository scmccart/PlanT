# Tutorial 01: First Plan

**This tutorial's code**: [`examples/Planter.Examples.QuickStart/Program.cs`](../../../dotnet/examples/Planter.Examples.QuickStart/Program.cs)
(the same code as [Quick Start](../quick-start.md) — this tutorial walks through it more slowly).

## The scenario

One mature oak tree, one axe, and the goal of having firewood:

```text
Facts:   mature(oak), axeAvailable
Goal:    hasFirewood
```

Three operators connect the world to the goal:

```text
GetAxe        pre: axeAvailable        add: hasAxe
ChopLog(?tree) pre: mature(?tree), hasAxe   add: log(?tree)   delete: mature(?tree)
MakeFirewood(?log) pre: log(?log)      add: hasFirewood
```

## Step by step

1. **Build the world.** `State.From([...])` takes an array of ground facts and builds an immutable
   state. There is no `hasFirewood` fact yet — the whole point is to find a way to make it true.

2. **Register the operators.** `SchemaSet.Create` takes the three `OperatorSchema` values and
   validates them as a set: every effect variable must be bound by a parameter or precondition,
   and no two schemas may share a name/arity signature. This is where a malformed domain gets
   caught — before any goal is even stated. See
   [Tutorial 04](04-performance-controls.md) and the `FailurePaths` example for what a rejected
   registration looks like.

3. **State the goal.** `Goal.Of(new Fact("hasFirewood"))` — a single-fact conjunction. See
   [Concepts § Goals as existential conjunctions](../concepts.md#goals-as-existential-conjunctions)
   for the general case.

4. **Call `Planner.Plan`.** The default search runs forward from the world:
   - First it works out every step that could ever apply. `axeAvailable` holds, so `GetAxe` can
     apply, and then `hasAxe` can hold. `mature(?tree)` matches the fact `mature(oak)`, binding
     `?tree ↦ oak`, so `ChopLog(oak)` can apply, and then `log(oak)` can hold. That makes
     `MakeFirewood(oak)` possible, and it adds `hasFirewood`.
   - Then it searches from the start state. The only step that applies there is `GetAxe`. From the
     state after it, `ChopLog(oak)` applies, and from the state after that, `MakeFirewood(oak)`.
   - The goal holds in that last state, and no cheaper route reaches it — solution found.

   Matching a precondition against a fact is what turns `ChopLog(?tree)` into the plan's
   `ChopLog(oak)`. See [Concepts § Unification](../concepts.md#unification-the-binding-mechanism).
   A call can also search backward from the goal: see
   [Concepts § Choosing the search](../concepts.md#choosing-the-search).

5. **Read the result.** `Planner.Plan` returns a `Result` — match `IsSuccess` before touching
   `.Value`, exactly like `SchemaSet.Create`'s result. On success, `result.Value.Plan` is the
   ordered list of ground operator instances; `plan.TotalCost.Value` is the sum of each step's
   cost (see [Tutorial 02](02-costs.md) for how costs are assigned).

## Run it

```bash
dotnet run --project dotnet/examples/Planter.Examples.QuickStart
```

Expected output:

```text
Plan: GetAxe → ChopLog(oak) → MakeFirewood(oak)
Total cost: 3
```

## Where to go next

- [Tutorial 02: Costs](02-costs.md) — static vs. computed costs, and why the default plan above
  costs exactly 3.
- [Concepts](../concepts.md) — if any term here (fact, unification, strategy) needs more
  grounding before you move on.

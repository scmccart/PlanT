# Tutorial 02: Costs

**This tutorial's code**: [`examples/Planter.Examples.Firewood/Program.cs`](../../../dotnet/examples/Planter.Examples.Firewood/Program.cs)
— the planner design's worked trace ([`docs/designs/planner.md` § Worked Trace](../../designs/planner.md#worked-trace)),
run through the real planner.

In [Tutorial 01](01-first-plan.md), every operator defaulted to cost 1, so a 3-step plan cost 3.
Real domains usually want costs that reflect effort, time, or distance. Planter supports two kinds.

## Static costs

An `OperatorSchema` takes a `cost` parameter of type `ActionCost`. `StaticCost` is the simple case
— a fixed number, independent of bindings or state:

```csharp
var getAxe = new OperatorSchema(
    "GetAxe",
    parameters: [],
    preconditions: [new Fact("axeAvailable")],
    addList: [new Fact("hasAxe")],
    deleteList: [],
    cost: new StaticCost(new Cost(2)));
```

The Firewood example assigns `GetAxe = 2`, `ChopLog = 4`, `MakeFirewood = 1` — the exact numbers
from the design doc's worked trace. Run it, and the plan's total cost is `2 + 4 + 1 = 7`, matching
the design's hand-worked trace exactly. `Cost` values must be non-negative, because every search assumes
it.

Costs decide which plan you get, and how surely depends on the
[strategy](../concepts.md#choosing-the-search). The default, `forward`, returns the cheapest plan there
is. `forwardFast` and `backward` prefer cheap plans and can return a dearer one. The Firewood example
names `backward`, because [Tutorial 03](03-candidate-ordering.md) uses a setting of that strategy.

## Computed costs

`ComputedCost` takes a host function `(StepArguments arguments, State state) -> Cost` instead of a
fixed number — useful when cost depends on *which* object the step is about (distance to `?tree`,
weight of `?log`). Ask for an argument by its parameter's name, without the `?`, or by position with
`At(0)`:

```csharp
var distances = new Dictionary<Constant, double>
{
    [Constant.Of("oak3")] = 2,
    [Constant.Of("birch7")] = 9,
};

var chopCost = new ComputedCost((arguments, state) =>
    arguments.Get("tree").KnownValue is { } tree
        ? new Cost(distances[tree])
        : new Cost(2)); // not yet known: the least any tree could cost
```

`state` is always the start state of the call, never a state part-way through a plan. So a step with
the same arguments has one price for the whole call.

**When it is called** depends on the strategy:

- **`forward` and `forwardFast`** ask once for each step that could be part of a plan, before they
  search. Every argument is known. They ask about steps that end up in no plan, so the function must
  give an answer for any object that a parameter can match.
- **`backward`** asks twice about each step. It first asks when it adds the operator to a plan it is
  building, and some arguments may not be known yet (`KnownValue` is `null`). Return the *least* the
  step could cost then. That number only steers the search: one that is too high can discard a cheaper
  plan. It asks again when the plan is complete and every argument is known, and that second value is
  the step's cost in the plan and in `Plan.TotalCost`.

A function that handles an unknown argument works under every strategy. The function must give the
same answer whenever it is asked about the same arguments and state. The full contract is in
[`docs/designs/planner.md` § Operator Schemas](../../designs/planner.md#operator-schemas).

## Reading the diagnostics

The Firewood example also prints `diagnostics.NodesExpanded` — how many search nodes the planner
popped and expanded to find the plan. This is the same `PlanningDiagnostics` value attached to
both successes and failures; [Tutorial 04](04-performance-controls.md) covers reading it when
planning *doesn't* succeed.

## Run it

```bash
dotnet run --project dotnet/examples/Planter.Examples.Firewood
```

Expected: a 3-step plan (`GetAxe`, `ChopLog(oak3)`, `MakeFirewood(oak3)`) at total cost 7, plus the
simulate/validate output covered in [Tutorial 05](05-execution-loop.md).

## Where to go next

- [Tutorial 03: Candidate Ordering](03-candidate-ordering.md) — the Firewood domain has *two*
  mature trees; this tutorial covers how the example steers the search to chop `oak3`.

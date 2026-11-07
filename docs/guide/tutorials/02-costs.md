# Tutorial 02: Costs

**This tutorial's code**: [`examples/PlanT.Examples.Firewood/Program.cs`](../../../dotnet/examples/PlanT.Examples.Firewood/Program.cs)
— the planner design's worked trace ([`docs/designs/planner.md` § Worked Trace](../../designs/planner.md#worked-trace)),
run through the real planner.

In [Tutorial 01](01-first-plan.md), every operator defaulted to cost 1, so a 3-step plan cost 3.
Real domains usually want costs that reflect effort, time, or distance. PlanT supports two kinds.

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
the design's hand-worked trace exactly. `Cost` values must be non-negative, which keeps the search well behaved and
the plans it returns near-optimal rather than guaranteed optimal (see [`docs/designs/planner.md` § Operator Schemas](../../designs/planner.md#operator-schemas)).

## Computed costs

`ComputedCost` takes a host function `(Substitution bindings, State state) -> Cost` instead of a
fixed number — useful when cost depends on *which* object got bound (distance to `?tree`, weight
of `?log`, current inventory in `state`). This is unit-test territory, not corpus territory (the
JSON scenario format can't carry a host delegate — see
[`corpus/FORMAT.md`](../../../corpus/FORMAT.md), `cost`
field), so there's no runnable example for it here; the contract is what matters:

**The two-phase contract.** A computed cost function is called *twice* per step:

1. **At regress time**, when the operator is first added to the candidate plan. Some of its
   variables may still be unbound at this point — regression discovers the operator before
   resolving its preconditions against the initial state. A cost function should return a
   *lower-bound estimate* here, so the search orders branches sensibly. This estimate only
   steers the search and is never re-validated against the ground cost: an estimate above the
   ground cost can discard a cheaper plan, so keep it a true lower bound.
2. **At solution extraction**, once every variable is ground. This second value is what's reported
   as the step's actual cost and rolled into `Plan.TotalCost`.

`StaticCost` ignores both bindings and state, so it behaves identically both times — the two-phase
distinction only matters once you write a `ComputedCost`. The full contract, including a subtlety
about looking up a schema's own parameters by variable identity after standardize-apart renames
them, is in [`docs/designs/planner.md` § Operator Schemas](../../designs/planner.md#operator-schemas)
(the paragraph beginning "Note for cost-function authors").

## Reading the diagnostics

The Firewood example also prints `diagnostics.NodesExpanded` — how many search nodes the planner
popped and expanded to find the plan. This is the same `PlanningDiagnostics` value attached to
both successes and failures; [Tutorial 04](04-performance-controls.md) covers reading it when
planning *doesn't* succeed.

## Run it

```bash
dotnet run --project dotnet/examples/PlanT.Examples.Firewood
```

Expected: a 3-step plan (`GetAxe`, `ChopLog(oak3)`, `MakeFirewood(oak3)`) at total cost 7, plus the
simulate/validate output covered in [Tutorial 05](05-execution-loop.md).

## Where to go next

- [Tutorial 03: Candidate Ordering](03-candidate-ordering.md) — the Firewood domain has *two*
  mature trees; this tutorial covers how the example pins the search to chop `oak3` deterministically.

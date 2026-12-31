# Planter for .NET (0.4.0)

The `Planter` package targets **`net10.0`** only. It has no runtime package dependencies. The language loader and writer are in the same package, under the `Planter.Language` namespace.

## Install

The package is on nuget.org from version 0.4.0 on, and needs no token.

```bash
dotnet add package Planter --version 0.4.0
```

Earlier versions are only on the GitHub Packages NuGet feed for `scmccart`, which requires a GitHub personal access token with the `read:packages` scope even though the repository is public:

```bash
dotnet nuget add source "https://nuget.pkg.github.com/scmccart/index.json" \
  --name "GitHub" \
  --username "<your-github-username>" \
  --password "<a-token-with-read:packages>" \
  --store-password-in-clear-text
```

Don't commit the token. In CI, add the source in a step that reads the token from a secret. Every .NET release also attaches its `.nupkg` files to the GitHub Release `dotnet-v0.4.0`, for a local feed.

`Planter.Storage` and `Planter.Storage.Files` (a persistence port and its file adapter) ship at the same version. Most hosts don't need them.

## Namespaces

```csharp
using Planter.Language;  // DocumentLoader, DocumentWriter, Document, NamedGoal, LoadErrors, LoadError
using Planter.Planning;  // Planner, PlannerOptions, PlanningFailureKind, SearchEvent
using Planter.Plans;     // Plan, PlanStep, PlanValidity, SimulationTrace, SimulationFailure
using Planter.Terms;     // GroundFact, Fact, Constant
```

Every fallible call returns `Planter.Result<TValue, TError>`: check `IsSuccess`, then read `Value` or `Error`. `Match(onSuccess, onFailure)` is the other way off it.

## Load, and handle load errors

`DocumentLoader.Load(string)` returns `Result<Document, LoadErrors>`.

```csharp
var text = """
    axeAvailable.
    mature(oak).

    operator GetAxe cost 2
        needs axeAvailable
        adds hasAxe.

    operator ChopLog(?tree) cost 4
        needs mature(?tree), hasAxe
        adds log(?tree)
        drops mature(?tree).

    operator MakeFirewood(?log)
        needs log(?log)
        adds hasFirewood.

    firewood ?- hasFirewood.

    """;

var loaded = DocumentLoader.Load(text);
if (!loaded.IsSuccess)
{
    // LoadErrors: a Phase (Syntax or Semantic) and one or more LoadError values.
    foreach (var error in loaded.Error)
    {
        // error.Kind.Name() is the design's name, such as "nonGroundFact".
        Console.Error.WriteLine($"{error.Kind.Name()} at {error.Line}:{error.Column}: {error.Message}");
    }

    return 1;
}

var document = loaded.Value;
```

`LoadErrors` is a list (`Count`, an indexer, `foreach`) with a `Phase`. Each `LoadError` has `Kind` (a `LoadErrorKind` enum, such as `LoadErrorKind.NonGroundFact`), `Line`, `Column`, `Position`, and `Message`. `Kind.Name()` gives the camel-case name the language design uses. `ToString()` gives the whole error on one line:

```csharp
var broken = DocumentLoader.Load("mature(?tree).");
if (!broken.IsSuccess)
{
    var first = broken.Error[0];
    Console.WriteLine($"{broken.Error.Phase}: {first.Kind.Name()} at {first.Line}:{first.Column}");
    Console.WriteLine(first); // the kind, position, and message as one line
}
```

prints

```text
Syntax: nonGroundFact at 1:8
nonGroundFact at 1:8: A fact must be ground, but it holds the variable '?tree'.
```

## Plan for a named goal

A `Document` has `State`, `Schemas`, and `Goals` (each a `NamedGoal` with a nullable `Name` and a `Goal`). `Planner.Plan(state, schemas, goal, options, cancellationToken)` returns `Result<PlanningSuccess, PlanningFailure>`.

```csharp
var namedGoal = document.Goals.Single(g => g.Name == "firewood");

var result = Planner.Plan(
    document.State,
    document.Schemas,
    namedGoal.Goal,
    new PlannerOptions { Timeout = TimeSpan.FromSeconds(1) });
```

`PlannerOptions` is a record with `init` properties: `MaxIterations` (default 20,000 nodes expanded; `null` for none), `MaxNodesCreated` (default 200,000 nodes created; `null` for none), `MaxGroundSteps` (default 500,000 steps a forward search may list; `null` for none), `Timeout`, `MaxPlanLength`, `Strategy`, `TimeProvider`, and `Observer`. `Strategy` is `PlanningStrategy.Forward` (the default), `PlanningStrategy.ForwardFast`, or `PlanningStrategy.Backward`. The last is a record with settings of its own: `PlanningStrategy.Backward with { MaxSelectionRevisits = 0 }`, and `Heuristic`, `CandidateOrdering`, and `BranchOverTiedConditions`. Pass a `CancellationToken` as the last argument to stop a search from outside. A cancelled search returns a `Cancelled` failure; it doesn't throw.

## Read the plan or the failure

```csharp
if (!result.IsSuccess)
{
    var failure = result.Error;
    var d = failure.Diagnostics;
    Console.Error.WriteLine(failure.Kind switch
    {
        PlanningFailureKind.SearchExhausted => "This search found no plan.",
        PlanningFailureKind.IterationLimitReached
            or PlanningFailureKind.NodeLimitReached
            or PlanningFailureKind.GroundStepLimitReached
            or PlanningFailureKind.TimeoutReached
            or PlanningFailureKind.Cancelled => $"Stopped early: {failure.Kind}",
        PlanningFailureKind.StrategyCannotHandleModel => $"Wrong strategy: {failure.Refusal}",
        PlanningFailureKind.LimitBroken => $"False limit: {failure.Breach}",
        PlanningFailureKind.UngroundPlanStep => $"Unground step: {failure.Ungrounded}",
        _ => throw new InvalidOperationException($"Unknown failure kind {failure.Kind}"),
    });
    Console.Error.WriteLine(
        $"nodes {d.NodesExpanded}, elapsed {d.Elapsed}, closest goal set [{string.Join(", ", d.ClosestGoalSet)}]");
    return 1;
}

var plan = result.Value.Plan;
Console.WriteLine($"Plan: {plan} (cost {plan.TotalCost.Value}, nodes {result.Value.Diagnostics.NodesExpanded})");
foreach (var step in plan.Steps)
{
    // SchemaName and Arguments are what a host maps to its own actions.
    Console.WriteLine($"  {step.SchemaName}({string.Join(", ", step.Arguments)}) cost {step.Cost.Value}");
}
```

prints

```text
Plan: GetAxe → ChopLog(oak) → MakeFirewood(oak) (cost 7, nodes 3)
  GetAxe() cost 2
  ChopLog(oak) cost 4
  MakeFirewood(oak) cost 1
```

A C# `switch` over an enum can't be proven exhaustive, so the last arm throws for a kind added later. That would be a bug, not an expected failure. `PlanningDiagnostics` also has `NodesCreated`, `GroundSteps`, `ClosestPartialPlanLength`, and `PlanLengthBoundPruned`. `failure.Ungrounded`, `failure.Refusal`, and `failure.Breach` are each set only for their own kind. A `Plan` has `Steps`, `Goal`, `TotalCost`, and `IsEmpty` (true when the goal already held). Each `PlanStep` has `SchemaName`, `Arguments`, `Preconditions`, `AddList`, `DeleteList`, and `Cost`.

## Watch the search

`Observer` is an `Action<SearchEvent>` that gets each event as a `Backward` search runs. A forward search reports none. The skill's main page says what each event means and what an observer must not do.

```csharp
Planner.Plan(
    document.State,
    document.Schemas,
    namedGoal.Goal,
    new PlannerOptions
    {
        Timeout = TimeSpan.FromSeconds(1),
        Strategy = PlanningStrategy.Backward,
        Observer = searchEvent =>
        {
            switch (searchEvent)
            {
                case ConditionSelected selected:
                    Console.WriteLine($"node {selected.Node}: {selected.Condition}");
                    break;
                case CandidateRejected rejected:
                    Console.WriteLine($"node {rejected.Node}: rejected, {rejected.Reason}");
                    break;
            }
        },
    });
```

prints

```text
node 0: hasFirewood
node 1: log(?log#2)
node 2: hasAxe
node 3: axeAvailable
node 4: mature(?tree#3)
```

A number after `#` marks a fresh copy of an operator's variable.

Each event is a record derived from `SearchEvent` in `Planter.Planning`: `PassStarted`, `NodeCreated`, `NodeExpanded`, `ConditionSelected`, `CandidateRejected`, `SolutionAccepted`, and `SolutionSkipped`.

## Simulate and validate

`plan.Simulate(state)` returns `Result<SimulationTrace, SimulationFailure>`. `plan.Validate(state)` returns a `PlanValidity`, which is always an answer.

```csharp
var simulation = plan.Simulate(document.State);
if (!simulation.IsSuccess)
{
    var s = simulation.Error;
    Console.Error.WriteLine(
        $"Step {s.FailedStepIndex} ({s.FailedStep}) is missing [{string.Join(", ", s.MissingPreconditions)}]");
    return 1;
}

var finalState = simulation.Value.Final; // States holds the start state, then one per step

var drifted = document.State.Remove(new GroundFact("axeAvailable"));
var validity = plan.Validate(drifted);
Console.WriteLine(
    validity.IsValid
        ? "Still valid."
        : $"Replan: {validity.Kind} at step {validity.FirstFailingStepIndex}, "
            + $"missing [{string.Join(", ", validity.MissingConditions)}]");
```

prints `Replan: PreconditionsNotMet at step 0, missing [axeAvailable]`.

`PlanValidity.Kind` is a nullable `PlanInvalidityKind` (`PreconditionsNotMet` or `GoalNotSatisfied`). `FirstFailingStepIndex` is null for `GoalNotSatisfied`. `SimulationFailure` also has `StatesBeforeFailure`. `State` has `Add`, `Remove`, and `Contains`, and each `Add` or `Remove` returns a new state. Build facts with `new GroundFact("log", Constant.Of("oak"))`.

## Write a document back

`Document.Create(state, schemas, goals)` returns `Result<Document, DocumentError>`. It fails only when the goals break the goal-naming rule. `DocumentWriter.Write(document)` returns `Result<string, WriteError>`.

```csharp
var updated = Document.Create(finalState, document.Schemas, document.Goals);
if (!updated.IsSuccess)
{
    Console.Error.WriteLine($"{updated.Error.Kind}: {updated.Error.Message}");
    return 1;
}

var written = DocumentWriter.Write(updated.Value);
if (!written.IsSuccess)
{
    Console.Error.WriteLine($"{written.Error.Kind.Name()}: {written.Error.Message}");
    return 1;
}

Console.Write(written.Value);
```

The output starts with the facts in canonical order, then the operators and the goal unchanged:

```text
axeAvailable.
hasAxe.
hasFirewood.
log(oak).

operator GetAxe cost 2
...
```

Writing the loaded `document` itself gives back `text` exactly, because `text` is canonical. Build goals in code with `NamedGoal.Named(name, goal)` or `NamedGoal.Anonymous(goal)`.

## More depth

- .NET install and quick start: https://github.com/scmccart/Planter/blob/main/README.md
- The quick start, building values in code: https://github.com/scmccart/Planter/blob/main/docs/guide/quick-start.md
- The execution loop with `Simulate` and `Validate`: https://github.com/scmccart/Planter/blob/main/docs/guide/tutorials/05-execution-loop.md
- Runnable example projects: https://github.com/scmccart/Planter/tree/main/dotnet/examples

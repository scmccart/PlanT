using System.Collections.Immutable;
using System.Diagnostics;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// Non-parallel collection for <see cref="ExtractSolutionNogoodAssertionTests"/> alone: that test
/// swaps out the process-global <see cref="Trace.Listeners"/> for its duration, and every other
/// test class's successful <c>Planner.Plan</c> calls run through the very
/// <see cref="Debug.Assert"/> it is provoking. xUnit v3 runs a
/// <see cref="CollectionDefinitionAttribute.DisableParallelization"/> collection by itself, after
/// every parallel collection has finished, so no other test can observe the swapped listener or
/// have its own (never-expected) assertion failure misattributed to this one.
/// </summary>
[CollectionDefinition(nameof(ExtractSolutionNogoodAssertionSerialGroup), DisableParallelization = true)]
public sealed class ExtractSolutionNogoodAssertionSerialGroup;

/// <summary>
/// Epic 16 Task 3, rule 4 ("At a solution"): the debug-only invariant that a groundable solution
/// node never carries a pending <see cref="Nogood"/>. Isolated into its own
/// <see cref="CollectionDefinitionAttribute.DisableParallelization"/> collection (see
/// <see cref="ExtractSolutionNogoodAssertionSerialGroup"/>'s remarks) because it manipulates the
/// process-global <see cref="Trace.Listeners"/>.
/// </summary>
[Collection(nameof(ExtractSolutionNogoodAssertionSerialGroup))]
public class ExtractSolutionNogoodAssertionTests
{
    // A TraceListener that turns a Debug.Assert failure into a catchable exception instead of the
    // default behavior (Environment.FailFast, which would kill the whole test process) — see
    // AssertsNoPendingNogoodAtAGroundableSolution's remarks.
    private sealed class ThrowingTraceListener : TraceListener
    {
        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
        }

        public override void Fail(string? message) => throw new InvalidOperationException($"assert: {message}");

        public override void Fail(string? message, string? detailMessage) =>
            throw new InvalidOperationException($"assert: {message} | {detailMessage}");
    }

#if DEBUG
    [Fact]
#else
    [Fact(Skip = "the pending-at-solution check is a Debug.Assert, compiled out in Release builds")]
#endif
    public void AssertsNoPendingNogoodAtAGroundableSolution()
    {
        // A defect check, not a caller-reachable outcome (design "At a solution" / rule 4): rule 2
        // should have caught any violation before a node with a pending nogood was ever pushed, so
        // a node reaching ExtractSolution with one left is a planner bug. This constructs that bug
        // directly, bypassing the search, to prove the assertion actually fires. Debug.Assert's
        // default failure behavior (Environment.FailFast) would kill the test process outright, so
        // a throwing TraceListener is swapped in for the duration of the call and restored
        // afterward. This test's own collection is the isolation boundary that keeps that swap from
        // being visible to (or blamed on) any other test running concurrently.
        var schema = new OperatorSchema(
            "Act", parameters: [], preconditions: [], addList: [new Fact("done")], deleteList: [],
            cost: new StaticCost(new Cost(1)));
        var node = new SearchNode(
            Open: ImmutableList<Fact>.Empty,
            Protected: ImmutableList<Fact>.Empty,
            Theta: Substitution.Empty,
            Plan: ImmutableList.Create(schema),
            Nogoods: ImmutableList.Create(new Nogood(new Fact("d", Constant.Of("a")), new Fact("d", Constant.Of("b")))),
            G: 0,
            Sequence: 0);
        var goal = Goal.Of(new Fact("done"));

        var originalListeners = new TraceListener[Trace.Listeners.Count];
        Trace.Listeners.CopyTo(originalListeners, 0);
        Trace.Listeners.Clear();
        Trace.Listeners.Add(new ThrowingTraceListener());
        try
        {
            var exception = Assert.Throws<InvalidOperationException>(
                () => Planner.ExtractSolution(node, goal, State.Empty));
            Assert.Contains("pending nogood", exception.Message);
        }
        finally
        {
            Trace.Listeners.Clear();
            Trace.Listeners.AddRange(originalListeners);
        }
    }
}
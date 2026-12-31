using System.Linq;

using BenchmarkDotNet.Attributes;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

namespace Planter.Benchmarks;

/// <summary>
/// Lever demonstration 3 (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md design
/// decision 6, docs/guide/tutorials/04-performance-controls.md): unbounded vs. budgeted failure
/// latency on a genuinely unsolvable goal. Both variants are EXPECTED to fail - that is the thing
/// being measured, so this class inverts the suite's usual loud-failure convention (see
/// <see cref="Setup"/> and <see cref="Plan"/>): planning unexpectedly SUCCEEDING is the error here.
/// </summary>
/// <remarks>
/// <para>
/// The domain (<see cref="BuildDomain"/>, a self-contained private builder - not
/// <see cref="DomainGenerator"/>, per the plan's file-ownership note) is a linear chain of
/// <see cref="Stages"/> real advances, each shadowed by <see cref="DecoysPerStage"/> dead-end
/// alternative schemas that also claim to produce the next stage fact but require a precondition
/// no schema ever supplies and that is absent from the initial state. <c>stage0</c> itself is
/// absent too, so no sequence of operators can ever reach the goal - <c>SearchExhausted</c> under
/// unbounded iterations is a genuine proof of absence, not an artifact of a tight bound (mirroring
/// <c>docs/guide/tutorials/04-performance-controls.md</c>'s "unsolvable vs. under-budgeted"
/// distinction). Every decoy costs exactly one wasted expansion (dequeue, find no further moves,
/// die), so the search space is controllably finite: <see cref="Stages"/> and
/// <see cref="DecoysPerStage"/> were sized empirically (a scratch spike, per the plan's Think in
/// Code discipline) so the unbounded case exhausts in tens of milliseconds on a dev machine - large
/// enough to show unbounded exhaustion has a real, measurable cost, small enough to stay
/// benchmark-friendly.
/// </para>
/// <para>
/// <b>Unbounded</b> (<see cref="PlannerOptions.MaxIterations"/> set high enough to let the whole
/// finite space exhaust): the search visits every decoy at every stage before concluding
/// <c>SearchExhausted</c> - <c>NodesExpanded</c> and elapsed time both scale with
/// <c>Stages * (DecoysPerStage + 1)</c>.
/// </para>
/// <para>
/// <b>Budgeted</b> (a tight <see cref="PlannerOptions.MaxIterations"/>): the search reports
/// <c>IterationLimitReached</c> after exactly the budgeted number of expansions, almost
/// immediately - proof of absence is traded away deliberately for fast failure, exactly the
/// "raise the budget or simplify the domain" guidance Tutorial 04 gives for this failure kind.
/// </para>
/// </remarks>
[MemoryDiagnoser]
public class FailureLatencyBenchmarks
{
    private const int Stages = 14;
    private const int DecoysPerStage = 14;
    private const int UnboundedMaxIterations = 1_000_000;
    private const int BudgetedMaxIterations = 20;

    [Params(false, true)]
    public bool Budgeted { get; set; }

    private State _initialState = null!;
    private SchemaSet _schemaSet = null!;
    private Goal _goal = null!;
    private PlannerOptions _options = null!;

    [GlobalSetup]
    public void Setup()
    {
        var (initialState, schemas, goal) = BuildDomain();
        _initialState = initialState;
        _goal = goal;
        _options = new PlannerOptions
        {
            Strategy = PlanningStrategy.Backward,
            MaxIterations = Budgeted ? BudgetedMaxIterations : UnboundedMaxIterations,
        };

        var schemaSetResult = SchemaSet.Create(schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                $"FailureLatencyBenchmarks({Budgeted}): invalid SchemaSet - "
                    + string.Join("; ", schemaSetResult.Error.Select(static e => e.Message)));
        }

        _schemaSet = schemaSetResult.Value;

        // Inverted loud-failure convention: this domain is unsolvable by construction, so a
        // SUCCESS here is the bug, not a failure. The expected failure kind differs by variant -
        // SearchExhausted (proof of absence) when unbounded, IterationLimitReached (budget hit
        // first) when budgeted - and a mismatch is itself worth failing loudly on, since it would
        // mean the domain/budget sizing no longer demonstrates what this class claims to.
        var probe = Planner.Plan(_initialState, _schemaSet, _goal, _options);
        if (probe.IsSuccess)
        {
            throw new InvalidOperationException(
                $"FailureLatencyBenchmarks({Budgeted}): planning unexpectedly SUCCEEDED on a domain built to be unsolvable.");
        }

        var expectedKind = Budgeted ? PlanningFailureKind.IterationLimitReached : PlanningFailureKind.SearchExhausted;
        if (probe.Error.Kind != expectedKind)
        {
            throw new InvalidOperationException(
                $"FailureLatencyBenchmarks({Budgeted}): expected failure kind {expectedKind}, got {probe.Error.Kind} "
                    + $"(nodes expanded: {probe.Error.Diagnostics.NodesExpanded}).");
        }

        // typeof(FailureLatencyBenchmarks), not GetType() - see FactCountBenchmarks.Setup's remark.
        NodesExpandedColumn.Record(typeof(FailureLatencyBenchmarks), probe.Error.Diagnostics, Budgeted);
    }

    [Benchmark]
    public PlanningFailure Plan()
    {
        var result = Planner.Plan(_initialState, _schemaSet, _goal, _options);
        return !result.IsSuccess
            ? result.Error
            : throw new InvalidOperationException($"FailureLatencyBenchmarks({Budgeted}): planning unexpectedly SUCCEEDED on a domain built to be unsolvable.");
    }

    private static (State InitialState, IReadOnlyList<OperatorSchema> Schemas, Goal Goal) BuildDomain()
    {
        var stageNames = new string[Stages + 1];
        for (var i = 0; i <= Stages; i++)
        {
            stageNames[i] = $"failLatencyStage{i}";
        }

        var schemas = new List<OperatorSchema>(Stages * (DecoysPerStage + 1));
        for (var i = 0; i < Stages; i++)
        {
            schemas.Add(new OperatorSchema(
                $"Advance{i}", [], [new GroundFact(stageNames[i])], [new GroundFact(stageNames[i + 1])], []));

            for (var d = 0; d < DecoysPerStage; d++)
            {
                schemas.Add(new OperatorSchema(
                    $"Decoy{i}_{d}", [], [new GroundFact($"failLatencyDeadEnd{i}_{d}")], [new GroundFact(stageNames[i + 1])], []));
            }
        }

        // stage0 is deliberately absent from the initial state (empty) and produced by no
        // schema's add list - the domain is unsolvable by construction.
        var initialState = State.From([]);
        var goal = Goal.Of(new GroundFact(stageNames[Stages]));

        return (initialState, schemas, goal);
    }
}
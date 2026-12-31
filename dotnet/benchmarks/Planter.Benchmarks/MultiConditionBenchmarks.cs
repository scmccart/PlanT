using System.Linq;

using BenchmarkDotNet.Attributes;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

namespace Planter.Benchmarks;

/// <summary>
/// Epic 14 Task 1's multi-condition-goal workload (openspec/changes/archive/2026-09-21-regression-completeness-step-reuse/tasks.md,
/// openspec/changes/archive/2026-09-21-regression-completeness-step-reuse/design.md): every other benchmark class in
/// this suite plans toward a single-condition goal, so none of them exercises discharge
/// enumeration or the tied-condition selection scan the epic's regress-move change adds. This
/// class plans the design's own woodcutter domain (<c>GetAxe</c> cost 2, <c>ChopLog(?tree)</c>
/// cost 4 adding <c>log(?tree)</c>/<c>felled(?tree)</c> and deleting <c>mature(?tree)</c>,
/// <c>MakeFirewood(?log)</c> cost 1) toward the two-condition goal
/// <c>[hasFirewood, felled(tree7)]</c> over a 20-tree forest - the design's motivating case, and
/// the twin of the Rust <c>plan woodcutter forest, multi-condition goal</c> criterion benchmark.
/// </summary>
/// <remarks>
/// Under the CURRENT (pre-epic) planner this goal is unsolvable - a single regress move discharges
/// only the one condition it was selected for, so no instance ever reaches an empty open set - and
/// the design's spike measured this exact case exhausting in 3 nodes (see the plan's Task 1 notes:
/// "today returns SearchExhausted - that's fine and expected. Do not 'fix' it."). Epic 14 Task 2
/// makes this exact goal solvable (<c>GetAxe, ChopLog(tree7), MakeFirewood(tree7)</c> at cost 7,
/// design "What the spike measured", case A), so this benchmark measures the <see cref="Planner.Plan"/>
/// call itself, on either side of that change, without caring which side wins: neither
/// <see cref="Setup"/> nor <see cref="Plan"/> asserts a particular outcome, only that schema
/// registration itself succeeded. That keeps the workload usable as Task 8's before/after gate with
/// no code change needed between the two measurements - the same reason the Rust twin,
/// <c>plan woodcutter forest, multi-condition goal</c> in <c>multi_condition.rs</c>, times whichever
/// <c>Result</c> comes back rather than asserting on it.
/// </remarks>
[MemoryDiagnoser]
public class MultiConditionBenchmarks
{
    private const int TreeCount = 20;
    private const int ProbeMaxIterations = 200_000;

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
        _options = new PlannerOptions { Strategy = PlanningStrategy.Backward, MaxIterations = ProbeMaxIterations };

        var schemaSetResult = SchemaSet.Create(schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                "MultiConditionBenchmarks: invalid SchemaSet - "
                    + string.Join("; ", schemaSetResult.Error.Select(static e => e.Message)));
        }

        _schemaSet = schemaSetResult.Value;

        // Unlike every other benchmark class in this suite, this probe asserts nothing about which
        // side of the Result the plan call lands on (see the type remarks): today it is a failure
        // (SearchExhausted), after Epic 14 Task 2 it is a plan - both are the expected outcome for
        // their side of that change, so only a genuine setup defect (the SchemaSet check above)
        // should ever throw here. PlanningSuccess and PlanningFailure both carry a Diagnostics with
        // NodesExpanded, so Match reads it uniformly from whichever side came back.
        var probe = Planner.Plan(_initialState, _schemaSet, _goal, _options);
        var diagnostics = probe.Match(
            static success => success.Diagnostics,
            static failure => failure.Diagnostics);

        // typeof(MultiConditionBenchmarks), not GetType() - see FactCountBenchmarks.Setup's remark.
        NodesExpandedColumn.Record(typeof(MultiConditionBenchmarks), diagnostics);
    }

    // Returns the whole Result, not just one side's payload (contrast every other benchmark class's
    // Plan(), which returns PlanningSuccess or PlanningFailure because its domain's outcome is
    // fixed) - this domain's outcome changes under Epic 14, so the return type must accept either
    // side without throwing, while still being a non-void return BenchmarkDotNet cannot
    // dead-code-eliminate away.
    [Benchmark]
    public Result<PlanningSuccess, PlanningFailure> Plan() =>
        Planner.Plan(_initialState, _schemaSet, _goal, _options);

    /// <summary>
    /// Self-contained builder, not <see cref="DomainGenerator"/> - this is a literal, hand-authored
    /// domain (the design's own woodcutter example), not a synthetic scaling axis, so it does not
    /// belong among <see cref="DomainGenerator"/>'s seeded generators (mirroring
    /// <see cref="FailureLatencyBenchmarks.BuildDomain"/>'s own private builder).
    /// </summary>
    private static (State InitialState, IReadOnlyList<OperatorSchema> Schemas, Goal Goal) BuildDomain()
    {
        var tree = new Variable("tree");
        var log = new Variable("log");

        var getAxe = new OperatorSchema(
            "GetAxe", [], [new Fact("axeAvailable")], [new Fact("hasAxe")], [], new StaticCost(new Cost(2)));
        var chopLog = new OperatorSchema(
            "ChopLog",
            [tree],
            [new Fact("mature", tree), new Fact("hasAxe")],
            [new Fact("log", tree), new Fact("felled", tree)],
            [new Fact("mature", tree)],
            new StaticCost(new Cost(4)));
        var makeFirewood = new OperatorSchema(
            "MakeFirewood", [log], [new Fact("log", log)], [new Fact("hasFirewood")], [], new StaticCost(new Cost(1)));

        var trees = Enumerable.Range(0, TreeCount).Select(static i => $"tree{i}").ToList();
        var facts = trees.Select(static t => new GroundFact("mature", Constant.Of(t))).ToList();
        facts.Add(new GroundFact("axeAvailable"));

        var initialState = State.From(facts);
        var goal = Goal.Of([new GroundFact("hasFirewood"), new GroundFact("felled", Constant.Of("tree7"))]);
        IReadOnlyList<OperatorSchema> schemas = [getAxe, chopLog, makeFirewood];

        return (initialState, schemas, goal);
    }
}
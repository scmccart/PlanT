using System.Linq;

using BenchmarkDotNet.Attributes;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

namespace Planter.Benchmarks;

/// <summary>
/// Lever demonstration 2 (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md design
/// decision 6): uniform vs. informative <see cref="ActionCost"/> values on a domain built to make
/// the difference visible in <c>NodesExpanded</c>, not just in plan cost. A self-contained private
/// domain (not <see cref="DomainGenerator"/> - see the plan's file-ownership note) with a single
/// real path to the goal (<c>GoodMidStep</c> -&gt; <c>GoodPrepare</c> -&gt; <c>Finish</c>) and
/// <see cref="DecoyCount"/> dead-end alternatives that also claim to produce <c>readyForFinish</c>
/// but require a precondition no schema ever supplies. Every decoy is given the SAME open-condition
/// shape as the real path (one remaining precondition at the comparison point) specifically so the
/// planner's heuristic (unsatisfied condition count) ties between decoys and the real path - only
/// <see cref="ActionCost"/> (and, when cost ties too, schema registration order) decides which the
/// open-list priority queue dequeues first.
/// </summary>
/// <remarks>
/// <para>
/// <b>Uniform costs</b> (every schema costs the same): decoys and the real path tie on both G and
/// H, so the tie-break falls to insertion order - decoys are registered first, so the search must
/// dequeue and expand every one of them (each dying in exactly one wasted expansion once its
/// unreachable precondition is examined) before it ever reaches the real path.
/// <see cref="DecoyCount"/> is control for this exact effect: <c>NodesExpanded</c> grows linearly
/// with it.
/// </para>
/// <para>
/// <b>Informative costs</b> (decoys cost more per step than the real path): the real path's lower
/// G dominates every decoy's F at the same H, so it is dequeued and completed before any decoy is
/// ever touched - <c>NodesExpanded</c> stays constant regardless of <see cref="DecoyCount"/>. Both
/// variants find the exact same plan at the exact same total cost (the decoys can never complete,
/// so they were never a real alternative) - only search effort differs, which is the point: an
/// informative cost model doesn't change what the optimal plan is here, but it lets the planner
/// find it without paying to rule out every dead end. Verified empirically via a scratch spike
/// (openspec/changes/archive/2026-07-07-benchmarking-and-performance/tasks.md Task 5's Think in Code discipline) before
/// this domain shape was picked; see <c>docs/guide/performance.md</c> for the measured pair.
/// </para>
/// </remarks>
[MemoryDiagnoser]
public class CostFunctionBenchmarks
{
    private const int DecoyCount = 20;
    private const double GoodCost = 1;
    private const double UniformDecoyCost = 1;
    private const double InformativeDecoyCost = 5;
    private const int ProbeMaxIterations = 200_000;

    [Params(false, true)]
    public bool UseInformativeCosts { get; set; }

    private State _initialState = null!;
    private SchemaSet _schemaSet = null!;
    private Goal _goal = null!;
    private PlannerOptions _options = null!;

    [GlobalSetup]
    public void Setup()
    {
        var decoyCost = UseInformativeCosts ? InformativeDecoyCost : UniformDecoyCost;
        var (initialState, schemas, goal) = BuildDomain(decoyCost);

        _initialState = initialState;
        _goal = goal;

        var schemaSetResult = SchemaSet.Create(schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                $"CostFunctionBenchmarks({UseInformativeCosts}): invalid SchemaSet - "
                    + string.Join("; ", schemaSetResult.Error.Select(static e => e.Message)));
        }

        _schemaSet = schemaSetResult.Value;

        var probe = Planner.Plan(
            _initialState,
            _schemaSet,
            _goal,
            new PlannerOptions { Strategy = PlanningStrategy.Backward, MaxIterations = ProbeMaxIterations });
        if (!probe.IsSuccess)
        {
            throw new InvalidOperationException(
                $"CostFunctionBenchmarks({UseInformativeCosts}): planning failed unexpectedly (failure kind: {probe.Error.Kind}).");
        }

        _options = new PlannerOptions
        {
            Strategy = PlanningStrategy.Backward,
            MaxIterations = Math.Max(200, probe.Value.Diagnostics.NodesExpanded * 3),
        };

        // typeof(CostFunctionBenchmarks), not GetType() - see FactCountBenchmarks.Setup's remark.
        NodesExpandedColumn.Record(typeof(CostFunctionBenchmarks), probe.Value.Diagnostics, UseInformativeCosts);
    }

    [Benchmark]
    public PlanningSuccess Plan()
    {
        var result = Planner.Plan(_initialState, _schemaSet, _goal, _options);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException($"CostFunctionBenchmarks({UseInformativeCosts}): planning failed unexpectedly (failure kind: {result.Error.Kind}).");
    }

    private static (State InitialState, IReadOnlyList<OperatorSchema> Schemas, Goal Goal) BuildDomain(double decoyCost)
    {
        var readyForFinish = new GroundFact("readyForFinish");
        var goodMid = new GroundFact("goodMid");
        var goalFact = new GroundFact("costGoalAchieved");

        var finish = new OperatorSchema(
            "Finish", [], [readyForFinish], [goalFact], [], new StaticCost(new Cost(1)));
        var goodPrepare = new OperatorSchema(
            "GoodPrepare", [], [goodMid], [readyForFinish], [], new StaticCost(new Cost(GoodCost)));
        var goodMidStep = new OperatorSchema(
            "GoodMidStep", [], [], [goodMid], [], new StaticCost(new Cost(GoodCost)));

        // Decoys first, so registration-order ties (the uniform-cost case) favor them over the
        // real path - see the type remarks.
        var schemas = new List<OperatorSchema>(DecoyCount + 3);
        for (var i = 0; i < DecoyCount; i++)
        {
            var unreachable = new GroundFact($"decoyMid{i}");
            schemas.Add(new OperatorSchema(
                $"Decoy_{i}", [], [unreachable], [readyForFinish], [], new StaticCost(new Cost(decoyCost))));
        }

        schemas.Add(goodPrepare);
        schemas.Add(goodMidStep);
        schemas.Add(finish);

        var initialState = State.From([]);
        var goal = Goal.Of(goalFact);

        return (initialState, schemas, goal);
    }
}
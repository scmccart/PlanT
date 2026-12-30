using System.Linq;

using BenchmarkDotNet.Attributes;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;

namespace Planter.Benchmarks;

/// <summary>
/// The GOAP-scale "typical scenario" benchmark (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md):
/// times and measures allocation for <see cref="GameScenario"/>, the survival-agent domain that also
/// has a twin corpus entry (<c>corpus/Domains/survival-agent.json</c>) so
/// behavior and speed are pinned by the same domain. This is the source of the published guidance's
/// memory statement (design decision 6).
/// </summary>
[MemoryDiagnoser]
public class GameScenarioBenchmarks
{
    private State _initialState = null!;
    private SchemaSet _schemaSet = null!;
    private Goal _goal = null!;
    private PlannerOptions _options = null!;

    [GlobalSetup]
    public void Setup()
    {
        _initialState = GameScenario.InitialState;
        _goal = GameScenario.Goal;
        _options = GameScenario.SuggestedOptions;

        var schemaSetResult = SchemaSet.Create(GameScenario.Schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                "GameScenarioBenchmarks: invalid SchemaSet - "
                    + string.Join("; ", schemaSetResult.Error.Select(static e => e.Message)));
        }

        _schemaSet = schemaSetResult.Value;

        var probe = Planner.Plan(_initialState, _schemaSet, _goal, _options);
        if (!probe.IsSuccess)
        {
            throw new InvalidOperationException(
                $"GameScenarioBenchmarks: planning failed unexpectedly (failure kind: {probe.Error.Kind}).");
        }

        // typeof(GameScenarioBenchmarks), not GetType() - see FactCountBenchmarks.Setup's remark.
        NodesExpandedColumn.Record(typeof(GameScenarioBenchmarks), probe.Value.Diagnostics);
    }

    [Benchmark]
    public PlanningSuccess Plan()
    {
        var result = Planner.Plan(_initialState, _schemaSet, _goal, _options);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException($"GameScenarioBenchmarks: planning failed unexpectedly (failure kind: {result.Error.Kind}).");
    }
}
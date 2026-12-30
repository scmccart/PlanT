using System.Linq;

using BenchmarkDotNet.Attributes;

using Planter.Operators;
using Planter.Planning;

namespace Planter.Benchmarks;

/// <summary>
/// The schema-count scaling axis (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md's
/// matrix): regress-move fanout - every schema's add effects are probed per open condition.
/// </summary>
[MemoryDiagnoser]
public class SchemaCountBenchmarks
{
    private const int Seed = 1;

    [Params(5, 20, 100)]
    public int SchemaCount { get; set; }

    private GeneratedDomain _domain = null!;
    private SchemaSet _schemaSet = null!;

    [GlobalSetup]
    public void Setup()
    {
        _domain = DomainGenerator.SchemaCount(Seed, SchemaCount);

        var schemaSetResult = SchemaSet.Create(_domain.Schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                $"SchemaCountBenchmarks({SchemaCount}): invalid SchemaSet - "
                    + string.Join("; ", schemaSetResult.Error.Select(static e => e.Message)));
        }

        _schemaSet = schemaSetResult.Value;

        var probe = Planner.Plan(_domain.InitialState, _schemaSet, _domain.Goal, _domain.SuggestedOptions);
        if (!probe.IsSuccess)
        {
            throw new InvalidOperationException(
                $"SchemaCountBenchmarks({SchemaCount}): planning failed unexpectedly (failure kind: {probe.Error.Kind}).");
        }

        // typeof(SchemaCountBenchmarks), not GetType() - see FactCountBenchmarks.Setup's remark.
        NodesExpandedColumn.Record(typeof(SchemaCountBenchmarks), probe.Value.Diagnostics, SchemaCount);
    }

    [Benchmark]
    public PlanningSuccess Plan()
    {
        var result = Planner.Plan(_domain.InitialState, _schemaSet, _domain.Goal, _domain.SuggestedOptions);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException($"SchemaCountBenchmarks({SchemaCount}): planning failed unexpectedly (failure kind: {result.Error.Kind}).");
    }
}
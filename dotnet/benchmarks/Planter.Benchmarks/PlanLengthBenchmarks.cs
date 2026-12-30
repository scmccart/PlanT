using System.Linq;

using BenchmarkDotNet.Attributes;

using Planter.Operators;
using Planter.Planning;

namespace Planter.Benchmarks;

/// <summary>
/// The plan-length scaling axis (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md's
/// matrix): where the lifted backward heuristic's weakness (ADR-0001's accepted risk) starts to
/// cost search effort as plans lengthen.
/// </summary>
[MemoryDiagnoser]
public class PlanLengthBenchmarks
{
    private const int Seed = 1;

    [Params(3, 8, 15)]
    public int PlanLength { get; set; }

    private GeneratedDomain _domain = null!;
    private SchemaSet _schemaSet = null!;

    [GlobalSetup]
    public void Setup()
    {
        _domain = DomainGenerator.PlanLength(Seed, PlanLength);

        var schemaSetResult = SchemaSet.Create(_domain.Schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                $"PlanLengthBenchmarks({PlanLength}): invalid SchemaSet - "
                    + string.Join("; ", schemaSetResult.Error.Select(static e => e.Message)));
        }

        _schemaSet = schemaSetResult.Value;

        var probe = Planner.Plan(_domain.InitialState, _schemaSet, _domain.Goal, _domain.SuggestedOptions);
        if (!probe.IsSuccess)
        {
            throw new InvalidOperationException(
                $"PlanLengthBenchmarks({PlanLength}): planning failed unexpectedly (failure kind: {probe.Error.Kind}).");
        }

        // typeof(PlanLengthBenchmarks), not GetType() - see FactCountBenchmarks.Setup's remark.
        NodesExpandedColumn.Record(typeof(PlanLengthBenchmarks), probe.Value.Diagnostics, PlanLength);
    }

    [Benchmark]
    public PlanningSuccess Plan()
    {
        var result = Planner.Plan(_domain.InitialState, _schemaSet, _domain.Goal, _domain.SuggestedOptions);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException($"PlanLengthBenchmarks({PlanLength}): planning failed unexpectedly (failure kind: {result.Error.Kind}).");
    }
}
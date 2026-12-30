using System.Linq;

using BenchmarkDotNet.Attributes;

using Planter.Operators;
using Planter.Planning;

namespace Planter.Benchmarks;

/// <summary>
/// The candidate-fanout scaling axis (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md's
/// matrix): branching factor from interchangeable resolve candidates, and the value of candidate
/// ordering (<see cref="DomainGenerator.CandidateFanout"/>'s cost gradient).
/// </summary>
[MemoryDiagnoser]
public class CandidateFanoutBenchmarks
{
    private const int Seed = 1;

    [Params(2, 10, 50)]
    public int CandidateCount { get; set; }

    private CandidateFanoutDomain _domain = null!;
    private SchemaSet _schemaSet = null!;

    [GlobalSetup]
    public void Setup()
    {
        _domain = DomainGenerator.CandidateFanout(Seed, CandidateCount);

        var schemaSetResult = SchemaSet.Create(_domain.Schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                $"CandidateFanoutBenchmarks({CandidateCount}): invalid SchemaSet - "
                    + string.Join("; ", schemaSetResult.Error.Select(static e => e.Message)));
        }

        _schemaSet = schemaSetResult.Value;

        var probe = Planner.Plan(_domain.InitialState, _schemaSet, _domain.Goal, _domain.SuggestedOptions);
        if (!probe.IsSuccess)
        {
            throw new InvalidOperationException(
                $"CandidateFanoutBenchmarks({CandidateCount}): planning failed unexpectedly (failure kind: {probe.Error.Kind}).");
        }

        // typeof(CandidateFanoutBenchmarks), not GetType() - see FactCountBenchmarks.Setup's remark.
        NodesExpandedColumn.Record(typeof(CandidateFanoutBenchmarks), probe.Value.Diagnostics, CandidateCount);
    }

    [Benchmark]
    public PlanningSuccess Plan()
    {
        var result = Planner.Plan(_domain.InitialState, _schemaSet, _domain.Goal, _domain.SuggestedOptions);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException($"CandidateFanoutBenchmarks({CandidateCount}): planning failed unexpectedly (failure kind: {result.Error.Kind}).");
    }
}
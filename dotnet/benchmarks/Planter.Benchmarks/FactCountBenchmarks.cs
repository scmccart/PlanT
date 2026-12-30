using System.Linq;

using BenchmarkDotNet.Attributes;

using Planter.Operators;
using Planter.Planning;

namespace Planter.Benchmarks;

/// <summary>
/// The fact-count scaling axis (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md's matrix):
/// resolve cost should track the matched functor/arity bucket's size, not the store's total size.
/// </summary>
[MemoryDiagnoser]
public class FactCountBenchmarks
{
    // DomainGeneratorTests' Seed convention, reused here so a benchmark run and the generator
    // smoke tests exercise the exact same generated content.
    private const int Seed = 1;

    [Params(50, 200, 1000, 5000)]
    public int FactCount { get; set; }

    private GeneratedDomain _domain = null!;
    private SchemaSet _schemaSet = null!;

    [GlobalSetup]
    public void Setup()
    {
        _domain = DomainGenerator.FactCount(Seed, FactCount);

        var schemaSetResult = SchemaSet.Create(_domain.Schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                $"FactCountBenchmarks({FactCount}): invalid SchemaSet - "
                    + string.Join("; ", schemaSetResult.Error.Select(static e => e.Message)));
        }

        _schemaSet = schemaSetResult.Value;

        // Design decision 4: the planner runs once here, outside the timed loop, purely to feed
        // NodesExpandedColumn - never inside [Benchmark]. A generated domain that fails to plan
        // fails loudly rather than letting the benchmark report a vacuous time.
        var probe = Planner.Plan(_domain.InitialState, _schemaSet, _domain.Goal, _domain.SuggestedOptions);
        if (!probe.IsSuccess)
        {
            throw new InvalidOperationException(
                $"FactCountBenchmarks({FactCount}): planning failed unexpectedly (failure kind: {probe.Error.Kind}).");
        }

        // typeof(FactCountBenchmarks), not GetType() - BenchmarkDotNet's isolated per-case child
        // process runs this instance as an auto-generated runnable subclass, so GetType() would
        // return that generated type instead of the declared one benchmarkCase.Descriptor.Type
        // resolves to on the host side (where the column/diagnoser read this record back).
        NodesExpandedColumn.Record(typeof(FactCountBenchmarks), probe.Value.Diagnostics, FactCount);
    }

    [Benchmark]
    public PlanningSuccess Plan()
    {
        var result = Planner.Plan(_domain.InitialState, _schemaSet, _domain.Goal, _domain.SuggestedOptions);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException($"FactCountBenchmarks({FactCount}): planning failed unexpectedly (failure kind: {result.Error.Kind}).");
    }
}
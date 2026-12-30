using BenchmarkDotNet.Analysers;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Validators;

namespace Planter.Benchmarks;

/// <summary>
/// Feeds <see cref="NodesExpandedColumn"/>'s data into BenchmarkDotNet's <see cref="Metric"/>
/// pipeline, which is what its exporters (including the JSON exporter <see cref="BenchmarkConfig"/>
/// attaches) actually serialize — an <see cref="IColumn"/> alone only renders to the
/// console/markdown table, never to an exported artifact. No extra run is needed
/// (<see cref="GetRunMode"/> returns <see cref="RunMode.None"/>): the diagnostics were already
/// captured once, outside the timed loop, in each benchmark class's <c>[GlobalSetup]</c>
/// (design decision 4); this diagnoser only reports them.
/// </summary>
public sealed class NodesExpandedDiagnoser : IDiagnoser
{
    private static readonly IMetricDescriptor MetricDescriptor = new NodesExpandedMetricDescriptor();

    /// <inheritdoc/>
    public IEnumerable<string> Ids { get; } = [nameof(NodesExpandedDiagnoser)];

    /// <inheritdoc/>
    public IEnumerable<IExporter> Exporters { get; } = [];

    /// <inheritdoc/>
    public IEnumerable<IAnalyser> Analysers { get; } = [];

    /// <inheritdoc/>
    // RunMode.NoOverhead (the same mode MemoryDiagnoser uses): participate in the normal workload
    // runs so ProcessResults is actually invoked, without requesting a separate overhead-only or
    // extra process run - there is nothing left to measure at that point, the diagnostics were
    // already captured once in [GlobalSetup].
    public RunMode GetRunMode(BenchmarkCase benchmarkCase) => RunMode.NoOverhead;

    /// <inheritdoc/>
    public void Handle(HostSignal signal, DiagnoserActionParameters parameters)
    {
        // No process-lifecycle hook needed - the measurement already happened in [GlobalSetup].
    }

    /// <inheritdoc/>
    public IEnumerable<Metric> ProcessResults(DiagnoserResults results)
    {
        // A class marked [NoNodesExpanded] runs no planner (Epic 13's SubstitutionEqualityBenchmarks)
        // and legitimately has no data: yield no metric, and the column renders N/A.
        if (results.BenchmarkCase.Descriptor.Type.IsDefined(typeof(NoNodesExpandedAttribute), inherit: false))
        {
            yield break;
        }

        // Design's Error Handling Strategy: fail loudly rather than silently omitting the metric.
        // Every unmarked benchmark class's [GlobalSetup] unconditionally calls
        // NodesExpandedColumn.Record (after a successful probe, or throws before reaching it) for
        // every case it runs, so a miss here means that contract broke, not that the case
        // legitimately has no data.
        if (!NodesExpandedColumn.TryGetNodesExpanded(results.BenchmarkCase, out var nodesExpanded))
        {
            throw new InvalidOperationException(
                $"No NodesExpanded diagnostics recorded for '{results.BenchmarkCase.DisplayInfo}' - "
                    + "GlobalSetup should have called NodesExpandedColumn.Record for every case.");
        }

        yield return new Metric(MetricDescriptor, nodesExpanded);
    }

    /// <inheritdoc/>
    public void DisplayResults(ILogger logger)
    {
        // Nothing extra to print - the metric itself (surfaced via NodesExpandedColumn's table
        // rendering and this diagnoser's exported Metric) is the whole of what this diagnoser adds.
    }

    /// <inheritdoc/>
    public IEnumerable<ValidationError> Validate(ValidationParameters validationParameters) => [];

    private sealed class NodesExpandedMetricDescriptor : IMetricDescriptor
    {
        public string Id => "NodesExpanded";

        public string DisplayName => "NodesExpanded";

        public string Legend => "Search nodes expanded (PlanningDiagnostics.NodesExpanded), measured once outside the timed loop";

        public string NumberFormat => "0";

        public UnitType UnitType => UnitType.Dimensionless;

        public string Unit => "Count";

        public bool TheGreaterTheBetter => false;

        public int PriorityInCategory => 0;

        public bool GetIsAvailable(Metric metric) => true;
    }
}
using System.Globalization;
using System.Linq;

using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

using Planter.Planning;

namespace Planter.Benchmarks;

/// <summary>
/// A BenchmarkDotNet <see cref="IColumn"/> surfacing <see cref="PlanningDiagnostics.NodesExpanded"/>
/// beside every benchmark's time and allocation columns (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md
/// design decision 4). Node counts are never measured inside a timed <c>[Benchmark]</c> method —
/// each benchmark class plans its param set exactly once in <c>[GlobalSetup]</c>, outside the
/// timed loop, and reports the result here via <see cref="Record"/>; the same call's success/failure
/// is also where a generated domain that fails to plan is caught and thrown loudly, so this column
/// never has to guess at a vacuous value.
/// </summary>
/// <remarks>
/// <para>
/// A benchmark case is identified by its declaring type plus its resolved <c>[Params]</c> values
/// (positional, not by name, so this column stays agnostic to what each benchmark class calls its
/// parameter). <see cref="Record"/> and <see cref="GetValue(Summary,BenchmarkCase)"/> both go
/// through <see cref="NodesExpandedStore"/> rather than an in-memory registry, because
/// <c>[GlobalSetup]</c> runs in BenchmarkDotNet's isolated per-case child process while this
/// column renders back in the host process — see the store's remarks.
/// </para>
/// <para>
/// <see cref="IColumn"/> is a rendering-time interface only — BenchmarkDotNet's exporters
/// (including the JSON exporter) never serialize column values, only diagnoser-produced
/// <see cref="BenchmarkDotNet.Reports.Metric"/> data. <see cref="NodesExpandedDiagnoser"/> reads
/// the same store this column reads so the JSON artifact carries nodes expanded too, not just the
/// console/markdown table this column renders.
/// </para>
/// </remarks>
public sealed class NodesExpandedColumn : IColumn
{
    /// <summary>Records the diagnostics from planning <paramref name="benchmarkType"/>'s current param set once, outside the timed loop.</summary>
    /// <param name="benchmarkType">
    /// The benchmark class recording this measurement, as a compile-time <c>typeof(...)</c> —
    /// never <c>GetType()</c>, which in BenchmarkDotNet's isolated per-case child process returns
    /// an auto-generated runnable subclass, not the declared type <see cref="BenchmarkCase.Descriptor"/>
    /// resolves to on the host side where this record is read back.
    /// </param>
    /// <param name="diagnostics">The diagnostics from the one untimed <see cref="Planner.Plan"/> call made in <c>[GlobalSetup]</c>.</param>
    /// <param name="paramValues">
    /// This instance's current <c>[Params]</c> property values, in declaration order; empty for a
    /// benchmark class with no parameters (e.g. <see cref="GameScenarioBenchmarks"/>).
    /// </param>
    public static void Record(Type benchmarkType, PlanningDiagnostics diagnostics, params object[] paramValues) =>
        NodesExpandedStore.Write(benchmarkType, diagnostics.NodesExpanded, paramValues);

    /// <summary>Looks up the nodes-expanded count stored for <paramref name="benchmarkCase"/>, for <see cref="NodesExpandedDiagnoser"/>'s use.</summary>
    internal static bool TryGetNodesExpanded(BenchmarkCase benchmarkCase, out int nodesExpanded) =>
        NodesExpandedStore.TryRead(
            benchmarkCase.Descriptor.Type,
            benchmarkCase.Parameters.Items.Select(static p => p.Value),
            out nodesExpanded);

    /// <inheritdoc/>
    public string Id => nameof(NodesExpandedColumn);

    /// <inheritdoc/>
    public string ColumnName => "NodesExpanded";

    /// <inheritdoc/>
    public bool AlwaysShow => true;

    /// <inheritdoc/>
    public ColumnCategory Category => ColumnCategory.Custom;

    /// <inheritdoc/>
    public int PriorityInCategory => 0;

    /// <inheritdoc/>
    public bool IsNumeric => true;

    /// <inheritdoc/>
    public UnitType UnitType => UnitType.Dimensionless;

    /// <inheritdoc/>
    public string Legend => "Search nodes expanded (PlanningDiagnostics.NodesExpanded), measured once outside the timed loop";

    /// <inheritdoc/>
    public bool IsDefault(Summary summary, BenchmarkCase benchmarkCase) => false;

    /// <inheritdoc/>
    public bool IsAvailable(Summary summary) => true;

    /// <inheritdoc/>
    public string GetValue(Summary summary, BenchmarkCase benchmarkCase) =>
        TryGetNodesExpanded(benchmarkCase, out var nodesExpanded)
            ? nodesExpanded.ToString(CultureInfo.InvariantCulture)
            : "N/A";

    /// <inheritdoc/>
    public string GetValue(Summary summary, BenchmarkCase benchmarkCase, SummaryStyle style) => GetValue(summary, benchmarkCase);
}
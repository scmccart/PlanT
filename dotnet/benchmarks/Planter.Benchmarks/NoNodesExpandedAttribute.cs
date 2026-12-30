namespace Planter.Benchmarks;

/// <summary>
/// Marks a benchmark class that runs no planner and records no nodes-expanded value, so
/// <see cref="NodesExpandedDiagnoser"/> yields no metric for its cases and
/// <see cref="NodesExpandedColumn"/> renders <c>N/A</c>. Unmarked classes keep Design 09's
/// contract: their <c>[GlobalSetup]</c> must call <see cref="NodesExpandedColumn.Record"/> for
/// every case, and the diagnoser fails loudly when one does not.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NoNodesExpandedAttribute : Attribute
{
}
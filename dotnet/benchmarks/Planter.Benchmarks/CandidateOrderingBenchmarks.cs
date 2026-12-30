using System.Linq;

using BenchmarkDotNet.Attributes;

using Planter.Operators;
using Planter.Planning;
using Planter.Terms;

namespace Planter.Benchmarks;

/// <summary>
/// Lever demonstration 1 (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md design
/// decision 6, docs/guide/tutorials/03-candidate-ordering.md): default resolve-candidate
/// enumeration vs. a nearest-first <see cref="PlannerOptions.CandidateOrdering"/> comparer, on
/// <see cref="DomainGenerator.CandidateFanout"/>'s fan-out domain (50 interchangeable candidates,
/// one precondition). As the type remarks on <see cref="CandidateFanoutDomain"/> explain, a
/// RESOLVE-time candidate choice can never change a schema's own reported cost in this planner's
/// regress-then-resolve, cost-frozen-at-regress-time architecture - so this pair is expected to
/// tie on <c>NodesExpanded</c> (and on total plan cost). What ordering buys here is the choice of
/// which candidate the plan uses (Tutorial 03's point; the default order is repeatable but picks
/// by name), not raw search effort; see <c>CostFunctionBenchmarks</c> for a domain shape where an
/// ordering-adjacent lever (cost) genuinely moves node counts.
/// </summary>
[MemoryDiagnoser]
public class CandidateOrderingBenchmarks
{
    private const int Seed = 1;
    private const int CandidateCount = 50;

    [Params(false, true)]
    public bool UseNearestFirstOrdering { get; set; }

    private CandidateFanoutDomain _domain = null!;
    private SchemaSet _schemaSet = null!;
    private PlannerOptions _options = null!;

    [GlobalSetup]
    public void Setup()
    {
        _domain = DomainGenerator.CandidateFanout(Seed, CandidateCount);

        var schemaSetResult = SchemaSet.Create(_domain.Schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                $"CandidateOrderingBenchmarks({UseNearestFirstOrdering}): invalid SchemaSet - "
                    + string.Join("; ", schemaSetResult.Error.Select(static e => e.Message)));
        }

        _schemaSet = schemaSetResult.Value;

        _options = UseNearestFirstOrdering
            ? _domain.SuggestedOptions with
            {
                Strategy = PlanningStrategy.Backward with { CandidateOrdering = BuildNearestFirstComparer(_domain) },
            }
            : _domain.SuggestedOptions;

        var probe = Planner.Plan(_domain.InitialState, _schemaSet, _domain.Goal, _options);
        if (!probe.IsSuccess)
        {
            throw new InvalidOperationException(
                $"CandidateOrderingBenchmarks({UseNearestFirstOrdering}): planning failed unexpectedly (failure kind: {probe.Error.Kind}).");
        }

        // typeof(CandidateOrderingBenchmarks), not GetType() - see FactCountBenchmarks.Setup's remark.
        NodesExpandedColumn.Record(typeof(CandidateOrderingBenchmarks), probe.Value.Diagnostics, UseNearestFirstOrdering);
    }

    [Benchmark]
    public PlanningSuccess Plan()
    {
        var result = Planner.Plan(_domain.InitialState, _schemaSet, _domain.Goal, _options);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException($"CandidateOrderingBenchmarks({UseNearestFirstOrdering}): planning failed unexpectedly (failure kind: {result.Error.Kind}).");
    }

    /// <summary>
    /// Builds a comparer ranking each fan-out candidate by its index in
    /// <see cref="CandidateFanoutDomain.CandidatesInGradientOrder"/> (cheapest/best first) - the
    /// same "nearest object first" pattern <c>docs/guide/tutorials/03-candidate-ordering.md</c>
    /// walks through by hand for a two-candidate domain, generalized to the generator's declared
    /// cost gradient.
    /// </summary>
    private static Comparer<GroundFact> BuildNearestFirstComparer(CandidateFanoutDomain domain)
    {
        var rank = new Dictionary<GroundFact, int>();
        for (var i = 0; i < domain.CandidatesInGradientOrder.Count; i++)
        {
            rank[domain.CandidatesInGradientOrder[i]] = i;
        }

        return Comparer<GroundFact>.Create((a, b) => rank[a].CompareTo(rank[b]));
    }
}
using BenchmarkDotNet.Attributes;

using Planter.Terms;
using Planter.Unification;

namespace Planter.Benchmarks;

/// <summary>
/// Epic 13 (openspec/changes/archive/2026-09-17-cross-language-equality-and-rendering-parity/design.md, "Testing
/// Approach -&gt; .NET benchmark"): the cost of <see cref="Substitution.Equals(Substitution?)"/>
/// and <see cref="Substitution.GetHashCode"/> over two independently built binding chains
/// <c>?v0 -&gt; ?v1 -&gt; ... -&gt; ?v(n-1) -&gt; tail</c> of <see cref="ChainLength"/> frames. The
/// .NET mirror of Rust's <c>benches/substitution_eq.rs</c>, measuring the same two shapes:
/// a long chain (2000 frames - the shape a walked-resolution equality can degrade to quadratic
/// on) and a planner-typical short substitution (5 bindings - the shape most likely to regress
/// from any per-comparison allocation the fix introduces). Measurement only: no budget entry
/// (Design 09's budgets are planning-only) and no nodes-expanded value (the column prints
/// <c>N/A</c>).
/// </summary>
/// <remarks>
/// <para>
/// Chains are built through <see cref="Unifier.Unify(Term, Term, Substitution)"/> rather than
/// <c>Substitution.Bind</c>, which is <c>internal</c> to the library, and are built oldest-first:
/// <c>?v0</c> is unified with <c>?v1</c> before <c>?v1</c> with <c>?v2</c>, and so on, with
/// <c>?v(n-1)</c> unified with <c>tail</c> last, so each right-hand variable is still unbound at
/// the moment it is stored - the already-walked-variable invariant the unifier maintains for
/// <c>Bind</c>. Because <see cref="Unifier.Unify(Term, Term, Substitution)"/> walks both sides
/// through the substitution built so far, binding in the other order (newest-first) would walk
/// each right-hand side straight through to <c>tail</c> before storing it, collapsing the chain
/// to single-hop bindings instead of building one. <see cref="Setup"/> checks the shape loudly so
/// a collapsed chain cannot silently produce flattering figures.
/// </para>
/// <para>
/// Both chains are built once in <see cref="Setup"/>; only the comparison is timed.
/// </para>
/// </remarks>
[MemoryDiagnoser]
[NoNodesExpanded]
public class SubstitutionEqualityBenchmarks
{
    [Params(5, 2000)]
    public int ChainLength { get; set; }

    private Substitution _left = null!;
    private Substitution _right = null!;

    [GlobalSetup]
    public void Setup()
    {
        _left = BuildChain(ChainLength);
        _right = BuildChain(ChainLength);

        if (_left.Count != ChainLength || _right.Count != ChainLength)
        {
            throw new InvalidOperationException(
                $"SubstitutionEqualityBenchmarks({ChainLength}): expected {ChainLength} bindings per chain, got {_left.Count} and {_right.Count}.");
        }

        // Guard against the newest-first collapse described in the type remarks: the head of the
        // chain must still bind to the next variable, not straight to the tail constant.
        if (ChainLength > 1
            && (!_left.TryGetBinding(new Variable("v0"), out var head) || head is not Variable))
        {
            throw new InvalidOperationException(
                $"SubstitutionEqualityBenchmarks({ChainLength}): chain collapsed - ?v0 binds to '{head}' rather than to ?v1.");
        }

        if (!_left.Equals(_right))
        {
            throw new InvalidOperationException(
                $"SubstitutionEqualityBenchmarks({ChainLength}): the two chains are expected to compare equal.");
        }
    }

    /// <summary>Calls <see cref="Substitution.Equals(Substitution?)"/> on the two chains.</summary>
    [Benchmark]
    public bool EqualsOverChains() => _left.Equals(_right);

    /// <summary>Calls <see cref="Substitution.GetHashCode"/> on the left chain.</summary>
    [Benchmark]
    public int GetHashCodeOverChain() => _left.GetHashCode();

    private static Substitution BuildChain(int length)
    {
        var tail = Constant.Of("tail");
        var substitution = Substitution.Empty;
        Term lhs = new Variable("v0");
        for (var i = 0; i < length; i++)
        {
            Term rhs = i + 1 == length ? tail : new Variable($"v{i + 1}");
            substitution = Unifier.Unify(lhs, rhs, substitution)
                ?? throw new InvalidOperationException(
                    $"SubstitutionEqualityBenchmarks: unifying unbound ?v{i} unexpectedly failed.");
            lhs = rhs;
        }

        return substitution;
    }
}
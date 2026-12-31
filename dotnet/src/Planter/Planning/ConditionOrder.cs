using System;
using System.Collections.Immutable;
using System.Diagnostics;

using Planter.Terms;

namespace Planter.Planning;

/// <summary>
/// The canonical condition order (ADR-0008 decision 4; design "The canonical condition order"):
/// structural, never rendering-based, so every implementation orders conditions identically where
/// several are equally good. A rendering-based comparison is specifically rejected: .NET's ordinal
/// string comparison (<see cref="string.CompareOrdinal(string,string)"/>) is UTF-16 code-unit
/// order, while Rust's <c>str</c> ordering is Unicode scalar value (code point) order, and the two
/// disagree above the BMP — exactly the class of cross-language divergence ADR-0006 and Epic 13
/// exist to prevent. This helper lives in the planner layer, not <c>Planter.Terms</c> or
/// <c>Planter.Unification</c>: ordering is a planner concern (the discharge enumeration, condition
/// selection, the order of resolve candidates, and diagnostics reporting all consume it), and the
/// lower layers must not gain a dependency on how their consumer orders things.
/// </summary>
internal static class ConditionOrder
{
    /// <summary>
    /// Orders two <see cref="Fact"/>s: functor by code point, then arity ascending, then arguments
    /// left to right (constants before variables; constants by kind — string, long, double,
    /// bool — then by value; variables by name then standardize-apart generation). Two conditions
    /// that compare equal under this order are structurally identical.
    /// </summary>
    public static int CompareConditions(Fact a, Fact b)
    {
        var functor = CompareCodePoint(a.Functor, b.Functor);
        if (functor != 0)
        {
            return functor;
        }

        var arity = a.Arguments.Length.CompareTo(b.Arguments.Length);
        return arity != 0 ? arity : CompareTermSlices(a.Arguments, b.Arguments);
    }

    /// <summary>
    /// <see cref="CompareConditions"/> for two facts the caller knows to have the same functor and
    /// arity, as the facts of one state bucket do: it compares the arguments only and gives the
    /// same answer without comparing the functor again on every call.
    /// </summary>
    public static int CompareArguments(Fact a, Fact b)
    {
        Debug.Assert(
            a.Functor == b.Functor && a.Arguments.Length == b.Arguments.Length,
            "CompareArguments is only for facts of one functor and arity.");
        return CompareTermSlices(a.Arguments, b.Arguments);
    }

    private static int CompareTermSlices(ImmutableArray<Term> a, ImmutableArray<Term> b)
    {
        var length = Math.Min(a.Length, b.Length);
        for (var i = 0; i < length; i++)
        {
            var comparison = CompareTerms(a[i], b[i]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    // Term is closed to exactly Constant and Variable (private-protected constructor), so a
    // Constant/Variable type check is exhaustive without a pattern-match default arm.
    private static int CompareTerms(Term a, Term b)
    {
        if (a is Constant constantA)
        {
            return b is Constant constantB ? CompareConstants(constantA, constantB) : -1;
        }

        var variableA = (Variable)a;
        return b is Variable variableB ? CompareVariables(variableA, variableB) : 1;
    }

    private static int CompareVariables(Variable a, Variable b)
    {
        var name = CompareCodePoint(a.Name, b.Name);
        return name != 0 ? name : a.Generation.CompareTo(b.Generation);
    }

    // The canonical order of constants: by kind, then by value.
    public static int CompareConstants(Constant a, Constant b)
    {
        var rankOrder = VariantRank(a).CompareTo(VariantRank(b));
        if (rankOrder != 0)
        {
            return rankOrder;
        }

        // VariantRank agreed above, so same-variant casts below cannot fail.
        return a switch
        {
            StringConstant stringA => CompareCodePoint(stringA.Value, ((StringConstant)b).Value),
            LongConstant longA => longA.Value.CompareTo(((LongConstant)b).Value),
            DoubleConstant doubleA => NormalizeZero(doubleA.Value).CompareTo(NormalizeZero(((DoubleConstant)b).Value)),
            BoolConstant boolA => boolA.Value.CompareTo(((BoolConstant)b).Value), // false < true.
            _ => throw new InvalidOperationException(
                $"Constant is a closed union of four variants; got an unrecognized '{a.GetType()}'."),
        };
    }

    private static int VariantRank(Constant constant) =>
        constant switch
        {
            StringConstant => 0,
            LongConstant => 1,
            DoubleConstant => 2,
            BoolConstant => 3,
            _ => throw new InvalidOperationException(
                $"Constant is a closed union of four variants; got an unrecognized '{constant.GetType()}'."),
        };

    // -0.0 and 0.0 must compare equal (ADR-0008 decision 4). Unlike Rust's FiniteDouble, which
    // normalizes -0.0 to 0.0 at construction, .NET's DoubleConstant does NOT normalize (Design 13
    // accepted that divergence deliberately) — a plain double.CompareTo would put -0.0 before
    // 0.0, so the negative-zero case is handled explicitly here rather than assumed away.
    private static double NormalizeZero(double value) => value == 0.0 ? 0.0 : value;

    /// <summary>
    /// Compares two strings by Unicode scalar value (code point), not UTF-16 code unit. See the
    /// type remarks for why this differs from <see cref="string.CompareOrdinal(string,string)"/>
    /// above the BMP.
    /// </summary>
    internal static int CompareCodePoint(string a, string b)
    {
        // Fast path. UTF-16 code-unit order and code-point order disagree only where a surrogate
        // meets a code unit from U+E000 up, so when the first code units that differ are both
        // outside the surrogate range they are whole characters and their own order is the
        // answer. A string that is a prefix of the other sorts first under both orders. Every
        // other case, a surrogate at the first difference, goes to the rune-by-rune comparison
        // below, so lone surrogates keep exactly the treatment described there.
        var common = a.AsSpan().CommonPrefixLength(b.AsSpan());
        if (common == a.Length || common == b.Length)
        {
            return a.Length.CompareTo(b.Length);
        }

        return char.IsSurrogate(a[common]) || char.IsSurrogate(b[common])
            ? CompareRunes(a, b)
            : a[common].CompareTo(b[common]);
    }

    private static int CompareRunes(string a, string b)
    {
        var enumeratorA = a.EnumerateRunes();
        var enumeratorB = b.EnumerateRunes();

        while (true)
        {
            var hasA = enumeratorA.MoveNext();
            var hasB = enumeratorB.MoveNext();

            if (!hasA || !hasB)
            {
                if (hasA == hasB)
                {
                    // Both strings ended at the same length with every rune matched: scalar-value
                    // comparison alone found them equal. Design 14's "The canonical condition
                    // order" records this as a .NET-only obligation, not a divergence in
                    // behavior (ADR-0004): a C# string can hold an unpaired UTF-16 surrogate,
                    // which EnumerateRunes maps to U+FFFD, so two distinct lone-surrogate strings
                    // would otherwise compare equal — violating "two conditions that compare
                    // equal under this order are structurally identical" and reopening a crack in
                    // order independence. Rust's &str cannot represent an unpaired surrogate at
                    // all, so this ordinal fallback never fires for any string Rust can also
                    // hold — the rune-wise comparison above already decides those before this
                    // point is reached — and it does not reintroduce the UTF-16-code-unit-order
                    // divergence the design rejects, because it is reached only after scalar-value
                    // comparison has already found the strings equal.
                    return string.CompareOrdinal(a, b);
                }

                // A string that ran out first is the shorter prefix and sorts first: false < true
                // is exactly "A ended, B didn't" sorting before "B ended, A didn't".
                return hasA.CompareTo(hasB);
            }

            var comparison = enumeratorA.Current.Value.CompareTo(enumeratorB.Current.Value);
            if (comparison != 0)
            {
                return comparison;
            }
        }
    }
}
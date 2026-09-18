using System;

using PlanT.Planning;
using PlanT.Terms;

using Xunit;

namespace PlanT.Tests.Planning;

/// <summary>
/// Epic 14 Task 4: the canonical condition order (ADR-0008 decision 4), pinning the two
/// .NET-specific traps the design calls out — code-point-versus-UTF-16 string ordering and
/// <c>-0.0</c>/<c>0.0</c> double equality — plus the coarser structural rules (functor, arity,
/// constants-before-variables, variant order).
/// </summary>
public class ConditionOrderTests
{
    [Fact]
    public void CompareCodePoint_AstralCharacterVersusBmpCharacter_OrdersByCodePointNotUtf16CodeUnit()
    {
        // U+FF00 (a BMP character) versus U+1F600 (an astral character, encoded as a UTF-16
        // surrogate pair). By UTF-16 code-unit order (string.CompareOrdinal), the surrogate pair's
        // high surrogate (U+D83D) sorts BELOW U+FF00's single code unit — so a naive ordinal
        // comparison would put the astral character first. By Unicode scalar value (code point),
        // U+1F600 (128512) is far ABOVE U+FF00 (65280), so the code-point-correct order puts the
        // BMP character first. This is exactly the divergence Rust's `str::cmp` (code-point order)
        // would disagree with.
        var bmp = "＀";
        var astral = "\U0001F600";

        Assert.True(string.CompareOrdinal(astral, bmp) < 0, "sanity: UTF-16 ordinal disagrees with code-point order here");

        Assert.True(ConditionOrder.CompareCodePoint(bmp, astral) < 0);
        Assert.True(ConditionOrder.CompareCodePoint(astral, bmp) > 0);
    }

    [Fact]
    public void CompareCodePoint_DistinctUnpairedSurrogates_CompareNonZeroAndAntisymmetrically()
    {
        // A lone high surrogate and a lone low surrogate are both ill-formed UTF-16 and are
        // therefore both mapped to U+FFFD by EnumerateRunes, so scalar-value comparison alone
        // finds them equal even though the two strings are distinct. Rust's &str cannot hold an
        // unpaired surrogate at all, so no shared-language input reaches this path; per Design
        // 14's "The canonical condition order", CompareCodePoint falls back to an ordinal
        // comparison once scalar values agree, restoring the order the design's own invariant —
        // "two conditions that compare equal under this order are structurally identical" —
        // requires.
        var highSurrogate = "\uD800";
        var lowSurrogate = "\uDC00";

        Assert.NotEqual(0, ConditionOrder.CompareCodePoint(highSurrogate, lowSurrogate));
        Assert.Equal(
            Math.Sign(ConditionOrder.CompareCodePoint(highSurrogate, lowSurrogate)),
            -Math.Sign(ConditionOrder.CompareCodePoint(lowSurrogate, highSurrogate)));

        // Two different lone high surrogates: also both map to U+FFFD, so the fallback alone
        // distinguishes them.
        var otherHighSurrogate = "\uD801";
        Assert.NotEqual(0, ConditionOrder.CompareCodePoint(highSurrogate, otherHighSurrogate));
        Assert.Equal(
            Math.Sign(ConditionOrder.CompareCodePoint(highSurrogate, otherHighSurrogate)),
            -Math.Sign(ConditionOrder.CompareCodePoint(otherHighSurrogate, highSurrogate)));
    }

    [Fact]
    public void CompareCodePoint_OrdinalFallback_DoesNotPerturbTheAstralVersusBmpCodePointOrder()
    {
        // The ordinal fallback only ever runs once scalar-value comparison has already found two
        // strings equal (design 14's amended "The canonical condition order"); for the astral-vs-
        // BMP pair the scalar-value comparison decides first (U+1F600 > U+FF00), so the fallback
        // must never be reached and cannot flip this order back to UTF-16 code-unit order.
        var bmp = "＀";
        var astral = "\U0001F600";

        Assert.True(ConditionOrder.CompareCodePoint(bmp, astral) < 0);
        Assert.True(ConditionOrder.CompareCodePoint(astral, bmp) > 0);
    }

    [Fact]
    public void CompareCodePoint_EqualStrings_CompareEqual()
    {
        Assert.Equal(0, ConditionOrder.CompareCodePoint("felled", "felled"));
    }

    [Fact]
    public void CompareCodePoint_ShorterPrefix_SortsFirst()
    {
        Assert.True(ConditionOrder.CompareCodePoint("log", "logged") < 0);
    }

    [Fact]
    public void CompareConditions_NegativeZeroAndPositiveZero_CompareEqual()
    {
        // .NET's DoubleConstant does NOT normalize -0.0 to 0.0 at construction (Design 13 accepted
        // that divergence deliberately, unlike Rust's FiniteDouble), so the canonical order must
        // handle it explicitly rather than relying on construction-time normalization. A plain
        // double.CompareTo puts -0.0 before 0.0; the canonical order must not.
        var negativeZero = new Fact("d", Constant.Of(-0.0));
        var positiveZero = new Fact("d", Constant.Of(0.0));

        Assert.Equal(0, ConditionOrder.CompareConditions(negativeZero, positiveZero));
        Assert.Equal(0, ConditionOrder.CompareConditions(positiveZero, negativeZero));
    }

    [Fact]
    public void CompareConditions_DifferentFunctors_OrderByCodePoint()
    {
        var a = new Fact("alpha");
        var b = new Fact("beta");

        Assert.True(ConditionOrder.CompareConditions(a, b) < 0);
        Assert.True(ConditionOrder.CompareConditions(b, a) > 0);
    }

    [Fact]
    public void CompareConditions_SameFunctorDifferentArity_FewerArgumentsSortsFirst()
    {
        var unary = new Fact("p", Constant.Of("a"));
        var binary = new Fact("p", Constant.Of("a"), Constant.Of("b"));

        Assert.True(ConditionOrder.CompareConditions(unary, binary) < 0);
    }

    [Fact]
    public void CompareConditions_ConstantBeforeVariable()
    {
        var constant = new Fact("p", Constant.Of("a"));
        var variable = new Fact("p", new Variable("x"));

        Assert.True(ConditionOrder.CompareConditions(constant, variable) < 0);
        Assert.True(ConditionOrder.CompareConditions(variable, constant) > 0);
    }

    [Fact]
    public void CompareConditions_ConstantVariantOrder_StringThenLongThenDoubleThenBool()
    {
        var str = new Fact("p", Constant.Of("a"));
        var lng = new Fact("p", Constant.Of(1L));
        var dbl = new Fact("p", Constant.Of(1.0));
        var boolean = new Fact("p", Constant.Of(false));

        Assert.True(ConditionOrder.CompareConditions(str, lng) < 0);
        Assert.True(ConditionOrder.CompareConditions(lng, dbl) < 0);
        Assert.True(ConditionOrder.CompareConditions(dbl, boolean) < 0);
    }

    [Fact]
    public void CompareConditions_Booleans_FalseBeforeTrue()
    {
        var falseFact = new Fact("p", Constant.Of(false));
        var trueFact = new Fact("p", Constant.Of(true));

        Assert.True(ConditionOrder.CompareConditions(falseFact, trueFact) < 0);
    }

    [Fact]
    public void CompareConditions_Variables_ByNameThenGeneration()
    {
        var x = new Fact("p", new Variable("x"));
        var y = new Fact("p", new Variable("y"));

        Assert.True(ConditionOrder.CompareConditions(x, y) < 0);
    }

    [Fact]
    public void CompareConditions_StructurallyIdentical_ComparesEqual()
    {
        var a = new Fact("p", Constant.Of("a"), new Variable("x"));
        var b = new Fact("p", Constant.Of("a"), new Variable("x"));

        Assert.Equal(0, ConditionOrder.CompareConditions(a, b));
    }
}
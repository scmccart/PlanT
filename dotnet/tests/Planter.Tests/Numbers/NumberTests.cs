using System.Numerics;

using Planter.Numbers;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.Numbers;

/// <summary>
/// The arithmetic of <c>docs/designs/planner.md</c>, "Numbers": expressions, comparisons and computed
/// facts, on their own, and checked against wider integers over seeded random values.
/// </summary>
public class NumberTests
{
    private static readonly Variable A = new("a");
    private static readonly Variable E = new("e");
    private static readonly Variable H = new("h");

    private static Constant? NothingBound(Variable variable) => null;

    private static bool Compare(Operand left, Relation relation, Operand right) =>
        new Comparison(Expression.Of(left), relation, Expression.Of(right)).Holds(NothingBound);

    private static Number? Sum(Operand first, Sign sign, Operand second) =>
        Expression.Of(first).Then(sign, second).Evaluate(NothingBound);

    [Fact]
    public void ASumIsReadFromLeftToRight()
    {
        var sum = Expression.Of(A).Minus(2).Minus(1);

        Assert.Equal(Number.Of(7), sum.Evaluate(_ => Constant.Of(10)));
    }

    [Fact]
    public void ADoubleOnEitherSideGivesADouble()
    {
        Assert.Equal(Number.Of(3.0), Sum(4, Sign.Minus, Number.Of(1.0)));
        Assert.Equal(Number.Of(5.0), Sum(Number.Of(1.0), Sign.Plus, 4));
        Assert.NotEqual(Number.Of(3.0), Sum(4, Sign.Minus, 1));
    }

    [Theory]
    [InlineData(1, 9_007_199_254_740_992.0)]
    [InlineData(3, 9_007_199_254_740_996.0)]
    public void AnIntegerIsConvertedToTheNearestDoubleTiesToEven(long offset, double expected)
    {
        // 2^53 + 1 lies halfway between two doubles, and 2^53 + 3 likewise.
        Assert.Equal(Number.Of(expected), Sum(9_007_199_254_740_992 + offset, Sign.Plus, Number.Of(0.0)));
    }

    [Fact]
    public void AResultOutsideItsRangeGivesNothing()
    {
        Assert.Null(Sum(long.MaxValue, Sign.Plus, 1));
        Assert.Null(Sum(long.MinValue, Sign.Minus, 1));
        Assert.Null(Sum(Number.Of(double.MaxValue), Sign.Plus, Number.Of(double.MaxValue)));
    }

    [Fact]
    public void ALaterOperandDoesNotBringAnOverflowBack()
    {
        var sum = Expression.Of(long.MaxValue).Plus(1).Minus(1);

        Assert.Null(sum.Evaluate(NothingBound));
    }

    [Fact]
    public void AResultOfNegativeZeroIsZero()
    {
        var zero = Sum(Number.Of(-0.0), Sign.Minus, Number.Of(0.0));

        Assert.True(double.IsPositive(Assert.IsType<DoubleConstant>(zero!.Constant).Value));
    }

    [Fact]
    public void AnOperandThatIsNotANumberGivesNothing()
    {
        var health = Expression.Of(H);

        foreach (var constant in new Constant[] { Constant.Of("none"), Constant.Of(true) })
        {
            Assert.Null(health.Evaluate(_ => constant));
            Assert.Null(Number.From(constant));
            foreach (var relation in new[] { Relation.AtMost, Relation.AtLeast })
            {
                Assert.False(new Comparison(health, relation, health).Holds(_ => constant));
            }
        }

        Assert.Null(health.Evaluate(NothingBound));
    }

    [Theory]
    [InlineData(Relation.Less, true, false, false)]
    [InlineData(Relation.AtMost, true, true, false)]
    [InlineData(Relation.Greater, false, false, true)]
    [InlineData(Relation.AtLeast, false, true, true)]
    public void EachRelationHoldsWhereItShould(Relation relation, bool below, bool equal, bool above)
    {
        Assert.Equal(below, Compare(1, relation, 2));
        Assert.Equal(equal, Compare(2, relation, 2));
        Assert.Equal(above, Compare(3, relation, 2));
    }

    [Fact]
    public void AnIntegerAndADoubleAreComparedByExactValue()
    {
        Assert.True(Compare(4, Relation.AtMost, Number.Of(4.0)));
        Assert.True(Compare(4, Relation.AtLeast, Number.Of(4.0)));
        Assert.True(Compare(9_007_199_254_740_993, Relation.Greater, Number.Of(9_007_199_254_740_992.0)));
        Assert.True(Compare(Number.Of(-1.5), Relation.Less, -1));
        Assert.True(Compare(-2, Relation.Less, Number.Of(-1.5)));

        // 2^63 is one more than the largest integer, which converts to it.
        Assert.True(Compare(long.MaxValue, Relation.Less, Number.Of(9_223_372_036_854_775_808.0)));
        Assert.True(Compare(long.MinValue, Relation.AtLeast, Number.Of(-9_223_372_036_854_775_808.0)));
        Assert.True(Compare(long.MinValue, Relation.Greater, Number.Of(-1e300)));
    }

    [Fact]
    public void ExpressionsAreEqualOnlyWhenWrittenAlike()
    {
        static Expression Health() => Expression.Of(H);

        Assert.Equal(Health().Minus(3), Health().Minus(3));
        Assert.Equal(Health().Minus(3).GetHashCode(), Health().Minus(3).GetHashCode());
        Assert.NotEqual(Health().Minus(2).Minus(1), Health().Minus(3));
        Assert.NotEqual(Health().Plus(-3), Health().Minus(3));
    }

    [Fact]
    public void AnEffectWithoutASumIsAFact()
    {
        var effect = Effect.Of("hp", Expression.Of(E), Expression.Of(3));

        Assert.Equal(new Fact("hp", E, Constant.Of(3)), Assert.IsType<FactEffect>(effect).Fact);
        Assert.Equal(effect, Effect.Of(new Fact("hp", E, Constant.Of(3))));
        Assert.Throws<ArgumentException>(() => Effect.Of(" "));
    }

    [Fact]
    public void NumbersDisplayAsTheLanguageWritesThem()
    {
        var effect = Effect.Of("hp", E, Expression.Of(H).Minus(-5));

        Assert.Equal("hp(?e, ?h - -5)", effect.ToString());
        Assert.Equal(2, effect.Arity);
        Assert.Equal("?h <= 0", new Comparison(Expression.Of(H), Relation.AtMost, Expression.Of(0)).ToString());
    }

    [Fact]
    public void ADoubleThatIsNotFiniteAndAnUndefinedSignOrRelationAreRejected()
    {
        Assert.Throws<ArgumentException>(() => Number.Of(double.NaN));
        Assert.Throws<ArgumentException>(() => Number.Of(double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => Expression.Of(1).Then((Sign)2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new Comparison(Expression.Of(1), (Relation)4, Expression.Of(1)));
    }

    // Small values, any value, and values next to either end of the range.
    private static long RandomInteger(Random random) => random.Next(4) switch
    {
        0 => random.Next(-20, 20),
        1 => random.NextInt64(long.MinValue, long.MaxValue),
        2 => long.MaxValue - random.Next(4),
        _ => long.MinValue + random.Next(4),
    };

    [Fact]
    public void AnIntegerSumIsExactOrNothing()
    {
        var random = new Random(21);
        for (var round = 0; round < 2_000; round++)
        {
            var first = RandomInteger(random);
            var sum = Expression.Of(first);
            BigInteger? expected = first;
            for (var operands = random.Next(5); operands > 0; operands--)
            {
                var plus = random.Next(2) == 0;
                var operand = RandomInteger(random);
                sum = sum.Then(plus ? Sign.Plus : Sign.Minus, operand);
                expected = expected is { } total ? (plus ? total + operand : total - operand) : null;
                if (expected < long.MinValue || expected > long.MaxValue)
                {
                    expected = null;
                }
            }

            Assert.Equal(expected is { } value ? Number.Of((long)value) : null, sum.Evaluate(NothingBound));
        }
    }

    // The double is mantissa * 2^exponent, which a BigInteger holds exactly once both sides are
    // scaled, and the integer is often right beside it.
    [Fact]
    public void RandomIntegersAndDoublesAreComparedByExactValue()
    {
        var random = new Random(53);
        for (var round = 0; round < 5_000; round++)
        {
            var mantissa = random.NextInt64(-(1L << 53), (1L << 53) + 1);
            var exponent = random.Next(-12, 13);
            var real = mantissa * Math.Pow(2, exponent);
            var scale = BigInteger.One << Math.Max(-exponent, 0);
            var scaled = new BigInteger(mantissa) << Math.Max(exponent, 0);

            var beside = (scaled / scale) + random.Next(-2, 3);
            var integer = random.Next(3) > 0 && beside >= long.MinValue && beside <= long.MaxValue
                ? (long)beside
                : RandomInteger(random);
            var order = (integer * scale).CompareTo(scaled);

            foreach (var (relation, mirrored, expected) in new[]
                     {
                         (Relation.Less, Relation.Greater, order < 0),
                         (Relation.AtMost, Relation.AtLeast, order <= 0),
                         (Relation.Greater, Relation.Less, order > 0),
                         (Relation.AtLeast, Relation.AtMost, order >= 0),
                     })
            {
                Assert.Equal(expected, Compare(integer, relation, Number.Of(real)));
                Assert.Equal(expected, Compare(Number.Of(real), mirrored, integer));
            }
        }
    }
}
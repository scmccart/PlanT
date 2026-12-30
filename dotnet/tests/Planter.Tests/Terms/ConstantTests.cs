using Planter.Terms;

using Xunit;

namespace Planter.Tests.Terms;

public class ConstantTests
{
    [Fact]
    public void StringConstant_SameValue_AreEqualWithSameHash()
    {
        var a = new StringConstant("oak3");
        var b = new StringConstant("oak3");

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void StringConstant_DifferentValue_AreNotEqual()
    {
        Assert.NotEqual(new StringConstant("oak3"), new StringConstant("birch7"));
    }

    [Fact]
    public void LongConstant_SameValue_AreEqualWithSameHash()
    {
        var a = new LongConstant(42);
        var b = new LongConstant(42);

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void DoubleConstant_SameValue_AreEqualWithSameHash()
    {
        var a = new DoubleConstant(4.5);
        var b = new DoubleConstant(4.5);

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void BoolConstant_SameValue_AreEqualWithSameHash()
    {
        var a = new BoolConstant(true);
        var b = new BoolConstant(true);

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void LongConstant_And_DoubleConstant_WithEquivalentNumericValue_AreNotEqual()
    {
        Constant longOne = new LongConstant(1);
        Constant doubleOne = new DoubleConstant(1.0);

        Assert.NotEqual(longOne, doubleOne);
    }

    [Fact]
    public void StringConstant_And_BoolConstant_WithEquivalentTextualValue_AreNotEqual()
    {
        Constant stringTrue = new StringConstant("true");
        Constant boolTrue = new BoolConstant(true);

        Assert.NotEqual(stringTrue, boolTrue);
    }

    [Fact]
    public void StringConstant_And_LongConstant_WithEquivalentTextualValue_AreNotEqual()
    {
        Constant stringOne = new StringConstant("1");
        Constant longOne = new LongConstant(1);

        Assert.NotEqual(stringOne, longOne);
    }

    [Fact]
    public void StringConstant_EmptyValue_ThrowsArgumentException()
    {
        var exception = Assert.Throws<ArgumentException>(() => new StringConstant(""));

        Assert.Contains("empty", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(NonFiniteDoubles))]
    public void DoubleConstant_NonFiniteValue_ThrowsArgumentException(double value)
    {
        var exception = Assert.Throws<ArgumentException>(() => new DoubleConstant(value));

        Assert.Contains("finite", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(value.ToString(System.Globalization.CultureInfo.InvariantCulture), exception.Message);
    }

    public static TheoryData<double> NonFiniteDoubles => new()
    {
        double.NaN,
        double.PositiveInfinity,
        double.NegativeInfinity,
    };

    [Fact]
    public void Of_Helpers_ProduceEquivalentValuesToConstructors()
    {
        Assert.Equal(new StringConstant("oak3"), Constant.Of("oak3"));
        Assert.Equal(new LongConstant(42), Constant.Of(42L));
        Assert.Equal(new DoubleConstant(4.5), Constant.Of(4.5));
        Assert.Equal(new BoolConstant(true), Constant.Of(true));
    }

    [Fact]
    public void ToString_RendersReferenceNotation()
    {
        Assert.Equal("oak3", new StringConstant("oak3").ToString());
        Assert.Equal("42", new LongConstant(42).ToString());
        Assert.Equal("4.5", new DoubleConstant(4.5).ToString());
        Assert.Equal("true", new BoolConstant(true).ToString());
        Assert.Equal("false", new BoolConstant(false).ToString());
    }
}
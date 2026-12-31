using System.Globalization;

using Planter.Operators;

using Xunit;

namespace Planter.Tests.Operators;

public class CostTests
{
    [Theory]
    [MemberData(nameof(InvalidValues))]
    public void Constructor_InvalidValue_ThrowsArgumentOutOfRangeException(double value)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => new Cost(value));

        Assert.Contains("finite", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("non-negative", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(value.ToString(CultureInfo.InvariantCulture), exception.Message);
    }

    [Theory]
    [MemberData(nameof(InvalidValues))]
    public void ImplicitConversion_InvalidValue_ThrowsArgumentOutOfRangeException(double value)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            Cost cost = value;
            return cost;
        });

        Assert.Contains("finite", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("non-negative", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    public static TheoryData<double> InvalidValues => new()
    {
        -1,
        -0.0001,
        double.NegativeInfinity,
        double.PositiveInfinity,
        double.NaN,
    };

    [Fact]
    public void Constructor_Zero_IsLegal()
    {
        var cost = new Cost(0);

        Assert.Equal(0, cost.Value);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    [InlineData(4.5)]
    [InlineData(1000.0)]
    public void Constructor_PositiveValue_RoundTrips(double value)
    {
        var cost = new Cost(value);

        Assert.Equal(value, cost.Value);
    }

    [Fact]
    public void ImplicitConversion_PositiveValue_RoundTrips()
    {
        Cost cost = 4;

        Assert.Equal(4, cost.Value);
    }

    [Fact]
    public void SameValue_AreEqualWithSameHash()
    {
        var a = new Cost(4.5);
        var b = new Cost(4.5);

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }
}
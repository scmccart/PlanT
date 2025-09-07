using System;

using PlanT;

using Xunit;

namespace PlanT.Tests;

public class TypeFullNameComparerTests
{
    [Fact]
    public void Compare_SameType_ReturnsZero()
    {
        var comparer = TypeFullNameComparer.Instance;
        var result = comparer.Compare(typeof(string), typeof(string));
        Assert.Equal(0, result);
    }

    [Fact]
    public void Compare_DifferentTypes_ReturnsNonZero()
    {
        var comparer = TypeFullNameComparer.Instance;
        var result = comparer.Compare(typeof(string), typeof(int));
        Assert.NotEqual(0, result);
    }

    [Fact]
    public void Compare_NullX_ReturnsNegative()
    {
        var comparer = TypeFullNameComparer.Instance;
        var result = comparer.Compare(null, typeof(string));
        Assert.True(result < 0);
    }

    [Fact]
    public void Compare_NullY_ReturnsPositive()
    {
        var comparer = TypeFullNameComparer.Instance;
        var result = comparer.Compare(typeof(string), null);
        Assert.True(result > 0);
    }

    [Fact]
    public void Compare_BothNull_ReturnsZero()
    {
        var comparer = TypeFullNameComparer.Instance;
        var result = comparer.Compare(null, null);
        Assert.Equal(0, result);
    }

    [Fact]
    public void Compare_OrdersByFullNameOrdinal()
    {
        var comparer = TypeFullNameComparer.Instance;
        // System.Int32 comes before System.String in ordinal order
        var result = comparer.Compare(typeof(int), typeof(string));
        Assert.True(result < 0);
        result = comparer.Compare(typeof(string), typeof(int));
        Assert.True(result > 0);
    }
}
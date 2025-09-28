using System.Collections;

namespace PlanT.Tests;

public class FactEqualityComparerTests
{
    [Fact]
    public void Equals_SameReference_ReturnsTrue()
    {
        IStructuralEquatable fact = ("light", 1);

        var result = FactEqualityComparer.Instance.Equals(fact, fact);

        Assert.True(result);
    }

    [Fact]
    public void Equals_NullArguments_ReturnsFalse()
    {
        IStructuralEquatable fact = ("fill", 2);

        Assert.False(FactEqualityComparer.Instance.Equals(fact, null));
        Assert.False(FactEqualityComparer.Instance.Equals(null, fact));
    }

    [Fact]
    public void Equals_DifferentRuntimeTypes_ReturnsFalse()
    {
        IStructuralEquatable first = ("burner", 3);
        IStructuralEquatable second = (3, "burner");

        var result = FactEqualityComparer.Instance.Equals(first, second);

        Assert.False(result);
    }

    [Fact]
    public void Equals_StructurallyEqualFacts_ReturnsTrue()
    {
        IStructuralEquatable first = ("kettle", 4);
        IStructuralEquatable second = ("kettle", 4);

        var result = FactEqualityComparer.Instance.Equals(first, second);

        Assert.True(result);
    }

    [Fact]
    public void Equals_DifferentValues_ReturnsFalse()
    {
        IStructuralEquatable first = ("kettle", 5);
        IStructuralEquatable second = ("kettle", 6);

        var result = FactEqualityComparer.Instance.Equals(first, second);

        Assert.False(result);
    }

    [Fact]
    public void GetHashCode_StructurallyEqualFacts_ReturnsSameHash()
    {
        IStructuralEquatable first = ("boil", 7);
        IStructuralEquatable second = ("boil", 7);

        var hash1 = FactEqualityComparer.Instance.GetHashCode(first);
        var hash2 = FactEqualityComparer.Instance.GetHashCode(second);

        Assert.Equal(hash1, hash2);
    }
}
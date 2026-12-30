using Planter.Terms;

using Xunit;

namespace Planter.Tests.Terms;

public class VariableTests
{
    [Fact]
    public void PublicConstructor_AlwaysProducesGenerationZero()
    {
        var variable = new Variable("tree");

        Assert.Equal(0, variable.Generation);
        Assert.Equal("tree", variable.Name);
    }

    [Fact]
    public void SameNameAndGeneration_AreEqualWithSameHash()
    {
        var a = new Variable("tree");
        var b = new Variable("tree");

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void DifferentName_AreNotEqual()
    {
        Assert.NotEqual(new Variable("tree"), new Variable("who"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyOrWhitespaceName_ThrowsArgumentException(string name)
    {
        var exception = Assert.Throws<ArgumentException>(() => new Variable(name));

        Assert.Contains("empty", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ToString_RendersReferenceNotation()
    {
        Assert.Equal("?tree", new Variable("tree").ToString());
    }
}
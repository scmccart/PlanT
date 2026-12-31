using Planter.Terms;

using Xunit;

namespace Planter.ScenarioTests;

public class TermParserTests
{
    [Fact]
    public void ParseFact_IdentifierArgument_ReturnsStringConstant()
    {
        Assert.Equal(new Fact("f", Constant.Of("abc")), TermParser.ParseFact("f(abc)"));
    }

    [Fact]
    public void ParseFact_IntegerArgument_ReturnsLongConstant()
    {
        Assert.Equal(new Fact("f", Constant.Of(42L)), TermParser.ParseFact("f(42)"));
    }

    [Fact]
    public void ParseFact_DecimalArgument_ReturnsDoubleConstant()
    {
        Assert.Equal(new Fact("f", Constant.Of(4.5)), TermParser.ParseFact("f(4.5)"));
    }

    [Fact]
    public void ParseFact_TrueArgument_ReturnsBoolConstantTrue()
    {
        Assert.Equal(new Fact("f", Constant.Of(true)), TermParser.ParseFact("f(true)"));
    }

    [Fact]
    public void ParseFact_FalseArgument_ReturnsBoolConstantFalse()
    {
        Assert.Equal(new Fact("f", Constant.Of(false)), TermParser.ParseFact("f(false)"));
    }

    [Fact]
    public void ParseFact_NegativeInteger_ReturnsNegativeLongConstant()
    {
        Assert.Equal(new Fact("cost", Constant.Of(-3L)), TermParser.ParseFact("cost(-3)"));
    }

    [Fact]
    public void ParseFact_NegativeDecimal_ReturnsNegativeDoubleConstant()
    {
        Assert.Equal(new Fact("cost", Constant.Of(-4.5)), TermParser.ParseFact("cost(-4.5)"));
    }

    [Fact]
    public void ParseFact_MultiArg_ReturnsArgumentsInOrder()
    {
        Assert.Equal(
            new Fact("at", Constant.Of("agent"), Constant.Of("camp")),
            TermParser.ParseFact("at(agent, camp)"));
    }

    [Fact]
    public void ParseFact_VariableArgument_ReturnsVariable()
    {
        Assert.Equal(new Fact("mature", new Variable("tree")), TermParser.ParseFact("mature(?tree)"));
    }

    [Fact]
    public void ParseFact_MixedVariableAndConstant_ReturnsBoth()
    {
        Assert.Equal(
            new Fact("owns", new Variable("who"), Constant.Of("axe")),
            TermParser.ParseFact("owns(?who, axe)"));
    }

    [Fact]
    public void ParseFact_BareFunctor_ReturnsZeroArityFact()
    {
        Assert.Equal(new Fact("axeAvailable"), TermParser.ParseFact("axeAvailable"));
    }

    [Fact]
    public void ParseFact_EmptyParens_ThrowsTermParseException()
    {
        // The grammar requires at least one arg once "(" opens: "(" arg { "," arg } ")".
        var exception = Assert.Throws<TermParseException>(() => TermParser.ParseFact("hasAxe()"));

        Assert.Equal("hasAxe()", exception.Input);
        Assert.Equal(7, exception.Position);
    }

    [Fact]
    public void ParseFact_ToleratesWhitespaceAroundArgsAndCommas()
    {
        Assert.Equal(
            new Fact("at", Constant.Of("agent"), Constant.Of("camp")),
            TermParser.ParseFact("at( agent , camp )"));
    }

    [Fact]
    public void ParseFact_NestedCompound_ThrowsTermParseException_AtInnerParen()
    {
        var exception = Assert.Throws<TermParseException>(() => TermParser.ParseFact("f(g(x))"));

        Assert.Equal("f(g(x))", exception.Input);
        Assert.Equal(3, exception.Position);
        Assert.Contains("flat", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("f(", 2)]
    [InlineData("f(a,)", 4)]
    [InlineData("f a", 2)]
    [InlineData("?", 0)]
    [InlineData("f(a) extra", 5)]
    [InlineData("f(@)", 2)]
    public void ParseFact_MalformedInput_ThrowsTermParseException_AtExpectedPosition(string input, int position)
    {
        var exception = Assert.Throws<TermParseException>(() => TermParser.ParseFact(input));

        Assert.Equal(input, exception.Input);
        Assert.Equal(position, exception.Position);
        Assert.Contains(input, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseGroundFact_AllConstants_ReturnsGroundFact()
    {
        Assert.Equal(
            new GroundFact("at", Constant.Of("agent"), Constant.Of("camp")),
            TermParser.ParseGroundFact("at(agent, camp)"));
    }

    [Fact]
    public void ParseGroundFact_ZeroArity_ReturnsGroundFact()
    {
        Assert.Equal(new GroundFact("axeAvailable"), TermParser.ParseGroundFact("axeAvailable"));
    }

    [Fact]
    public void ParseGroundFact_ContainsVariable_ThrowsTermParseException_AtVariablePosition()
    {
        var exception = Assert.Throws<TermParseException>(() => TermParser.ParseGroundFact("mature(?tree)"));

        Assert.Equal("mature(?tree)", exception.Input);
        Assert.Equal(7, exception.Position);
        Assert.Contains("?tree", exception.Message, StringComparison.Ordinal);
    }
}
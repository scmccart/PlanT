using Planter.Operators;
using Planter.Terms;

using Xunit;

using static Planter.Tests.Language.Loading;

namespace Planter.Tests.Language;

/// <summary>
/// Loading operator clauses: the domain-language spec's "Operator clauses define operator
/// schemas" and "Operator costs are static numbers".
/// </summary>
public class LoadOperatorsTests
{
    private const string Full =
        "operator ChopLog(?tree) cost 4 needs mature(?tree), hasAxe adds log(?tree), felled(?tree) drops mature(?tree).";

    // --- Operator clauses define operator schemas ----------------------------------------------

    [Fact]
    public void AFullOperator()
    {
        var schema = OnlySchema(Full);

        Assert.Equal("ChopLog", schema.Name);
        Assert.Equal([Var("tree")], schema.Parameters);
        Assert.Equal(Bits(4.0), Bits(StaticCostOf(schema)));
        Assert.Equal([new Fact("mature", Var("tree")), new Fact("hasAxe")], schema.Preconditions);
        Assert.Equal([new Fact("log", Var("tree")), new Fact("felled", Var("tree"))], schema.AddList);
        Assert.Equal([new Fact("mature", Var("tree"))], schema.DeleteList);
    }

    [Fact]
    public void AnOperatorWithoutParametersOrSections()
    {
        var schema = OnlySchema("operator Wait.");

        Assert.Equal("Wait", schema.Name);
        Assert.Empty(schema.Parameters);
        Assert.Empty(schema.Preconditions);
        Assert.Empty(schema.AddList);
        Assert.Empty(schema.DeleteList);
        Assert.Equal(Bits(1.0), Bits(StaticCostOf(schema)));
    }

    [Fact]
    public void SectionsInAnotherOrder_LoadToTheSameSchema()
    {
        var reordered = OnlySchema(
            "operator ChopLog(?tree) drops mature(?tree) adds log(?tree), felled(?tree) needs mature(?tree), hasAxe cost 4.");
        var conventional = OnlySchema(Full);

        Assert.Equal(conventional, reordered);
        Assert.Equal(Bits(StaticCostOf(conventional)), Bits(StaticCostOf(reordered)));
    }

    [Fact]
    public void ARepeatedSection_IsRejectedAtTheSecondWord()
    {
        Assert.Equal(
            ("duplicateSection", 4, 5),
            SyntaxError("operator ChopLog(?tree)\n    needs mature(?tree)\n    adds log(?tree)\n    needs hasAxe."));

        // Raised when the word is read, before its contents are parsed.
        Assert.Equal(("duplicateSection", 1, 19), SyntaxError("operator A cost 1 cost ;"));
    }

    [Theory]
    [InlineData("operator Chop(oak3).", 15)]
    [InlineData("operator Chop(?x, 4).", 19)]
    [InlineData("operator Chop(\"oak3\").", 15)]
    [InlineData("operator Chop(true).", 15)]
    [InlineData("operator Chop(cost).", 15)]
    [InlineData("operator Chop(2.5).", 15)]
    public void AParameterThatIsNotAVariable_IsRejectedAtThatToken(string text, int column) =>
        Assert.Equal(("parameterNotVariable", 1, column), SyntaxError(text));

    [Fact]
    public void ParameterListPunctuation()
    {
        Assert.Equal(("emptyArguments", 1, 15), SyntaxError("operator Chop()."));
        Assert.Equal(("unexpectedToken", 1, 18), SyntaxError("operator Chop(?x ?y)."));
        Assert.Equal(("unexpectedToken", 1, 18), SyntaxError("operator Chop(?x,)."));
        Assert.Equal(("unexpectedToken", 1, 18), SyntaxError("operator Chop(?x)(?y)."));
        Assert.Equal(("unexpectedEndOfText", 1, 17), SyntaxError("operator Chop(?x"));
    }

    [Fact]
    public void OperatorNamesAndSectionTerms_FollowTheIdentifierRules()
    {
        Assert.Equal(("reservedWord", 1, 10), SyntaxError("operator cost."));
        Assert.Equal(("unexpectedToken", 1, 10), SyntaxError("operator ?x."));
        Assert.Equal(("unexpectedEndOfText", 1, 9), SyntaxError("operator"));
        Assert.Equal(("reservedWord", 1, 21), SyntaxError("operator Chop needs cost."));
        Assert.Equal(("unexpectedToken", 1, 21), SyntaxError("operator Chop needs ."));
        Assert.Equal(("unexpectedToken", 1, 22), SyntaxError("operator Chop adds a,."));
        Assert.Equal(("unexpectedToken", 1, 15), SyntaxError("operator Chop rested."));
        Assert.Equal(("unexpectedToken", 1, 15), SyntaxError("operator Chop operator."));
        Assert.Equal(("unexpectedEndOfText", 1, 26), SyntaxError("operator Chop adds rested"));
    }

    [Fact]
    public void NoDeclarations_AreNeeded()
    {
        // `sharp` appears once, in one operator's `needs`, and nowhere else.
        var schema = OnlySchema("operator Chop needs sharp adds chopped.");

        Assert.Equal([new Fact("sharp")], schema.Preconditions);
    }

    [Fact]
    public void ConstantsAndVariables_MixInSectionTerms()
    {
        var schema = OnlySchema("operator Walk(?to) needs at(agent, \"camp\", 3, 2.5, true) adds at(agent, ?to).");

        Assert.Equal(
            [Str("agent"), Str("camp"), new LongConstant(3), new DoubleConstant(2.5), new BoolConstant(true)],
            schema.Preconditions[0].Arguments);
        Assert.Equal([Str("agent"), Var("to")], schema.PlainAdds[0].Arguments);
    }

    [Fact]
    public void ARepeatedParameter_LoadsAsTheApiAcceptsIt()
    {
        // The language adds no rule beyond its syntax: .NET's schema registration accepts a
        // repeated parameter, so the text loads (the domain-language change's task 5.4 pins
        // whatever all three APIs agree on).
        var schema = OnlySchema("operator Pair(?x, ?x) needs p(?x) adds q(?x).");

        Assert.Equal([Var("x"), Var("x")], schema.Parameters);
    }

    // --- Operator costs are static numbers -----------------------------------------------------

    [Fact]
    public void TheDefaultCost_IsOne() =>
        Assert.Equal(Bits(1.0), Bits(StaticCostOf(OnlySchema("operator Rest adds rested."))));

    [Fact]
    public void AFractionalCost() =>
        Assert.Equal(Bits(2.5), Bits(StaticCostOf(OnlySchema("operator Rest cost 2.5 adds rested."))));

    [Fact]
    public void ACostBeforeTheTerminatingPeriod()
    {
        var schemas = Loaded("operator Chop cost 4.operator Split cost 3.5.").Schemas.Schemas;

        Assert.Equal(2, schemas.Count);
        Assert.Equal(Bits(4.0), Bits(StaticCostOf(schemas[0])));
        Assert.Equal(Bits(3.5), Bits(StaticCostOf(schemas[1])));
    }

    [Fact]
    public void AnIntegerCost_BecomesTheDoubleOfTheSameValue()
    {
        Assert.Equal(Bits(7.0), Bits(StaticCostOf(OnlySchema("operator Rest cost 7."))));

        // The integer 1E17 and the double 1E+17 are the same cost.
        var integer = OnlySchema("operator Rest cost 100000000000000000.");
        var scientific = OnlySchema("operator Rest cost 1E+17.");
        Assert.Equal(new Cost(1e17), Evaluate(integer));
        Assert.Equal(Evaluate(scientific), Evaluate(integer));

        // Beyond 2^53 an integer cost becomes the nearest double.
        Assert.Equal(Bits(9_007_199_254_740_992.0), Bits(StaticCostOf(OnlySchema("operator Rest cost 9007199254740993."))));
    }

    [Fact]
    public void ANegativeCost_IsRejectedAtTheLiteral()
    {
        Assert.Equal(("invalidCost", 1, 20), SyntaxError("operator Chop cost -1."));
        Assert.Equal(("invalidCost", 1, 20), SyntaxError("operator Chop cost -0.5."));
        Assert.Equal(("invalidCost", 1, 20), SyntaxError("operator Chop cost -5E-324."));
    }

    [Theory]
    [InlineData("operator Rest cost -0.")]
    [InlineData("operator Rest cost -0.0.")]
    [InlineData("operator Rest cost -1E-400.")]
    [InlineData("operator Rest cost 0.")]
    public void ACostIsJudgedByValue_SoNegativeZeroAndUnderflowAreACostOfZero(string text) =>
        Assert.Equal(Bits(0.0), Bits(StaticCostOf(OnlySchema(text))));

    [Fact]
    public void ACost_MustBeANumber()
    {
        Assert.Equal(("unexpectedToken", 1, 20), SyntaxError("operator Chop cost x."));
        Assert.Equal(("unexpectedToken", 1, 20), SyntaxError("operator Chop cost \"4\"."));
        Assert.Equal(("unexpectedEndOfText", 1, 19), SyntaxError("operator Chop cost"));
        Assert.Equal(("numberOutOfRange", 1, 20), SyntaxError("operator Chop cost 1E309."));
    }
}
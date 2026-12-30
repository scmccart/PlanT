using Planter.Language;
using Planter.Terms;

using Xunit;

using static Planter.Tests.Language.Loading;

namespace Planter.Tests.Language;

/// <summary>
/// Loading clauses, terms, and facts: the domain-language spec's "A file is a sequence of
/// clauses", "Terms are flat and constants type themselves by shape", "Identifiers are ASCII",
/// "Quoted strings write any string constant", and "Fact clauses form the initial state".
/// </summary>
public class LoadFactsTests
{
    // --- A file is a sequence of clauses -------------------------------------------------------

    [Fact]
    public void MixedClauses_LoadInAnyOrder()
    {
        var document = Loaded("?- hasFirewood.\nmature(oak3).\noperator Chop needs hasAxe adds hasFirewood.\naxeAvailable.\n");

        Assert.Equal(StateOf(new GroundFact("mature", Str("oak3")), new GroundFact("axeAvailable")), document.State);
        Assert.Single(document.Schemas.Schemas);
        Assert.Single(document.Goals);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n\t\r\n")]
    [InlineData("// a comment\n\n// another, no line feed")]
    public void AnEmptyText_OrOnlyWhitespaceAndComments_IsTheEmptyLoaded(string text)
    {
        var document = Loaded(text);

        Assert.Equal(0, document.State.Count);
        Assert.Empty(document.Schemas.Schemas);
        Assert.Empty(document.Goals);
    }

    [Fact]
    public void Layout_IsFree()
    {
        const string oneLine = "operator ChopLog(?tree) cost 4 needs mature(?tree), hasAxe adds log(?tree).";
        const string spread = "operator // keyword\nChopLog\n( ?tree ) // parameters\ncost\t4\nneeds mature (\n?tree\n) ,hasAxe\nadds log(?tree)\n.";

        Assert.Equal(Loaded(oneLine), Loaded(spread));
    }

    [Fact]
    public void AMissingPeriod_IsAnErrorWhereThePeriodWasExpected()
    {
        Assert.Equal(("unexpectedToken", 2, 1), SyntaxError("mature(oak3)\naxeAvailable."));
        Assert.Equal(("unexpectedEndOfText", 3, 1), SyntaxError("mature(oak3).\naxeAvailable\n"));
        Assert.Equal(("unexpectedEndOfText", 1, 7), SyntaxError("hasAxe"));
    }

    [Fact]
    public void AClause_CannotStartWithPunctuationOrAConstant()
    {
        Assert.Equal(("unexpectedToken", 1, 1), SyntaxError("(a)."));
        Assert.Equal(("unexpectedToken", 1, 1), SyntaxError("42."));
        Assert.Equal(("unexpectedToken", 1, 1), SyntaxError("\"a\"."));
        Assert.Equal(("unexpectedToken", 1, 1), SyntaxError("?x."));
        Assert.Equal(("unexpectedToken", 1, 1), SyntaxError("."));
    }

    // --- Terms are flat and constants type themselves by shape ---------------------------------

    [Fact]
    public void ConstantKinds()
    {
        Assert.Equal(
            [Str("sensor1"), new LongConstant(42), new DoubleConstant(4.5), new BoolConstant(true)],
            OnlyFact("reading(sensor1, 42, 4.5, true).").Arguments);
        Assert.Equal([new BoolConstant(false)], OnlyFact("flag(false).").Arguments);
    }

    [Fact]
    public void NegativeAndExponentNumbers() =>
        Assert.Equal(
            [new LongConstant(-3), new DoubleConstant(-4.5), new DoubleConstant(1e17)],
            OnlyFact("offset(-3, -4.5, 1E+17).").Arguments);

    [Fact]
    public void AnIntegerAndAnIntegralDouble_AreDifferentConstants()
    {
        var document = Loaded("weight(log, 4.0).\nweight(log, 4).\n");

        Assert.Equal(2, document.State.Count);
        Assert.True(document.State.Contains(new GroundFact("weight", Str("log"), new DoubleConstant(4.0))));
        Assert.True(document.State.Contains(new GroundFact("weight", Str("log"), new LongConstant(4))));
    }

    [Fact]
    public void NegativeZero_IsTheDoubleZero_AndMinusZeroTheIntegerZero()
    {
        Assert.Equal([new DoubleConstant(0.0)], OnlyFact("level(-0.0).").Arguments);
        Assert.Equal([new LongConstant(0)], OnlyFact("level(-0).").Arguments);
    }

    [Fact]
    public void AZeroArgumentTerm_IsABareFunctor()
    {
        var fact = OnlyFact("axeAvailable.");

        Assert.Equal("axeAvailable", fact.Functor);
        Assert.Empty(fact.Arguments);
    }

    [Fact]
    public void EmptyParentheses_AreRejectedAtTheClosingParenthesis() =>
        Assert.Equal(("emptyArguments", 1, 8), SyntaxError("hasAxe()."));

    [Fact]
    public void ANestedTerm_IsRejectedAtItsOpeningParenthesis()
    {
        Assert.Equal(("nestedTerm", 1, 4), SyntaxError("f(g(x))."));
        Assert.Equal(("nestedTerm", 1, 18), SyntaxError("holds(agent, item(axe))."));
        Assert.Equal(("nestedTerm", 1, 4), SyntaxError("f(1(x))."));
    }

    [Fact]
    public void AnIntegerOutOfRange_IsRejectedAtTheLiteral() =>
        Assert.Equal(("integerOutOfRange", 1, 13), SyntaxError("count(logs, 9223372036854775808)."));

    [Fact]
    public void ArgumentLists_NeedCommasAndAClosingParenthesis()
    {
        Assert.Equal(("unexpectedToken", 1, 13), SyntaxError("mature(oak3 birch7)."));
        Assert.Equal(("unexpectedToken", 1, 10), SyntaxError("at(agent,)."));
        Assert.Equal(("unexpectedToken", 1, 4), SyntaxError("at(,agent)."));
        Assert.Equal(("unexpectedEndOfText", 1, 9), SyntaxError("at(agent"));
    }

    [Fact]
    public void AnErrorFromATokensOwnText_IsRaisedWhenTheTokenIsRead()
    {
        // Neither is an unexpectedToken: the token's own error wins (docs/designs/language.md,
        // "Verified by a spike").
        Assert.Equal(("reservedWord", 1, 13), SyntaxError("mature(oak3 ?cost)."));
        Assert.Equal(("malformedNumber", 1, 13), SyntaxError("mature(oak3 3rd)."));
    }

    // --- Identifiers are ASCII -----------------------------------------------------------------

    [Fact]
    public void AnUnderscoreInAName() =>
        Assert.Equal(StateOf(new GroundFact("fire_wood", Str("log_1"))), Loaded("fire_wood(log_1).").State);

    [Fact]
    public void ANonAsciiLetterInAName_IsRejectedAtThatCharacter()
    {
        Assert.Equal(("unexpectedCharacter", 1, 4), SyntaxError("café(open)."));
        Assert.Equal(("unexpectedCharacter", 1, 16), SyntaxError("at(agent, lobbyé)."));
    }

    // --- Quoted strings write any string constant ----------------------------------------------

    [Fact]
    public void AStringThatLooksLikeANumber_IsAString() =>
        Assert.Equal([Str("vault"), Str("0042")], OnlyFact("code(vault, \"0042\").").Arguments);

    [Fact]
    public void AStringWithASpace() =>
        Assert.Equal([Str("guard"), Str("Old Tom")], OnlyFact("name(guard, \"Old Tom\").").Arguments);

    [Fact]
    public void QuotedAndBareForms_Agree() =>
        Assert.Equal(
            StateOf(new GroundFact("at", Str("guard"), Str("lobby"))),
            Loaded("at(guard, lobby).\nat(guard, \"lobby\").\nat(\"guard\", \"lobby\").").State);

    [Fact]
    public void Escapes() =>
        Assert.Equal(
            [Str("guard"), Str("say \"hi\" \\ bye")],
            OnlyFact("said(guard, \"say \\\"hi\\\" \\\\ bye\").").Arguments);

    [Fact]
    public void ALineFeedEscape() =>
        Assert.Equal(
            [Str("sign"), Str("Keep out.\nNo chopping.")],
            OnlyFact("note(sign, \"Keep out.\\nNo chopping.\").").Arguments);

    [Fact]
    public void AnUnterminatedString_IsRejectedAtItsOpeningQuote()
    {
        // Ended by the line feed on its own line.
        Assert.Equal(("unterminatedString", 2, 14), SyntaxError("axeAvailable.\nlabel(guard, \"Old Tom).\nready.\n"));

        // Ended by the end of the text.
        Assert.Equal(("unterminatedString", 2, 14), SyntaxError("axeAvailable.\nlabel(guard, \"Old Tom)."));
    }

    [Fact]
    public void ALineBreakInsideAString_IsAnUnterminatedString_EvenWithAQuoteOnALaterLine()
    {
        Assert.Equal(("unterminatedString", 1, 12), SyntaxError("note(sign, \"Keep out.\nNo chopping.\")."));
        Assert.Equal(("unterminatedString", 1, 12), SyntaxError("note(sign, \"Keep out.\r\nNo chopping.\")."));
    }

    [Fact]
    public void AnUnknownEscape_IsRejectedAtTheBackslash() =>
        Assert.Equal(("invalidEscape", 1, 21), SyntaxError("note(sign, \"Keep out\\tNo chopping\")."));

    [Fact]
    public void ABlankString_IsRejectedAtItsOpeningQuote()
    {
        Assert.Equal(("blankString", 1, 13), SyntaxError("name(guard, \" \t\r \")."));
        Assert.Equal(("blankString", 1, 13), SyntaxError("name(guard, \"\")."));
        Assert.Equal(("blankString", 1, 13), SyntaxError("name(guard, \"\x00A0\")."));

        // The blank check runs after the escapes are read, so an escaped line feed is blank.
        Assert.Equal(("blankString", 1, 13), SyntaxError("name(guard, \"\\n\")."));
        Assert.Equal(("blankString", 1, 13), SyntaxError("name(guard, \" \\n\t\")."));
    }

    // --- Fact clauses form the initial state ---------------------------------------------------

    [Fact]
    public void Facts_BecomeTheState() =>
        Assert.Equal(
            StateOf(new GroundFact("mature", Str("oak3")), new GroundFact("axeAvailable")),
            Loaded("mature(oak3).\naxeAvailable.").State);

    [Fact]
    public void AVariableInAFact_IsRejectedAtTheVariable()
    {
        Assert.Equal(("nonGroundFact", 1, 8), SyntaxError("mature(?tree)."));

        // The first variable is reported.
        Assert.Equal(("nonGroundFact", 1, 7), SyntaxError("at(a, ?x, ?y)."));
    }

    [Fact]
    public void AFact_IsKnownToBeAFactOnlyAtItsPeriod()
    {
        // An error before the period wins over the variable.
        Assert.Equal(("unexpectedCharacter", 1, 15), SyntaxError("mature(?tree) ;"));
        Assert.Equal(("unexpectedEndOfText", 1, 14), SyntaxError("mature(?tree)"));
        Assert.Equal(("rulesNotSupported", 1, 13), SyntaxError("canChop(?t) :- hasAxe."));

        // The non-ground fact is reported at its period, before the next clause is lexed.
        Assert.Equal(("nonGroundFact", 1, 8), SyntaxError("mature(?tree). ;"));
    }

    [Fact]
    public void ARepeatedFact_IsNotAnError() =>
        Assert.Equal(StateOf(new GroundFact("mature", Str("oak3"))), Loaded("mature(oak3).\nmature(oak3).").State);

    [Fact]
    public void Loading_IsSyntaxPhaseFirst_AndReportsTheEarliestError()
    {
        var result = DocumentLoader.Load("a.\nb(;\nc(\"");

        Assert.False(result.IsSuccess);
        Assert.Equal(LoadPhase.Syntax, result.Error.Phase);
        var error = Assert.Single(result.Error);
        Assert.Equal(LoadErrorKind.UnexpectedCharacter, error.Kind);
        Assert.Equal(new Position(2, 3), error.Position);
    }
}
using Planter.Goals;
using Planter.Language;
using Planter.Numbers;
using Planter.Operators;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

using static Planter.Tests.Language.Loading;

namespace Planter.Tests.Language;

/// <summary>
/// The writer: the domain-language spec's "Writing produces canonical text that loads back
/// equal", "Unwritable documents fail as values", and "Existing rendering is unchanged", against
/// docs/designs/language.md, "Canonical layout" and "Write failures".
/// </summary>
public class WriteTests
{
    // --- Helpers -------------------------------------------------------------------------------

    private static Document Build(IEnumerable<GroundFact> facts, IEnumerable<OperatorSchema> schemas, params NamedGoal[] goals)
    {
        var registered = SchemaSet.Create(schemas);
        Assert.True(registered.IsSuccess);
        var created = Document.Create(State.From(facts), registered.Value, goals);
        Assert.True(created.IsSuccess);
        return created.Value;
    }

    private static Document FactsOnly(params GroundFact[] facts) => Build(facts, []);

    private static string Written(Document document)
    {
        var result = DocumentWriter.Write(document);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.ToString());
        return result.Value;
    }

    /// <summary>Writes, loads the text back, and checks the loaded document is equal (costs included) and writes the same text.</summary>
    private static string RoundTrip(Document document)
    {
        var text = Written(document);
        var loaded = Loaded(text);
        Assert.Equal(document, loaded);
        Assert.Equal(text, Written(loaded));
        return text;
    }

    // Loading the new syntax is not written yet, so this compares the text and not a round trip.
    [Fact]
    public void ComparisonsFollowTheTermsAndNothingIsSimplified()
    {
        static Expression Of(string name) => Expression.Of(Var(name));
        var health = new Fact("hp", Var("e"), Var("h"));
        var left = Of("h").Minus(2).Minus(Number.Of(1.0));
        var shoot = new OperatorSchema("Shoot", [Var("e")], [health, new Fact("ammo", Var("a"))], [], [health])
            .WithComparisons(
            [
                new Comparison(Of("a"), Relation.AtLeast, Expression.Of(1)),
                new Comparison(Expression.Of(-3), Relation.Less, Of("h").Plus(-1)),
            ])
            .WithAddList([new Fact("noisy"), Effect.Of("hp", Var("e"), left)]);
        var goal = Goal.WithComparisons([health], [new Comparison(Of("h"), Relation.AtMost, Expression.Of(0))]);

        var text = Written(Build([], [shoot], NamedGoal.Anonymous(goal)));

        Assert.Equal(
            "operator Shoot(?e)\n" +
            "    needs hp(?e, ?h), ammo(?a), ?a >= 1, -3 < ?h + -1\n" +
            "    adds noisy, hp(?e, ?h - 2 - 1.0)\n" +
            "    drops hp(?e, ?h).\n\n" +
            "?- hp(?e, ?h), ?h <= 0.\n",
            text);
    }

    private static WriteErrorKind WriteErrorOf(Document document)
    {
        var result = DocumentWriter.Write(document);
        Assert.False(result.IsSuccess, result.IsSuccess ? $"wrote '{result.Value}'" : null);
        Assert.False(string.IsNullOrWhiteSpace(result.Error.Message));
        return result.Error.Kind;
    }

    private static OperatorSchema Schema(string name, ActionCost? cost = null) =>
        new(name, [], [], [new Fact("rested")], [], cost);

    private static OperatorSchema Chop(ActionCost? cost = null) =>
        new(
            "Chop",
            [Var("tree")],
            [new Fact("mature", Var("tree"))],
            [new Fact("log", Var("tree"))],
            [new Fact("mature", Var("tree"))],
            cost);

    // --- Writing produces canonical text that loads back equal ---------------------------------

    [Fact]
    public void TheFirewoodText_IsCanonical_AndRoundTrips()
    {
        const string text =
            "axeAvailable.\nmature(birch7).\nmature(oak3).\n\n" +
            "operator GetAxe cost 2\n    needs axeAvailable\n    adds hasAxe.\n\n" +
            "operator ChopLog(?tree) cost 4\n    needs mature(?tree), hasAxe\n    adds log(?tree), felled(?tree)\n    drops mature(?tree).\n\n" +
            "operator MakeFirewood(?log)\n    needs log(?log)\n    adds hasFirewood.\n\n" +
            "?- hasFirewood.\n";

        Assert.Equal(text, RoundTrip(Loaded(text)));
    }

    [Fact]
    public void Strings_AreQuotedOnlyWhenNeeded() =>
        Assert.Equal(
            "s(lobby, \"Old Tom\", \"0042\", \"true\", \"cost\", \"_x\", \"café\").\n",
            RoundTrip(FactsOnly(new GroundFact(
                "s", Str("lobby"), Str("Old Tom"), Str("0042"), Str("true"), Str("cost"), Str("_x"), Str("café")))));

    [Fact]
    public void Quotes_EscapeQuoteBackslashAndLineFeed_AndNothingElse() =>
        Assert.Equal(
            "said(\"say \\\"hi\\\" \\\\ bye\", \"line\\nbreak\ttab\rreturn\").\n",
            RoundTrip(FactsOnly(new GroundFact("said", Str("say \"hi\" \\ bye"), Str("line\nbreak\ttab\rreturn")))));

    [Fact]
    public void AStringHoldingALineFeed_IsWrittenOnOneLine_AndLoadsBackEqual()
    {
        var text = RoundTrip(FactsOnly(new GroundFact("note", Str("sign"), Str("Keep out.\nNo chopping."))));

        Assert.Equal("note(sign, \"Keep out.\\nNo chopping.\").\n", text);
        Assert.Single(text.Split('\n', StringSplitOptions.RemoveEmptyEntries));

        // Wherever it stands: in an operator's conditions and in a goal.
        RoundTrip(Build([], [new OperatorSchema("Post", [], [new Fact("note", Str("a\nb"))], [new Fact("posted")], [])]));
        RoundTrip(Build([], [], NamedGoal.Anonymous(Goal.Of(new Fact("note", Var("x"), Str("\n\nx\n"))))));
    }

    [Fact]
    public void AnIntegralDouble_IsWrittenWithAPoint_AndLoadsBackADouble()
    {
        var text = RoundTrip(FactsOnly(new GroundFact("weight", new DoubleConstant(4.0))));

        Assert.Equal("weight(4.0).\n", text);
        Assert.IsType<DoubleConstant>(Assert.Single(OnlyFact(text).Arguments));
    }

    [Fact]
    public void Doubles_UseTheCanonicalRendering()
    {
        Assert.Equal("d(-4.5).\n", RoundTrip(FactsOnly(new GroundFact("d", new DoubleConstant(-4.5)))));
        Assert.Equal("d(0.0001).\n", RoundTrip(FactsOnly(new GroundFact("d", new DoubleConstant(0.0001)))));
        Assert.Equal("d(10000000000000000.0).\n", RoundTrip(FactsOnly(new GroundFact("d", new DoubleConstant(1e16)))));
        Assert.Equal("d(1E+17).\n", RoundTrip(FactsOnly(new GroundFact("d", new DoubleConstant(1e17)))));
        Assert.Equal("d(1E-05).\n", RoundTrip(FactsOnly(new GroundFact("d", new DoubleConstant(1e-5)))));
        Assert.Equal("d(5E-324).\n", RoundTrip(FactsOnly(new GroundFact("d", new DoubleConstant(5e-324)))));
    }

    [Fact]
    public void ZeroOfEitherSign_IsWritten0Point0()
    {
        Assert.Equal("level(0.0).\n", Written(FactsOnly(new GroundFact("level", new DoubleConstant(-0.0)))));
        Assert.Equal("level(0.0).\n", RoundTrip(FactsOnly(new GroundFact("level", new DoubleConstant(0.0)))));
    }

    [Fact]
    public void IntegersAndBooleans_AreWrittenPlainly() =>
        Assert.Equal(
            "n(-9223372036854775808, 0, 42, true, false).\n",
            RoundTrip(FactsOnly(new GroundFact(
                "n", new LongConstant(long.MinValue), new LongConstant(0), new LongConstant(42), new BoolConstant(true), new BoolConstant(false)))));

    [Fact]
    public void Facts_AreWrittenInTheCanonicalConditionOrder()
    {
        var text = RoundTrip(FactsOnly(
            new GroundFact("s", Str("🌲")),
            new GroundFact("k", new BoolConstant(true)),
            new GroundFact("k", new DoubleConstant(0.5)),
            new GroundFact("k", new LongConstant(20)),
            new GroundFact("k", new LongConstant(3)),
            new GroundFact("k", Str("zzz")),
            new GroundFact("s", Str("ｚ")),
            new GroundFact("hasAxe", Str("guard")),
            new GroundFact("hasAxe"),
            new GroundFact("Zed")));

        // Code point order puts U+FF5A before U+1F332, which UTF-16 order would reverse.
        Assert.Equal(
            "Zed.\nhasAxe.\nhasAxe(guard).\nk(zzz).\nk(3).\nk(20).\nk(0.5).\nk(true).\ns(\"ｚ\").\ns(\"🌲\").\n",
            text);
    }

    [Fact]
    public void TheDefaultCost_IsOmitted_AndOtherCostsUseTheCostRendering()
    {
        var text = RoundTrip(Build(
            [],
            [
                Schema("Rest"),
                Schema("Nap", new StaticCost(new Cost(0))),
                Schema("Doze", new StaticCost(new Cost(2.5))),
                Schema("Sleep", new StaticCost(new Cost(1e17))),
                Schema("Wait", new StaticCost(new Cost(4))),
            ]));

        Assert.Equal(
            "operator Rest\n    adds rested.\n\noperator Nap cost 0\n    adds rested.\n\n" +
            "operator Doze cost 2.5\n    adds rested.\n\noperator Sleep cost 1E+17\n    adds rested.\n\n" +
            "operator Wait cost 4\n    adds rested.\n",
            text);
    }

    [Fact]
    public void ANegativeZeroCost_IsWrittenAsZero() =>
        Assert.Equal(
            "operator Nap cost 0\n    adds rested.\n",
            Written(Build([], [Schema("Nap", new StaticCost(new Cost(-0.0)))])));

    [Fact]
    public void AnOperator_WritesItsSectionsInOrder_AndABareOperatorOnOneLine()
    {
        Assert.Equal(
            "operator Chop(?tree)\n    needs mature(?tree)\n    adds log(?tree)\n    drops mature(?tree).\n",
            RoundTrip(Build([], [Chop()])));
        Assert.Equal("operator Wait.\n", RoundTrip(Build([], [new OperatorSchema("Wait", [], [], [], [])])));
        Assert.Equal(
            "operator Move(?from, ?to)\n    needs at(?from)\n    adds at(?to)\n    drops at(?from).\n",
            RoundTrip(Build(
                [],
                [new OperatorSchema(
                    "Move",
                    [Var("from"), Var("to")],
                    [new Fact("at", Var("from"))],
                    [new Fact("at", Var("to"))],
                    [new Fact("at", Var("from"))])])));
    }

    [Fact]
    public void Goals_AreWrittenInOrder_NamedOrAnonymous_AndEmpty()
    {
        Assert.Equal(
            "?- hasFirewood.\n",
            RoundTrip(Build([], [], NamedGoal.Anonymous(Goal.Of(new Fact("hasFirewood"))))));
        Assert.Equal(
            "warm ?- hasFirewood, log(?any).\nfed ?- .\n",
            RoundTrip(Build(
                [],
                [],
                NamedGoal.Named("warm", Goal.Of(new Fact("hasFirewood"), new Fact("log", Var("any")))),
                NamedGoal.Named("fed", Goal.Of()))));
        Assert.Equal("?- .\n", RoundTrip(Build([], [], NamedGoal.Anonymous(Goal.Of()))));
    }

    [Fact]
    public void Groups_AreSeparatedByOneBlankLine_AndAnEmptyGroupIsOmitted()
    {
        var fact = new GroundFact("ready");
        var goal = NamedGoal.Anonymous(Goal.Of(new Fact("rested")));

        Assert.Equal("ready.\n\noperator Rest\n    adds rested.\n\n?- rested.\n", RoundTrip(Build([fact], [Schema("Rest")], goal)));
        Assert.Equal("ready.\n\n?- rested.\n", RoundTrip(Build([fact], [], goal)));
        Assert.Equal("operator Rest\n    adds rested.\n\n?- rested.\n", RoundTrip(Build([], [Schema("Rest")], goal)));
        Assert.Equal("ready.\n\noperator Rest\n    adds rested.\n", RoundTrip(Build([fact], [Schema("Rest")])));
    }

    [Fact]
    public void TheEmptyDocument_WritesTheEmptyText() =>
        Assert.Equal(string.Empty, RoundTrip(Build([], [])));

    [Fact]
    public void Writing_IsStable()
    {
        // A non-canonical text: written once, loaded, and written again gives the same text.
        var first = Written(Loaded("  ?- hasFirewood .\nmature( oak3 ).operator Chop(?t) drops mature(?t) adds log(?t) needs mature(?t) cost 4.0.\naxeAvailable."));

        Assert.Equal(first, Written(Loaded(first)));
        Assert.Equal(
            "axeAvailable.\nmature(oak3).\n\noperator Chop(?t) cost 4\n    needs mature(?t)\n    adds log(?t)\n    drops mature(?t).\n\n?- hasFirewood.\n",
            first);
    }

    // --- Unwritable documents fail as values ---------------------------------------------------

    [Fact]
    public void AFunctorWithASpace_IsAnUnwritableName() =>
        Assert.Equal(WriteErrorKind.UnwritableName, WriteErrorOf(FactsOnly(new GroundFact("has axe"))));

    [Theory]
    [InlineData("cost")]
    [InlineData("true")]
    [InlineData("café")]
    [InlineData("_hidden")]
    [InlineData("9lives")]
    public void AFunctorThatIsReservedOrNotAnIdentifier_IsAnUnwritableName(string functor)
    {
        Assert.Equal(WriteErrorKind.UnwritableName, WriteErrorOf(FactsOnly(new GroundFact(functor))));
        Assert.Equal(
            WriteErrorKind.UnwritableName,
            WriteErrorOf(Build([], [], NamedGoal.Anonymous(Goal.Of(new Fact(functor, Var("x")))))));
    }

    [Fact]
    public void AnUnwritableOperatorOrGoalName_IsAnUnwritableName()
    {
        Assert.Equal(WriteErrorKind.UnwritableName, WriteErrorOf(Build([], [Schema("needs")])));
        Assert.Equal(WriteErrorKind.UnwritableName, WriteErrorOf(Build([], [Schema("Get Axe")])));
        Assert.Equal(
            WriteErrorKind.UnwritableName,
            WriteErrorOf(Build([], [], NamedGoal.Named("go home", Goal.Of(new Fact("atHome"))))));
        Assert.Equal(
            WriteErrorKind.UnwritableName,
            WriteErrorOf(Build([], [], NamedGoal.Named("adds", Goal.Of(new Fact("atHome"))))));
    }

    [Fact]
    public void AVariableWithAGeneration_IsAnUnwritableVariable()
    {
        var renamed = Renaming.CreateFresh().Rename(Var("any"));

        Assert.NotEqual(0, renamed.Generation);
        Assert.Equal(
            WriteErrorKind.UnwritableVariable,
            WriteErrorOf(Build([], [], NamedGoal.Anonymous(Goal.Of(new Fact("log", renamed))))));
        Assert.Equal(WriteErrorKind.UnwritableVariable, WriteErrorOf(Build([], [Chop().StandardizeApart()])));
    }

    [Theory]
    [InlineData("cost")]
    [InlineData("my var")]
    [InlineData("_x")]
    public void AVariableNamedByAReservedWordOrANonIdentifier_IsAnUnwritableVariable(string name) =>
        Assert.Equal(
            WriteErrorKind.UnwritableVariable,
            WriteErrorOf(Build([], [], NamedGoal.Anonymous(Goal.Of(new Fact("log", Var(name)))))));

    [Fact]
    public void AHostCost_IsAnUnwritableCost() =>
        Assert.Equal(
            WriteErrorKind.UnwritableCost,
            WriteErrorOf(Build([], [Chop(new ComputedCost(static (_, _) => new Cost(3)))])));

    [Fact]
    public void ThereAreThreeWriteErrorKinds_AndNoneForAString() =>
        Assert.Equal(
            "unwritableName unwritableVariable unwritableCost",
            string.Join(' ', Enum.GetValues<WriteErrorKind>().Select(static kind => kind.Name())));

    [Theory]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    [InlineData("\x00A0")]
    [InlineData("\x3000 \x2003")]
    [InlineData("\x0085\x2028\x2029")]
    public void ABlankStringConstant_CannotBeBuilt_SoNoDocumentHoldsOne(string blank) =>
        Assert.Throws<ArgumentException>(() => new StringConstant(blank));

    [Theory]
    [InlineData("say \"hi\"")]
    [InlineData("C:\\plant\\")]
    [InlineData("Keep out.\nNo chopping.")]
    [InlineData("\n x")]
    [InlineData("tab\there")]
    [InlineData("cr\rhere")]
    [InlineData("caf\x00E9 \xD83C\xDF32")]
    [InlineData("\x001C")]
    [InlineData(" \x00A0x\x3000 ")]
    public void AnyStringConstant_IsWritable_AndLoadsBackEqual(string value)
    {
        var text = RoundTrip(FactsOnly(new GroundFact("label", new StringConstant(value))));

        // Every written string closes on the line it opens on.
        Assert.Equal("label(", text[..6]);
        Assert.Equal(".\n", text[^2..]);
        Assert.DoesNotContain('\n', text[..^1]);
    }

    [Theory]
    [InlineData("\x200B")]
    [InlineData("\x180E")]
    [InlineData("\xFEFF")]
    [InlineData(" x ")]
    public void AStringWithACodePointOffTheBlankList_IsWrittenQuoted_AndRoundTrips(string value) =>
        Assert.Equal($"label(\"{value}\").\n", RoundTrip(FactsOnly(new GroundFact("label", new StringConstant(value)))));

    [Fact]
    public void TheFirstFailureInWritingOrder_IsReported()
    {
        var hostCost = Chop(new ComputedCost(static (_, _) => new Cost(3)));
        var badGoal = NamedGoal.Named("go home", Goal.Of());

        // Facts come before operators, and operators before goals.
        Assert.Equal(WriteErrorKind.UnwritableName, WriteErrorOf(Build([new GroundFact("has axe")], [hostCost], badGoal)));
        Assert.Equal(WriteErrorKind.UnwritableCost, WriteErrorOf(Build([], [hostCost], badGoal)));

        // Within an operator: the name, then the parameters, then the cost.
        var renamedParameter = Renaming.CreateFresh().Rename(Var("tree"));
        var both = new OperatorSchema(
            "Chop",
            [renamedParameter],
            [new Fact("mature", renamedParameter)],
            [new Fact("log", renamedParameter)],
            [],
            new ComputedCost(static (_, _) => new Cost(3)));
        Assert.Equal(WriteErrorKind.UnwritableVariable, WriteErrorOf(Build([], [both])));

        // Facts in canonical order: `a b` sorts before `cost`.
        var result = DocumentWriter.Write(FactsOnly(new GroundFact("cost"), new GroundFact("a b")));
        Assert.False(result.IsSuccess);
        Assert.Contains("\"a b\"", result.Error.Message, StringComparison.Ordinal);
    }

    // --- Existing rendering is unchanged -------------------------------------------------------

    [Fact]
    public void TheDisplayForm_IsUnchanged_WhileTheWriterQuotes()
    {
        var fact = new GroundFact("Unlock", Str("vault"), Str("0042"));

        Assert.Equal("Unlock(vault, 0042)", fact.ToString());
        Assert.Equal("Unlock(vault, \"0042\").\n", Written(FactsOnly(fact)));
    }
}
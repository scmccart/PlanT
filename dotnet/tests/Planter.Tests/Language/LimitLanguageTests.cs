using Planter.Goals;
using Planter.Language;
using Planter.Operators;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

using static Planter.Tests.Language.Loading;

namespace Planter.Tests.Language;

/// <summary>
/// Limit clauses in the language (docs/designs/language.md): loading, the errors of both phases,
/// writing, and document equality.
/// </summary>
public class LimitLanguageTests
{
    private static Document Build(params Limit[] limits)
    {
        var schemas = SchemaSet.Create([], limits);
        Assert.True(schemas.IsSuccess);
        var document = Document.Create(State.Empty, schemas.Value, []);
        Assert.True(document.IsSuccess);
        return document.Value;
    }

    private static Limit Holding(int count) => new(count, [], [new Fact("holding")]);

    [Fact]
    public void ALimit_LoadsItsCountKeyAndPatterns_InClauseOrder()
    {
        var document = Loaded("limit 2 per ?a, ?b in(?a, ?b), held(?b, ?a).\nlimit 2147483647 holding(?x).");

        Assert.Equal(
            [
                new Limit(2, [Var("a"), Var("b")], [new Fact("in", Var("a"), Var("b")), new Fact("held", Var("b"), Var("a"))]),
                new Limit(Limit.MaxCount, [], [new Fact("holding", Var("x"))]),
            ],
            document.Schemas.Limits);
        Assert.Empty(document.State.Facts);
    }

    [Theory]
    [InlineData("limit 0 at(?x).", "invalidLimit", 1, 7)]
    [InlineData("limit -1 at(?x).", "invalidLimit", 1, 7)]
    [InlineData("limit 1.0 at(?x).", "invalidLimit", 1, 7)]
    [InlineData("limit 1E0 at(?x).", "invalidLimit", 1, 7)]
    [InlineData("limit 2147483648 at(?x).", "invalidLimit", 1, 7)]
    [InlineData("limit 9223372036854775808 at(?x).", "integerOutOfRange", 1, 7)]
    [InlineData("limit at(?x).", "unexpectedToken", 1, 7)]
    [InlineData("limit per.", "unexpectedToken", 1, 7)]
    [InlineData("limit", "unexpectedEndOfText", 1, 6)]
    [InlineData("limit 1.", "unexpectedToken", 1, 8)]
    [InlineData("limit 1 cost.", "reservedWord", 1, 9)]
    [InlineData("limit 1 ?x.", "unexpectedToken", 1, 9)]
    [InlineData("limit 1 per.", "unexpectedToken", 1, 12)]
    [InlineData("limit 1 per ?a, p(?a).", "unexpectedToken", 1, 17)]
    [InlineData("limit 1 per ?a per p(?a).", "reservedWord", 1, 16)]
    [InlineData("limit 1 per ?per p(?a).", "reservedWord", 1, 13)]
    [InlineData("limit 1 per ?a p(?a) q.", "unexpectedToken", 1, 22)]
    [InlineData("limit 1 p(?a)", "unexpectedEndOfText", 1, 14)]
    [InlineData("per.", "reservedWord", 1, 1)]
    [InlineData("operator limit.", "reservedWord", 1, 10)]
    [InlineData("?- per.", "reservedWord", 1, 4)]
    [InlineData("a(limit).", "reservedWord", 1, 3)]
    public void ABrokenLimitOrAMisplacedLimitWord_IsASyntaxErrorAtTheToken(string text, string kind, int line, int column) =>
        Assert.Equal((kind, line, column), SyntaxError(text));

    [Fact]
    public void RegistrationErrors_SitAtTheWordLimit_AndAreCollectedWithTheOthers()
    {
        // Two missing key variables give one error: the same kind at the same position.
        (string, int, int)[] expected =
        [
            ("limitKeyNotInPattern", 1, 1),
            ("limitVariableShared", 1, 1),
            ("unbindableParameter", 2, 10),
            ("unusedParameter", 2, 10),
            ("limitVariableShared", 3, 3),
        ];

        Assert.Equal(
            expected,
            SemanticErrors("limit 1 per ?a, ?b p(?s), q(?s).\noperator Idle(?unused) adds idle.\n  limit 1 p(?x), q(?x)."));
    }

    [Fact]
    public void Limits_AreWrittenBetweenTheFactsAndTheOperators_WithTheKeyByFirstUse()
    {
        var text = DocumentWriter.Write(
            Loaded("operator Wait.\nlimit 1 per ?b, ?a, ?b p(?a, ?b).\nlimit 3\n  q(\"per\").\nready.\n?- ready."));

        Assert.True(text.IsSuccess);
        Assert.Equal(
            "ready.\n\nlimit 1 per ?a, ?b p(?a, ?b).\nlimit 3 q(\"per\").\n\noperator Wait.\n\n?- ready.\n",
            text.Value);
    }

    [Theory]
    [InlineData("per", "x", WriteErrorKind.UnwritableName)]
    [InlineData("has axe", "x", WriteErrorKind.UnwritableName)]
    [InlineData("p", "limit", WriteErrorKind.UnwritableVariable)]
    public void AnUnwritableLimit_FailsAsAValue(string functor, string variable, WriteErrorKind kind)
    {
        var written = DocumentWriter.Write(Build(new Limit(1, [Var(variable)], [new Fact(functor, Var(variable))])));

        Assert.False(written.IsSuccess);
        Assert.Equal(kind, written.Error.Kind);
    }

    [Fact]
    public void ALostOrReorderedLimit_MakesDocumentsUnequal()
    {
        Assert.Equal(Build(Holding(1), Holding(2)), Build(Holding(1), Holding(2)));
        Assert.Equal(Build(Holding(1), Holding(2)).GetHashCode(), Build(Holding(1), Holding(2)).GetHashCode());
        Assert.NotEqual(Build(Holding(1), Holding(2)), Build(Holding(1)));
        Assert.NotEqual(Build(Holding(1), Holding(2)), Build(Holding(2), Holding(1)));
    }
}
using System.Linq;

using Planter.Language;
using Planter.Terms;

using Xunit;

using static Planter.Tests.Language.Loading;

namespace Planter.Tests.Language;

/// <summary>
/// Loading goal clauses, and the two error policies: the domain-language spec's "Goal clauses are
/// queries", "Several goals must all be named", "Reserved words and reserved syntax are rejected",
/// "The first syntax error stops loading", "Semantic errors are collected", and "Errors carry a
/// kind and a position".
/// </summary>
public class LoadGoalsAndSemanticsTests
{
    // --- Goal clauses are queries --------------------------------------------------------------

    [Fact]
    public void AnAnonymousGoal()
    {
        var goal = Assert.Single(Loaded("?- hasFirewood.").Goals);

        Assert.Null(goal.Name);
        Assert.Equal([new Fact("hasFirewood")], goal.Goal.Conditions);
    }

    [Fact]
    public void ANamedGoalWithVariables()
    {
        var goal = Assert.Single(Loaded("home ?- at(agent, camp), log(?any).").Goals);

        Assert.Equal("home", goal.Name);
        Assert.Equal([new Fact("at", Str("agent"), Str("camp")), new Fact("log", Var("any"))], goal.Goal.Conditions);
    }

    [Fact]
    public void AnEmptyGoal()
    {
        var anonymous = Assert.Single(Loaded("?- .").Goals);
        Assert.Empty(anonymous.Goal.Conditions);

        var named = Assert.Single(Loaded("fed ?- .").Goals);
        Assert.Equal("fed", named.Name);
        Assert.Empty(named.Goal.Conditions);
    }

    [Fact]
    public void Goals_KeepTheirWrittenOrder() =>
        Assert.Equal(
            ["warm", "home", "fed"],
            Loaded("warm ?- hasFirewood.\nhome ?- at(agent, camp).\nfed ?- .").Goals.Select(static goal => goal.Name));

    [Fact]
    public void GoalPunctuation()
    {
        Assert.Equal(("unexpectedEndOfText", 1, 10), SyntaxError("?- hasAxe"));
        Assert.Equal(("unexpectedToken", 1, 11), SyntaxError("?- hasAxe hasLog."));
        Assert.Equal(("unexpectedToken", 1, 4), SyntaxError("?- ,hasAxe."));
        Assert.Equal(("unexpectedToken", 1, 11), SyntaxError("?- hasAxe,."));
        // A number begins a comparison, so the relation is what is missing.
        Assert.Equal(("unexpectedToken", 1, 6), SyntaxError("?- 42."));
        Assert.Equal(("unexpectedEndOfText", 1, 3), SyntaxError("?-"));
        Assert.Equal(("emptyArguments", 1, 11), SyntaxError("?- hasAxe()."));

        // An identifier not followed by `?-` starts a fact.
        Assert.Equal(("unexpectedToken", 1, 6), SyntaxError("warm hasAxe."));
    }

    // --- Several goals must all be named -------------------------------------------------------

    [Fact]
    public void OneAnonymousGoal_Loads() =>
        Assert.Single(Loaded("mature(oak3).\n?- mature(?x).").Goals);

    [Fact]
    public void AnUnnamedGoalAmongSeveral_IsRejectedAtItsQueryToken()
    {
        Assert.Equal([("unnamedGoal", 2, 1)], SemanticErrors("warm ?- hasFirewood.\n?- hasAxe."));
        Assert.Equal([("unnamedGoal", 1, 1), ("unnamedGoal", 2, 3)], SemanticErrors("?- hasFirewood.\n  ?- hasAxe."));
    }

    [Fact]
    public void ARepeatedGoalName_IsRejectedAtTheLaterName()
    {
        Assert.Equal([("duplicateGoalName", 2, 1)], SemanticErrors("warm ?- hasFirewood.\nwarm ?- hasAxe."));
        Assert.Equal(
            [("duplicateGoalName", 2, 1), ("duplicateGoalName", 3, 2)],
            SemanticErrors("warm ?- a.\nwarm ?- b.\n warm ?- c."));
    }

    [Fact]
    public void NoGoals_IsValid() =>
        Assert.Empty(Loaded("axeAvailable.\noperator GetAxe needs axeAvailable adds hasAxe.").Goals);

    // --- Reserved words and reserved syntax are rejected ---------------------------------------

    [Fact]
    public void AReservedWordAsAFunctor_IsRejectedAtTheWord()
    {
        Assert.Equal(("reservedWord", 1, 1), SyntaxError("cost(axe, 5)."));
        Assert.Equal(("reservedWord", 1, 1), SyntaxError("true."));
        Assert.Equal(("reservedWord", 1, 4), SyntaxError("?- needs."));
        Assert.Equal(("reservedWord", 1, 17), SyntaxError("operator A adds drops(x)."));
    }

    [Fact]
    public void AReservedWordAsAGoalNameOrOperatorName_IsRejected()
    {
        Assert.Equal(("reservedWord", 1, 1), SyntaxError("adds ?- x."));
        Assert.Equal(("reservedWord", 1, 10), SyntaxError("operator false."));
    }

    [Fact]
    public void AReservedWordAsAnArgument_IsRejectedUnlessTrueOrFalse()
    {
        Assert.Equal(("reservedWord", 1, 13), SyntaxError("label(item, cost)."));
        Assert.Equal(("reservedWord", 1, 7), SyntaxError("label(operator)."));
        Assert.Equal([new BoolConstant(true), new BoolConstant(false)], OnlyFact("flag(true, false).").Arguments);
    }

    [Fact]
    public void AReservedWordAsAVariableName_IsRejectedAtTheQuestionMark()
    {
        Assert.Equal(("reservedWord", 1, 7), SyntaxError("?- at(?cost)."));
        Assert.Equal(("reservedWord", 1, 12), SyntaxError("operator A(?true) needs p(?true)."));

        // Raised when the variable is read, not by the parser deciding it does not belong.
        Assert.Equal(("reservedWord", 1, 13), SyntaxError("mature(oak3 ?cost)."));
    }

    [Fact]
    public void AReservedWordAsAQuotedString_IsAString() =>
        Assert.Equal([Str("item"), Str("cost")], OnlyFact("label(item, \"cost\").").Arguments);

    [Fact]
    public void ReservedWords_AreCaseSensitive()
    {
        var document = Loaded("Cost(axe).\ncosts(axe).\noperator Operator.");

        Assert.Equal(2, document.State.Count);
        Assert.Equal("Operator", document.Schemas.Schemas[0].Name);
    }

    [Fact]
    public void RuleSyntax_IsRejectedAtTheColon()
    {
        Assert.Equal(("rulesNotSupported", 1, 13), SyntaxError("canChop(?t) :- mature(?t), hasAxe."));

        // Inside a string or a comment it means nothing.
        Assert.Single(Loaded("note(\":-\"). // :-").State.Facts);
    }

    [Fact]
    public void AClauseStartingWithASectionWord_IsReserved() =>
        Assert.Equal(("reservedWord", 1, 1), SyntaxError("needs x."));

    // --- The first syntax error stops loading --------------------------------------------------

    [Fact]
    public void OfTwoSyntaxErrors_OnlyTheFirstIsReported() =>
        Assert.Equal(("unexpectedToken", 2, 13), SyntaxError("axeAvailable.\nmature(oak3 birch7).\nready.\nhasAxe.\n;\n"));

    [Fact]
    public void ASyntaxError_HidesSemanticErrors() =>
        Assert.Equal(
            ("emptyArguments", 9, 11),
            SyntaxError("operator Careless(?tree) needs mature(?tree) adds marked(?stray).\n?- a.\n?- b.\nmature(oak3).\n\n\n\n\n?- hasAxe()."));

    // --- Semantic errors are collected ---------------------------------------------------------

    [Fact]
    public void SeveralSemanticErrors_AreReportedTogetherAndSorted() =>
        Assert.Equal(
            [
                ("unnamedGoal", 1, 1),
                ("unbindableParameter", 3, 10),
                ("unboundEffectVariable", 3, 10),
                ("unusedParameter", 3, 10),
                ("duplicateSchemaSignature", 6, 10),
                ("duplicateGoalName", 7, 1),
            ],
            SemanticErrors(
                "?- hasFirewood.\nnamed ?- hasAxe.\noperator Careless(?tree, ?spare)\n    needs mature(?tree)\n    adds marked(?stray).\noperator Careless(?a, ?b) needs p(?a, ?b).\nnamed ?- ready.\n"));

    [Fact]
    public void AnUnboundEffectVariable_IsReportedOnceAtTheOperatorName() =>
        Assert.Equal(
            [("unboundEffectVariable", 1, 10)],
            SemanticErrors("operator Careless(?tree)\n    needs mature(?tree)\n    adds marked(?stray), marked(?other)."));

    [Fact]
    public void ADuplicateSignature_IsReportedAtEachLaterClause()
    {
        Assert.Equal(
            [("duplicateSchemaSignature", 2, 10), ("duplicateSchemaSignature", 3, 10)],
            SemanticErrors("operator Wait.\noperator Wait.\noperator Wait."));

        // The same name with a different parameter count is a legal overload.
        Assert.Equal(2, Loaded("operator Chop(?t) needs mature(?t) adds log(?t).\noperator Chop needs a adds b.").Schemas.Schemas.Count);
    }

    [Fact]
    public void AnUnusedParameter_IsAlsoUnbindable() =>
        Assert.Equal(
            [("unbindableParameter", 1, 10), ("unusedParameter", 1, 10)],
            SemanticErrors("operator Idle(?unused)\n    adds idle."));

    [Fact]
    public void ADeleteOnlyParameter_IsUnbindable() =>
        Assert.Equal(
            [("unbindableParameter", 1, 10)],
            SemanticErrors("operator Clean(?spot, ?dirt)\n    needs at(agent, ?spot)\n    adds clean(?spot)\n    drops dirty(?dirt)."));

    [Fact]
    public void ASemanticFailure_CarriesMessagesAndCompareStructurally()
    {
        var first = DocumentLoader.Load("?- a.\n?- b.");
        var second = DocumentLoader.Load("?- a.\n?- b.");

        Assert.False(first.IsSuccess);
        Assert.Equal(first.Error, second.Error);
        Assert.All(first.Error, static error => Assert.False(string.IsNullOrWhiteSpace(error.Message)));
        Assert.StartsWith("semantic errors: unnamedGoal at 1:1", first.Error.ToString(), StringComparison.Ordinal);
    }

    // --- Errors carry a kind and a position ----------------------------------------------------

    [Fact]
    public void EveryKind_HasItsDesignNameAndPhase()
    {
        string[] semantic =
        [
            "unnamedGoal", "duplicateGoalName", "unboundEffectVariable",
            "duplicateSchemaSignature", "unusedParameter", "unbindableParameter",
            "unboundNumericVariable", "limitKeyNotInPattern", "limitVariableShared",
        ];
        var kinds = Enum.GetValues<LoadErrorKind>();

        Assert.Equal(28, kinds.Length);
        Assert.Equal(kinds.Length, kinds.Select(static kind => kind.Name()).Distinct(StringComparer.Ordinal).Count());
        Assert.All(kinds, static kind => Assert.Equal(char.ToLowerInvariant(kind.ToString()[0]) + kind.ToString()[1..], kind.Name()));
        Assert.Equal(semantic, kinds.Where(static kind => kind.Phase() == LoadPhase.Semantic).Select(static kind => kind.Name()));
        Assert.Equal(
            ["unwritableName", "unwritableVariable", "unwritableCost"],
            Enum.GetValues<WriteErrorKind>().Select(static kind => kind.Name()));
    }

    [Fact]
    public void APositionAfterANonBmpCharacter_CountsItAsOneColumn() =>
        Assert.Equal(("unexpectedCharacter", 1, 16), SyntaxError("label(tree, \"🌲\"; x)."));

    [Fact]
    public void WindowsLineEndings_CountLinesByLineFeeds() =>
        Assert.Equal(("unexpectedCharacter", 3, 6), SyntaxError("a.\r\nb.\r\nc(x, ;).\r\n"));
}
using PlanT.Goals;
using PlanT.Language;
using PlanT.Operators;
using PlanT.States;
using PlanT.Terms;

using Xunit;

namespace PlanT.Tests.Language;

/// <summary>
/// The document value (docs/designs/language.md, "The Document"): construction enforces the
/// goal-naming rule, and equality is structural, comparing operator costs as well as schemas
/// (the domain-language design, decision 4).
/// </summary>
public class DocumentTests
{
    private static Goal GoalOf(string functor) => Goal.Of(new Fact(functor));

    private static SchemaSet Schemas(params OperatorSchema[] schemas)
    {
        var result = SchemaSet.Create(schemas);
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    private static OperatorSchema Rest(ActionCost? cost = null) =>
        new("Rest", [], [], [new Fact("rested")], [], cost);

    private static Document Build(State state, SchemaSet schemas, params NamedGoal[] goals)
    {
        var result = Document.Create(state, schemas, goals);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }

    [Fact]
    public void Create_OneAnonymousGoal_IsAllowed()
    {
        var document = Build(State.Empty, Schemas(), NamedGoal.Anonymous(GoalOf("hasFirewood")));

        var goal = Assert.Single(document.Goals);
        Assert.Null(goal.Name);
        Assert.Equal(GoalOf("hasFirewood"), goal.Goal);
    }

    [Fact]
    public void Create_NoGoals_IsAllowed()
    {
        var document = Build(State.Empty, Schemas());

        Assert.Empty(document.Goals);
    }

    [Fact]
    public void Create_AnAnonymousGoalAmongSeveral_IsRejectedWithItsIndex()
    {
        var result = Document.Create(
            State.Empty,
            Schemas(),
            [NamedGoal.Named("warm", GoalOf("hasFirewood")), NamedGoal.Anonymous(GoalOf("hasAxe"))]);

        Assert.False(result.IsSuccess);
        Assert.Equal(DocumentErrorKind.UnnamedGoal, result.Error.Kind);
        Assert.Equal(1, result.Error.GoalIndex);
    }

    [Fact]
    public void Create_ARepeatedGoalName_IsRejectedAtTheLaterGoal()
    {
        var result = Document.Create(
            State.Empty,
            Schemas(),
            [
                NamedGoal.Named("warm", GoalOf("hasFirewood")),
                NamedGoal.Named("home", GoalOf("atHome")),
                NamedGoal.Named("warm", GoalOf("hasAxe")),
            ]);

        Assert.False(result.IsSuccess);
        Assert.Equal(DocumentErrorKind.DuplicateGoalName, result.Error.Kind);
        Assert.Equal(2, result.Error.GoalIndex);
    }

    [Fact]
    public void Create_ReportsTheFirstViolationInGoalOrder()
    {
        var result = Document.Create(
            State.Empty,
            Schemas(),
            [
                NamedGoal.Named("warm", GoalOf("a")),
                NamedGoal.Named("warm", GoalOf("b")),
                NamedGoal.Anonymous(GoalOf("c")),
            ]);

        Assert.False(result.IsSuccess);
        Assert.Equal(DocumentErrorKind.DuplicateGoalName, result.Error.Kind);
        Assert.Equal(1, result.Error.GoalIndex);
    }

    [Fact]
    public void NamedGoal_ABlankName_IsAnArgumentError()
    {
        Assert.Throws<ArgumentException>(() => NamedGoal.Named(" ", GoalOf("a")));
        Assert.Throws<ArgumentException>(() => NamedGoal.Named("", GoalOf("a")));
    }

    [Fact]
    public void Equality_IsStructural()
    {
        static Document BuildWith(string fact) => Build(
            State.From([new GroundFact(fact)]),
            Schemas(Rest()),
            NamedGoal.Named("warm", GoalOf("hasFirewood")));

        Assert.Equal(BuildWith("axeAvailable"), BuildWith("axeAvailable"));
        Assert.Equal(BuildWith("axeAvailable").GetHashCode(), BuildWith("axeAvailable").GetHashCode());
        Assert.NotEqual(BuildWith("axeAvailable"), BuildWith("ready"));
        Assert.True(BuildWith("axeAvailable") == BuildWith("axeAvailable"));
        Assert.True(BuildWith("axeAvailable") != BuildWith("ready"));
    }

    [Fact]
    public void Equality_GoalNamesCount()
    {
        var named = Build(State.Empty, Schemas(), NamedGoal.Named("warm", GoalOf("hasFirewood")));
        var anonymous = Build(State.Empty, Schemas(), NamedGoal.Anonymous(GoalOf("hasFirewood")));

        Assert.NotEqual(named, anonymous);
    }

    [Fact]
    public void Equality_ComparesOperatorCosts_WhichSchemaEqualityIgnores()
    {
        var cheap = Build(State.Empty, Schemas(Rest(new StaticCost(new Cost(1)))));
        var dear = Build(State.Empty, Schemas(Rest(new StaticCost(new Cost(2)))));

        Assert.Equal(cheap.Schemas.Schemas[0], dear.Schemas.Schemas[0]);
        Assert.NotEqual(cheap, dear);
    }

    [Fact]
    public void Equality_StaticCostsCompareByValue_SoNegativeZeroEqualsZero()
    {
        var zero = Build(State.Empty, Schemas(Rest(new StaticCost(new Cost(0.0)))));
        var negativeZero = Build(State.Empty, Schemas(Rest(new StaticCost(new Cost(-0.0)))));

        Assert.Equal(zero, negativeZero);
    }

    [Fact]
    public void Equality_AHostCostEqualsOnlyTheSameFunction()
    {
        Func<PlanT.Unification.Substitution, State, Cost> compute = static (_, _) => new Cost(3);
        Func<PlanT.Unification.Substitution, State, Cost> other = static (_, _) => new Cost(3);
        var hosted = Build(State.Empty, Schemas(Rest(new ComputedCost(compute))));
        var sameFunction = Build(State.Empty, Schemas(Rest(new ComputedCost(compute))));
        var otherFunction = Build(State.Empty, Schemas(Rest(new ComputedCost(other))));
        var fixedCost = Build(State.Empty, Schemas(Rest(new StaticCost(new Cost(3)))));

        Assert.Equal(hosted, sameFunction);
        Assert.NotEqual(hosted, otherFunction);
        Assert.NotEqual(hosted, fixedCost);
    }
}
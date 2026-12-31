using Planter.Goals;
using Planter.Language;
using Planter.Operators;
using Planter.Planning;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Language;

/// <summary>
/// The domain-language spec's "Loaded document plans": the firewood domain written in the
/// language (the text of the <c>firewood</c> conformance case), loaded and handed to the planner,
/// plans exactly as the same domain built through the API (<see cref="FirewoodDomain"/>).
/// </summary>
public class LoadedDocumentPlansTests
{
    private const string Firewood = """
        axeAvailable.
        mature(birch7).
        mature(oak3).

        operator GetAxe cost 2
            needs axeAvailable
            adds hasAxe.

        operator ChopLog(?tree) cost 4
            needs mature(?tree), hasAxe
            adds log(?tree), felled(?tree)
            drops mature(?tree).

        operator MakeFirewood(?log)
            needs log(?log)
            adds hasFirewood.

        ?- hasFirewood.

        """;

    // The two trees tie on cost. Without a candidate ordering the planner tries them in the
    // canonical condition order, so both runs would chop birch7 anyway. Ordering candidates by
    // their display form makes the same choice through a host ordering, the same way for both
    // runs.
    private static readonly IComparer<GroundFact> ByDisplayForm =
        Comparer<GroundFact>.Create(static (a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));

    [Fact]
    public void ALoadedDocument_HoldsTheApiBuiltDomain()
    {
        var document = Loading.Loaded(Firewood);

        Assert.Equal(FirewoodDomain.InitialState, document.State);
        Assert.Equal(FirewoodDomain.Schemas.Schemas, document.Schemas.Schemas);
        for (var index = 0; index < document.Schemas.Schemas.Count; index++)
        {
            Assert.Equal(FirewoodDomain.Schemas.Schemas[index].Cost, document.Schemas.Schemas[index].Cost);
        }

        var goal = Assert.Single(document.Goals);
        Assert.Null(goal.Name);
        Assert.Equal(Goal.Of(new Fact("hasFirewood")), goal.Goal);
    }

    [Fact]
    public void ALoadedDocument_PlansLikeTheApiBuiltDomain()
    {
        var document = Loading.Loaded(Firewood);
        var goal = Goal.Of(new Fact("hasFirewood"));
        var options = new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = ByDisplayForm } };

        var loaded = Planner.Plan(
            document.State, document.Schemas, document.Goals[0].Goal, options, TestContext.Current.CancellationToken);
        var built = Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, options, TestContext.Current.CancellationToken);

        Assert.True(loaded.IsSuccess);
        Assert.True(built.IsSuccess);
        Assert.Equal(built.Value.Plan, loaded.Value.Plan);
        Assert.Equal(new Cost(7), loaded.Value.Plan.TotalCost);
        Assert.Equal(["GetAxe", "ChopLog", "MakeFirewood"], loaded.Value.Plan.Steps.Select(static step => step.SchemaName));
    }
}
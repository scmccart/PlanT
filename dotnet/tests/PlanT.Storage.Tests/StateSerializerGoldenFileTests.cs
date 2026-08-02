using PlanT.States;
using PlanT.Storage;
using PlanT.Terms;

using Xunit;

namespace PlanT.Storage.Tests;

public class StateSerializerGoldenFileTests
{
    // Format-stability canary (docs/plans/08-persistent-storage-plan.md, Notes): this checked-in
    // version-1 document must always deserialize to exactly the state below. If a change to the
    // writer ever breaks this test, that is a real compatibility break needing a version bump and
    // a migration path - treat red here as a design conversation, not a file to regenerate.
    [Fact]
    public void Deserialize_GoldenVersion1File_ProducesTheExactExpectedState()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Golden", "plant-state-v1.json");
        var json = File.ReadAllText(path);

        var result = StateSerializer.Deserialize(json);

        Assert.True(result.IsSuccess);

        var expected = State.From(
        [
            new GroundFact("at", Constant.Of("agent"), Constant.Of("camp")),
            new GroundFact("count", Constant.Of(3L)),
            new GroundFact("temperature", Constant.Of(98.6)),
            new GroundFact("ready", Constant.Of(true)),
            new GroundFact("axeAvailable"),
        ]);

        Assert.Equal(expected, result.Value);
    }
}
using Planter.States;
using Planter.Storage;
using Planter.Terms;

using Xunit;

namespace Planter.Storage.Tests;

public class StateSerializerGoldenFileTests
{
    // Format-stability canary (openspec/changes/archive/2026-07-07-persistent-storage/tasks.md, Notes): this checked-in
    // version-1 document must always deserialize to exactly the state below. If a change to the
    // writer ever breaks this test, that is a real compatibility break needing a version bump and
    // a migration path - treat red here as a design conversation, not a file to regenerate.
    // The document was saved before the project was renamed from PlanT to Planter, so this test
    // also proves that the rename kept such states loadable (ADR-0023).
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
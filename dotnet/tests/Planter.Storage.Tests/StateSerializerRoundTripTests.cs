using System.Linq;

using Planter.States;
using Planter.Storage;
using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Storage.Tests;

public class StateSerializerRoundTripTests
{
    [Fact]
    public void Deserialize_SerializeOfStateWithEveryConstantType_RoundTripsToAnEqualState()
    {
        var state = State.From(
        [
            new GroundFact("at", Constant.Of("agent"), Constant.Of("camp")),
            new GroundFact("count", Constant.Of(3L)),
            new GroundFact("temperature", Constant.Of(98.6)),
            new GroundFact("ready", Constant.Of(true)),
        ]);

        var json = StateSerializer.Serialize(state);
        var result = StateSerializer.Deserialize(json);

        Assert.True(result.IsSuccess);
        Assert.Equal(state, result.Value);
    }

    [Fact]
    public void Deserialize_SerializeOfZeroArityFact_RoundTripsToAnEqualState()
    {
        var state = State.From([new GroundFact("axeAvailable")]);

        var json = StateSerializer.Serialize(state);
        var result = StateSerializer.Deserialize(json);

        Assert.True(result.IsSuccess);
        Assert.Equal(state, result.Value);
    }

    [Fact]
    public void Deserialize_SerializeOfMultiArgumentFact_RoundTripsToAnEqualState()
    {
        var state = State.From(
        [
            new GroundFact(
                "between",
                Constant.Of("oak3"),
                Constant.Of(1L),
                Constant.Of(2.5),
                Constant.Of(false)),
        ]);

        var json = StateSerializer.Serialize(state);
        var result = StateSerializer.Deserialize(json);

        Assert.True(result.IsSuccess);
        Assert.Equal(state, result.Value);
    }

    [Fact]
    public void Deserialize_SerializeOfALargeState_RoundTripsToAnEqualStateWithTheSameCount()
    {
        var facts = Enumerable.Range(0, 400)
            .Select(static i => new GroundFact("at", Constant.Of($"agent{i}"), Constant.Of($"camp{i % 7}")))
            .Concat(Enumerable.Range(0, 400).Select(static i => new GroundFact("count", Constant.Of((long)i))));
        var state = State.From(facts);

        var json = StateSerializer.Serialize(state);
        var result = StateSerializer.Deserialize(json);

        Assert.True(result.IsSuccess);
        Assert.Equal(state.Count, result.Value.Count);
        Assert.Equal(state, result.Value);
    }

    [Fact]
    public void Deserialize_SerializeOfEmptyState_RoundTripsToAnEqualState()
    {
        var json = StateSerializer.Serialize(State.Empty);
        var result = StateSerializer.Deserialize(json);

        Assert.True(result.IsSuccess);
        Assert.Equal(State.Empty, result.Value);
    }

    [Fact]
    public void Deserialize_SerializeOfState_ProducesEqualMatchResultsForAVariableQuery()
    {
        var state = State.From(
        [
            new GroundFact("at", Constant.Of("agent"), Constant.Of("camp")),
            new GroundFact("at", Constant.Of("axe"), Constant.Of("camp")),
            new GroundFact("at", Constant.Of("agent"), Constant.Of("forest")),
        ]);

        var json = StateSerializer.Serialize(state);
        var roundTripResult = StateSerializer.Deserialize(json);
        Assert.True(roundTripResult.IsSuccess);
        var roundTripped = roundTripResult.Value;

        var pattern = new Fact("at", new Variable("who"), new Variable("where"));
        var originalMatches = state.Match(pattern, Substitution.Empty)
            .Select(static match => (match.Fact, match.Bindings))
            .ToHashSet();
        var roundTrippedMatches = roundTripped.Match(pattern, Substitution.Empty)
            .Select(static match => (match.Fact, match.Bindings))
            .ToHashSet();

        Assert.Equal(originalMatches.Count, roundTrippedMatches.Count);
        Assert.True(originalMatches.SetEquals(roundTrippedMatches));
    }

    [Fact]
    public void Serialize_SameStateTwice_ProducesIdenticalStrings()
    {
        var state = State.From(
        [
            new GroundFact("at", Constant.Of("agent"), Constant.Of("camp")),
            new GroundFact("count", Constant.Of(3L)),
            new GroundFact("axeAvailable"),
        ]);

        var first = StateSerializer.Serialize(state);
        var second = StateSerializer.Serialize(state);

        Assert.Equal(first, second, StringComparer.Ordinal);
    }
}
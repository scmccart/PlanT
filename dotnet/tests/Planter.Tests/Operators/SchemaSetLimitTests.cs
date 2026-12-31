using System.Linq;

using Planter.Operators;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.Operators;

/// <summary>Limits in a <see cref="SchemaSet"/>: registration, reading them back, and equality.</summary>
public class SchemaSetLimitTests
{
    private static readonly Variable Item = new("item");

    private static readonly Variable Room = new("room");

    private static readonly Fact In = new("in", Item, Room);

    private static readonly Fact Holding = new("holding", Item);

    private static readonly Limit OnePlace = new(1, [], [new Fact("at", new Variable("place"))]);

    private static OperatorSchema ChopLog() =>
        new("ChopLog", [Item], [new Fact("mature", Item)], [new Fact("log", Item)], []);

    private static (SchemaValidationErrorKind, string)[] Findings(Limit limit) =>
        [.. SchemaSet.Create([], [limit]).Error.Select(static error => (error.Kind, error.OffendingSymbol))];

    [Fact]
    public void LimitsAreReadBackInOrder()
    {
        var holding = new Limit(2, [], [Holding]);

        var set = SchemaSet.Create([ChopLog()], [holding, OnePlace]).Value;

        Assert.Equal([holding, OnePlace], set.Limits);
        Assert.Empty(SchemaSet.Create([]).Value.Limits);
    }

    [Fact]
    public void SetsThatDifferInALimitOnlyAreNotEqual()
    {
        static SchemaSet With(params Limit[] limits) => SchemaSet.Create([ChopLog()], limits).Value;

        Assert.Equal(With(OnePlace), With(OnePlace));
        Assert.Equal(With(OnePlace).GetHashCode(), With(OnePlace).GetHashCode());
        Assert.NotEqual(With(OnePlace), With());
        Assert.True(With(OnePlace) != With());
        Assert.Equal(With(), SchemaSet.Create([ChopLog()]).Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ACountOutOfRangeIsRejected(int count)
    {
        var limit = new Limit(count, [], [Holding]);

        Assert.Equal(
            [(SchemaValidationErrorKind.LimitCountOutOfRange, count.ToString(System.Globalization.CultureInfo.InvariantCulture))],
            Findings(limit));
        Assert.True(SchemaSet.Create([], [new Limit(Limit.MaxCount, [], [Holding])]).IsSuccess);
    }

    [Fact]
    public void ALimitWithoutAPatternIsRejected() =>
        Assert.Equal(
            [(SchemaValidationErrorKind.LimitWithoutPattern, "limit 1 per ?item")],
            Findings(new Limit(1, [Item], [])));

    [Fact]
    public void AKeyMissingFromAPatternIsRejected() =>
        Assert.Equal(
            [(SchemaValidationErrorKind.LimitKeyNotInPattern, "?item")],
            Findings(new Limit(1, [Item], [In, new Fact("handEmpty")])));

    [Fact]
    public void ASharedVariableOutsideTheKeyIsRejectedWithTheRemedy()
    {
        var error = Assert.Single(SchemaSet.Create([], [new Limit(1, [], [In, Holding])]).Error);

        Assert.Equal(SchemaValidationErrorKind.LimitVariableShared, error.Kind);
        Assert.Equal("?item", error.OffendingSymbol);
        Assert.Equal("limit 1 in(?item, ?room), holding(?item)", error.SchemaName);
        Assert.Contains("per ?item", error.Message, StringComparison.Ordinal);
        Assert.True(SchemaSet.Create([], [new Limit(1, [Item], [In, Holding])]).IsSuccess);
    }

    [Fact]
    public void FindingsOnSchemasAndLimitsAreReportedTogether()
    {
        var schema = new OperatorSchema("Bad", [], [], [new Fact("lit", new Variable("stray"))], []);

        var errors = SchemaSet.Create([schema], [new Limit(1, [Item], [new Fact("handEmpty")])]).Error;

        Assert.Equal(
            [SchemaValidationErrorKind.UnboundEffectVariable, SchemaValidationErrorKind.LimitKeyNotInPattern],
            errors.Select(static error => error.Kind));
    }
}
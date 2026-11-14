using System.Linq;

using PlanT.Language;
using PlanT.Operators;
using PlanT.States;
using PlanT.Terms;
using PlanT.Unification;

using Xunit;

namespace PlanT.Tests.Language;

/// <summary>Shared helpers for the load tests: load and unwrap, or load and read the errors as (kind name, line, column).</summary>
internal static class Loading
{
    public static Document Loaded(string text)
    {
        var result = DocumentLoader.Load(text);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : $"'{text}' failed to load: {result.Error}");
        return result.Value;
    }

    public static (string Kind, int Line, int Column)[] Errors(string text, LoadPhase phase)
    {
        var result = DocumentLoader.Load(text);
        Assert.False(result.IsSuccess, $"'{text}' loaded");
        Assert.True(result.Error.Phase == phase, $"expected {phase} errors, got {result.Error}");
        return [.. result.Error.Select(static error => (error.Kind.Name(), error.Line, error.Column))];
    }

    public static (string Kind, int Line, int Column) SyntaxError(string text)
    {
        var errors = Errors(text, LoadPhase.Syntax);
        return Assert.Single(errors);
    }

    public static (string Kind, int Line, int Column)[] SemanticErrors(string text) => Errors(text, LoadPhase.Semantic);

    /// <summary>The single fact of a one-fact text's state.</summary>
    public static GroundFact OnlyFact(string text) => Assert.Single(Loaded(text).State.Facts);

    /// <summary>The single operator schema of a one-operator text.</summary>
    public static OperatorSchema OnlySchema(string text) => Assert.Single(Loaded(text).Schemas.Schemas);

    /// <summary>A schema's static cost value; fails on a host-computed cost.</summary>
    public static double StaticCostOf(OperatorSchema schema) =>
        Assert.IsType<StaticCost>(schema.Cost).Value.Value;

    public static StringConstant Str(string value) => new(value);

    public static Variable Var(string name) => new(name);

    public static State StateOf(params GroundFact[] facts) => State.From(facts);

    /// <summary>The bit pattern of a double, so <c>0.0</c> and <c>-0.0</c> are told apart.</summary>
    public static long Bits(double value) => BitConverter.DoubleToInt64Bits(value);

    public static Cost Evaluate(OperatorSchema schema) => schema.Cost.Evaluate(Substitution.Empty, State.Empty);
}
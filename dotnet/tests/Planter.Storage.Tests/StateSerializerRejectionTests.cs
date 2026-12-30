using Planter.Storage;

using Xunit;

namespace Planter.Storage.Tests;

public class StateSerializerRejectionTests
{
    [Fact]
    public void Deserialize_MalformedJson_ReturnsMalformedDocument()
    {
        var result = StateSerializer.Deserialize("{ this is not json");

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.MalformedDocument, result.Error.Kind);
    }

    [Fact]
    public void Deserialize_MissingFormatField_ReturnsMalformedDocument()
    {
        var json = """{ "version": 1, "facts": [] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.MalformedDocument, result.Error.Kind);
    }

    [Fact]
    public void Deserialize_WrongFormatValue_ReturnsMalformedDocumentNamingTheFoundValue()
    {
        var json = """{ "format": "not-plant-state", "version": 1, "facts": [] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.MalformedDocument, result.Error.Kind);
        Assert.Contains("not-plant-state", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_MissingVersionField_ReturnsMalformedDocument()
    {
        var json = """{ "format": "plant-state", "facts": [] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.MalformedDocument, result.Error.Kind);
    }

    [Fact]
    public void Deserialize_UnsupportedVersion_ReturnsUnsupportedFormatVersionNamingFoundAndSupported()
    {
        var json = """{ "format": "plant-state", "version": 2, "facts": [] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.UnsupportedFormatVersion, result.Error.Kind);
        Assert.Contains("version is 2", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("supports version 1", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_MissingFactsArray_ReturnsMalformedDocument()
    {
        var json = """{ "format": "plant-state", "version": 1 }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.MalformedDocument, result.Error.Kind);
    }

    [Fact]
    public void Deserialize_RootIsNotAnObject_ReturnsMalformedDocumentEndingWithHowToAct()
    {
        var result = StateSerializer.Deserialize("[]");

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.MalformedDocument, result.Error.Kind);
        Assert.EndsWith("verify the source.", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_EmptyFunctor_ReturnsInvalidFactNamingTheFactIndex()
    {
        var json = """{ "format": "plant-state", "version": 1, "facts": [ { "functor": "", "args": [] } ] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.InvalidFact, result.Error.Kind);
        Assert.Contains("fact[0].functor", result.Error.Message, StringComparison.Ordinal);
    }

    // The term model rejects a blank symbol (planner.md, Symbols): empty, or only White_Space
    // code points, U+00A0 among them. The deserializer reports it rather than letting the
    // constructor's exception escape.
    [Theory]
    [InlineData(" ")]
    [InlineData("\\t\\n")]
    [InlineData("\\u00A0")]
    public void Deserialize_BlankFunctor_ReturnsInvalidFactNamingTheFactIndex(string functor)
    {
        var json = $$"""{ "format": "plant-state", "version": 1, "facts": [ { "functor": "ok", "args": [] }, { "functor": "{{functor}}", "args": [ { "s": "x" } ] } ] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.InvalidFact, result.Error.Kind);
        Assert.Contains("fact[1].functor", result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\\t\\r\\n")]
    [InlineData("\\u00A0\\u3000")]
    public void Deserialize_BlankStringArgument_ReturnsInvalidFactNamingTheArgument(string value)
    {
        var json = $$"""{ "format": "plant-state", "version": 1, "facts": [ { "functor": "name", "args": [ { "s": "guard" }, { "s": "{{value}}" } ] } ] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.InvalidFact, result.Error.Kind);
        Assert.Contains("fact[0] argument 1", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("'s'", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_StringArgumentWithAControlCharacterOffTheList_Succeeds()
    {
        // U+001C does not have the White_Space property, so it is a valid string constant.
        var json = """{ "format": "plant-state", "version": 1, "facts": [ { "functor": "mark", "args": [ { "s": "\u001C" } ] } ] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Deserialize_UnknownTag_ReturnsInvalidFactNamingTheTagAndEndingWithHowToAct()
    {
        var json = """{ "format": "plant-state", "version": 1, "facts": [ { "functor": "count", "args": [ { "x": 3 } ] } ] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.InvalidFact, result.Error.Kind);
        Assert.Contains("fact[0] argument 0", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("'x'", result.Error.Message, StringComparison.Ordinal);
        Assert.EndsWith("restore from backup or migrate.", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_MultipleTagsInOneArgument_ReturnsInvalidFact()
    {
        var json = """{ "format": "plant-state", "version": 1, "facts": [ { "functor": "count", "args": [ { "s": "x", "i": 3 } ] } ] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.InvalidFact, result.Error.Kind);
        Assert.Contains("exactly one type tag", result.Error.Message, StringComparison.Ordinal);
    }

    // JSON has no literal token for NaN/Infinity (see the bare-literal test below), so the only
    // way strict JSON can produce a non-finite double is a numeric literal whose magnitude
    // overflows double range. System.Text.Json's GetDouble() saturates such a literal to
    // +/-Infinity rather than throwing, which is what makes this finite check genuinely
    // reachable through valid JSON, not merely defense-in-depth.
    [Fact]
    public void Deserialize_NonFiniteDoubleViaOverflowingExponent_ReturnsInvalidFactNamingFinite()
    {
        var json = """{ "format": "plant-state", "version": 1, "facts": [ { "functor": "temperature", "args": [ { "f": 1e400 } ] } ] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.InvalidFact, result.Error.Kind);
        Assert.Contains("finite", result.Error.Message, StringComparison.Ordinal);
    }

    // Confirms the JSON-syntax boundary: a bare `NaN` token is not valid JSON at all (unlike a
    // quoted string or an overflowing numeric literal), so this never reaches per-fact
    // validation - it fails at the parse step instead.
    [Fact]
    public void Deserialize_BareNaNLiteral_FailsToParseAsMalformedDocumentNotInvalidFact()
    {
        var json = """{ "format": "plant-state", "version": 1, "facts": [ { "functor": "temperature", "args": [ { "f": NaN } ] } ] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.MalformedDocument, result.Error.Kind);
    }

    [Fact]
    public void Deserialize_MissingArgsArray_ReturnsInvalidFact()
    {
        var json = """{ "format": "plant-state", "version": 1, "facts": [ { "functor": "count" } ] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.InvalidFact, result.Error.Kind);
        Assert.Contains("fact[0].args", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deserialize_GarbageArgumentShape_ReturnsInvalidFact()
    {
        var json = """{ "format": "plant-state", "version": 1, "facts": [ { "functor": "count", "args": [ "not-an-object" ] } ] }""";

        var result = StateSerializer.Deserialize(json);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.InvalidFact, result.Error.Kind);
    }
}
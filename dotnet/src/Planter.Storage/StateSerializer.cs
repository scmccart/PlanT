using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

using Planter.States;
using Planter.Terms;

namespace Planter.Storage;

/// <summary>
/// Pure, total <see cref="State"/> &#8646; JSON conversion — the documented interchange format
/// (design decision 2 in <c>openspec/changes/archive/2026-07-07-persistent-storage/design.md</c>): a
/// <c>format</c>/<c>version</c> header as the migration seam, and facts with explicit
/// single-letter typed-argument tags (<c>s</c> string, <c>i</c> long, <c>f</c> double, <c>b</c>
/// bool) so every constant round-trips exactly — a corpus string like <c>count(3)</c> cannot
/// distinguish long <c>3</c> from double <c>3.0</c> without re-lexing rules that become
/// format-stability hazards. <see cref="Serialize"/> never fails; <see cref="Deserialize"/>
/// validates everything crossing the process edge (well-formed JSON, known version, known
/// argument tags, finite doubles, non-blank functors and strings) so a <see cref="State"/> it returns is as
/// trustworthy as one built in process (design decision 3) — this class performs no IO.
/// </summary>
public static class StateSerializer
{
    private const string FormatName = "plant-state";
    private const int SupportedVersion = 1;

    /// <summary>
    /// Renders <paramref name="state"/> as a version-<c>1</c> <c>plant-state</c> JSON document.
    /// Facts are written in a deterministic order (ordinal sort by functor, then by each
    /// argument's type tag and value in turn) so that serializing the same state twice — even
    /// across process runs — always produces byte-identical output; a fact's own argument order
    /// is never reordered, since it is part of the fact's identity. Total: every <see cref="State"/>
    /// reachable through its public constructors is representable, so this method never throws
    /// for a non-null <paramref name="state"/>.
    /// </summary>
    /// <param name="state">The state to serialize.</param>
    /// <returns>The serialized document as a UTF-8 JSON string.</returns>
    public static string Serialize(State state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var orderedFacts = state.Facts
            .Select(static fact => (Fact: fact, SortKey: BuildSortKey(fact)))
            .OrderBy(static entry => entry.SortKey, StringComparer.Ordinal)
            .Select(static entry => entry.Fact);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("format", FormatName);
            writer.WriteNumber("version", SupportedVersion);
            writer.WriteStartArray("facts");

            foreach (var fact in orderedFacts)
            {
                writer.WriteStartObject();
                writer.WriteString("functor", fact.Functor);
                writer.WriteStartArray("args");

                foreach (var argument in fact.Arguments)
                {
                    writer.WriteStartObject();
                    WriteArgument(writer, (Constant)argument);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Parses and fully validates <paramref name="json"/> as a <c>plant-state</c> document,
    /// returning the reconstructed <see cref="State"/> or a <see cref="StorageError"/> naming
    /// exactly what is wrong and, for per-fact violations, the offending fact's index and field.
    /// Validation covers: well-formed JSON; the <c>format</c>/<c>version</c>/<c>facts</c> header;
    /// a supported <c>version</c>; and, per fact, a <c>functor</c> that is not blank (empty or
    /// whitespace only, the term model's rule), a well-formed <c>args</c> array, exactly one known
    /// type tag per argument, a value that is not blank for <c>s</c>-tagged arguments, and a finite
    /// value for <c>f</c>-tagged arguments. A fact assembled from validated tags is ground and flat by
    /// construction (the term model's closed <see cref="Constant"/> hierarchy admits no other shape), so
    /// no separate groundness check is needed once every argument tag has been validated.
    /// </summary>
    /// <param name="json">The document text to parse.</param>
    /// <returns>
    /// A success result carrying the reconstructed <see cref="State"/>, or a failure result
    /// carrying a <see cref="StorageError"/> whose <see cref="StorageError.Kind"/> is
    /// <see cref="StorageErrorKind.MalformedDocument"/>, <see cref="StorageErrorKind.UnsupportedFormatVersion"/>,
    /// or <see cref="StorageErrorKind.InvalidFact"/>.
    /// </returns>
    public static Result<State, StorageError> Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            return Fail<State>(
                StorageErrorKind.MalformedDocument,
                $"The document is not well-formed JSON ({exception.Message}); the file is corrupt or truncated — restore from backup or re-save it.");
        }

        using (document)
        {
            return DeserializeDocument(document.RootElement);
        }
    }

    private static Result<State, StorageError> DeserializeDocument(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return Fail<State>(
                StorageErrorKind.MalformedDocument,
                $"The document's root must be a JSON object; found {Describe(root.ValueKind)}. The file is not a Planter.Storage state document — verify the source.");
        }

        if (!TryGetNonEmptyString(root, "format", out var format))
        {
            return Fail<State>(
                StorageErrorKind.MalformedDocument,
                "The document is missing a string 'format' field naming 'plant-state'; the file is not a Planter.Storage state document — verify the source.");
        }

        if (format != FormatName)
        {
            return Fail<State>(
                StorageErrorKind.MalformedDocument,
                $"The document's 'format' field is '{format}', not the expected '{FormatName}'; the file is not a Planter.Storage state document — verify the source.");
        }

        if (!root.TryGetProperty("version", out var versionElement)
            || versionElement.ValueKind != JsonValueKind.Number
            || !versionElement.TryGetInt32(out var version))
        {
            return Fail<State>(
                StorageErrorKind.MalformedDocument,
                "The document is missing an integer 'version' field; the file is corrupt or truncated — restore from backup.");
        }

        if (version != SupportedVersion)
        {
            return Fail<State>(
                StorageErrorKind.UnsupportedFormatVersion,
                $"The document's format version is {version}, but this Planter.Storage supports version {SupportedVersion}; upgrade Planter.Storage to read a newer file, or migrate the file to version {SupportedVersion}.");
        }

        if (!root.TryGetProperty("facts", out var factsElement) || factsElement.ValueKind != JsonValueKind.Array)
        {
            return Fail<State>(
                StorageErrorKind.MalformedDocument,
                "The document is missing a 'facts' array; the file is corrupt or truncated — restore from backup.");
        }

        var facts = new List<GroundFact>(factsElement.GetArrayLength());
        var index = 0;
        foreach (var factElement in factsElement.EnumerateArray())
        {
            var factResult = DeserializeFact(factElement, index);
            if (!factResult.IsSuccess)
            {
                return Result.Failure<State, StorageError>(factResult.Error);
            }

            facts.Add(factResult.Value);
            index++;
        }

        return Result.Success<State, StorageError>(State.From(facts));
    }

    private static Result<GroundFact, StorageError> DeserializeFact(JsonElement factElement, int index)
    {
        if (factElement.ValueKind != JsonValueKind.Object)
        {
            return Fail<GroundFact>(
                StorageErrorKind.InvalidFact,
                $"fact[{index}] must be a JSON object; found {Describe(factElement.ValueKind)}. The file is corrupt or was written by an incompatible tool — restore from backup.");
        }

        if (!factElement.TryGetProperty("functor", out var functorElement)
            || functorElement.ValueKind != JsonValueKind.String
            || functorElement.GetString() is not { } functor)
        {
            return InvalidFunctor(index);
        }

        if (!factElement.TryGetProperty("args", out var argsElement) || argsElement.ValueKind != JsonValueKind.Array)
        {
            return Fail<GroundFact>(
                StorageErrorKind.InvalidFact,
                $"fact[{index}].args must be a JSON array. The file is corrupt or was written by an incompatible tool — restore from backup.");
        }

        var arguments = new Constant[argsElement.GetArrayLength()];
        var argumentIndex = 0;
        foreach (var argElement in argsElement.EnumerateArray())
        {
            var argumentResult = DeserializeArgument(argElement, index, argumentIndex);
            if (!argumentResult.IsSuccess)
            {
                return Result.Failure<GroundFact, StorageError>(argumentResult.Error);
            }

            arguments[argumentIndex] = argumentResult.Value;
            argumentIndex++;
        }

        // The term model owns the blank rule for a functor (docs/designs/planner.md, "Symbols"),
        // so its constructor is the check: a blank functor is reported, never thrown.
        try
        {
            return Result.Success<GroundFact, StorageError>(new GroundFact(functor, arguments));
        }
        catch (ArgumentException)
        {
            return InvalidFunctor(index);
        }
    }

    private static Result<GroundFact, StorageError> InvalidFunctor(int index) =>
        Fail<GroundFact>(
            StorageErrorKind.InvalidFact,
            $"fact[{index}].functor must be a string that is not empty or whitespace only. The file is corrupt or was written by an incompatible tool — restore from backup.");

    private static Result<Constant, StorageError> DeserializeArgument(JsonElement argElement, int factIndex, int argumentIndex)
    {
        if (argElement.ValueKind != JsonValueKind.Object)
        {
            return Fail<Constant>(
                StorageErrorKind.InvalidFact,
                $"fact[{factIndex}] argument {argumentIndex} must be a JSON object carrying exactly one of the tags 's', 'i', 'f', 'b'; found {Describe(argElement.ValueKind)}. The file is corrupt or was written by an incompatible tool — restore from backup.");
        }

        JsonProperty tagProperty = default;
        var tagCount = 0;
        foreach (var property in argElement.EnumerateObject())
        {
            tagCount++;
            if (tagCount == 1)
            {
                tagProperty = property;
            }
        }

        if (tagCount != 1)
        {
            return Fail<Constant>(
                StorageErrorKind.InvalidFact,
                $"fact[{factIndex}] argument {argumentIndex} must carry exactly one type tag ('s', 'i', 'f', or 'b'); found {tagCount}. The file is corrupt or was written by an incompatible tool — restore from backup.");
        }

        return tagProperty.Name switch
        {
            "s" => DeserializeStringArgument(tagProperty.Value, factIndex, argumentIndex),
            "i" => DeserializeLongArgument(tagProperty.Value, factIndex, argumentIndex),
            "f" => DeserializeDoubleArgument(tagProperty.Value, factIndex, argumentIndex),
            "b" => DeserializeBoolArgument(tagProperty.Value, factIndex, argumentIndex),
            _ => Fail<Constant>(
                StorageErrorKind.InvalidFact,
                $"fact[{factIndex}] argument {argumentIndex} has unknown type tag '{tagProperty.Name}'; known tags are 's', 'i', 'f', 'b'. The file is corrupt or written by a newer Planter.Storage — restore from backup or migrate."),
        };
    }

    private static Result<Constant, StorageError> DeserializeStringArgument(JsonElement value, int factIndex, int argumentIndex)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return Fail<Constant>(
                StorageErrorKind.InvalidFact,
                $"fact[{factIndex}] argument {argumentIndex} tag 's' must be a JSON string; found {Describe(value.ValueKind)}. The file is corrupt or was written by an incompatible tool — restore from backup.");
        }

        // The term model owns the blank rule for a string constant (docs/designs/planner.md,
        // "Symbols"), so its constructor is the check: a blank value is reported, never thrown.
        try
        {
            return Result.Success<Constant, StorageError>(Constant.Of(value.GetString() ?? string.Empty));
        }
        catch (ArgumentException)
        {
            return Fail<Constant>(
                StorageErrorKind.InvalidFact,
                $"fact[{factIndex}] argument {argumentIndex} tag 's' must not be empty or whitespace only. String constants may not be blank — check the value that produced this document.");
        }
    }

    private static Result<Constant, StorageError> DeserializeLongArgument(JsonElement value, int factIndex, int argumentIndex)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var longValue))
        {
            return Fail<Constant>(
                StorageErrorKind.InvalidFact,
                $"fact[{factIndex}] argument {argumentIndex} tag 'i' must be a JSON integer within the 64-bit signed range; found {Describe(value.ValueKind)}. The file is corrupt or was written by an incompatible tool — restore from backup.");
        }

        return Result.Success<Constant, StorageError>(Constant.Of(longValue));
    }

    private static Result<Constant, StorageError> DeserializeDoubleArgument(JsonElement value, int factIndex, int argumentIndex)
    {
        if (value.ValueKind != JsonValueKind.Number)
        {
            return Fail<Constant>(
                StorageErrorKind.InvalidFact,
                $"fact[{factIndex}] argument {argumentIndex} tag 'f' must be a JSON number; found {Describe(value.ValueKind)}. The file is corrupt or was written by an incompatible tool — restore from backup.");
        }

        var doubleValue = value.GetDouble();
        if (!double.IsFinite(doubleValue))
        {
            return Fail<Constant>(
                StorageErrorKind.InvalidFact,
                $"fact[{factIndex}] argument {argumentIndex} tag 'f' must be finite; found '{doubleValue.ToString(CultureInfo.InvariantCulture)}'. NaN and Infinity are not valid Planter constants — check the value that produced this document.");
        }

        return Result.Success<Constant, StorageError>(Constant.Of(doubleValue));
    }

    private static Result<Constant, StorageError> DeserializeBoolArgument(JsonElement value, int factIndex, int argumentIndex)
    {
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return Fail<Constant>(
                StorageErrorKind.InvalidFact,
                $"fact[{factIndex}] argument {argumentIndex} tag 'b' must be a JSON boolean; found {Describe(value.ValueKind)}. The file is corrupt or was written by an incompatible tool — restore from backup.");
        }

        return Result.Success<Constant, StorageError>(Constant.Of(value.GetBoolean()));
    }

    private static void WriteArgument(Utf8JsonWriter writer, Constant constant)
    {
        switch (constant)
        {
            case StringConstant stringConstant:
                writer.WriteString("s", stringConstant.Value);
                break;
            case LongConstant longConstant:
                writer.WriteNumber("i", longConstant.Value);
                break;
            case DoubleConstant doubleConstant:
                writer.WriteNumber("f", doubleConstant.Value);
                break;
            case BoolConstant boolConstant:
                writer.WriteBoolean("b", boolConstant.Value);
                break;
            default:
                throw new NotSupportedException($"Unknown constant type '{constant.GetType()}'; the Constant hierarchy is closed to string/long/double/bool.");
        }
    }

    // Deterministic serialization order: ordinal string comparison over a synthetic key built
    // from the functor and each argument's type tag and rendered value, in argument order. Using
    // the tag as part of the key (not just the rendered value) keeps the order total even when
    // same-position arguments differ in type across facts sharing a functor/arity.
    private static string BuildSortKey(GroundFact fact)
    {
        var builder = new StringBuilder(fact.Functor);
        foreach (var argument in fact.Arguments)
        {
            builder.Append((char)1);
            builder.Append(RenderArgumentForSortKey((Constant)argument));
        }

        return builder.ToString();
    }

    private static string RenderArgumentForSortKey(Constant constant) => constant switch
    {
        StringConstant stringConstant => "s:" + stringConstant.Value,
        LongConstant longConstant => "i:" + longConstant.Value.ToString(CultureInfo.InvariantCulture),
        DoubleConstant doubleConstant => "f:" + doubleConstant.Value.ToString("R", CultureInfo.InvariantCulture),
        BoolConstant boolConstant => "b:" + (boolConstant.Value ? "true" : "false"),
        _ => throw new NotSupportedException($"Unknown constant type '{constant.GetType()}'; the Constant hierarchy is closed to string/long/double/bool."),
    };

    private static bool TryGetNonEmptyString(JsonElement obj, string propertyName, out string value)
    {
        if (obj.TryGetProperty(propertyName, out var element) && element.ValueKind == JsonValueKind.String)
        {
            var stringValue = element.GetString();
            if (!string.IsNullOrWhiteSpace(stringValue))
            {
                value = stringValue;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static string Describe(JsonValueKind kind) => kind switch
    {
        JsonValueKind.Object => "a JSON object",
        JsonValueKind.Array => "a JSON array",
        JsonValueKind.String => "a JSON string",
        JsonValueKind.Number => "a JSON number",
        JsonValueKind.True or JsonValueKind.False => "a JSON boolean",
        JsonValueKind.Null => "JSON null",
        JsonValueKind.Undefined => "a missing value",
        _ => kind.ToString(),
    };

    private static Result<TValue, StorageError> Fail<TValue>(StorageErrorKind kind, string message) =>
        Result.Failure<TValue, StorageError>(new StorageError(kind, message));
}
using System.Collections.Immutable;
using System.Linq;

using Planter.Operators;
using Planter.Terms;

namespace Planter.ScenarioTests;

/// <summary>
/// The <c>cost</c> object shape naming a registry function. Every field is nullable so
/// <see cref="CostFunctions.Build"/> can report a precise "missing field" message rather than an
/// opaque deserialization failure.
/// </summary>
internal sealed class CostFunctionDto
{
    public string? Fn { get; set; }

    public string? Parameter { get; set; }

    public double? Unknown { get; set; }

    public double? Known { get; set; }

    public List<(string Constant, double Price)>? Prices { get; set; }

    public double? Otherwise { get; set; }
}

/// <summary>The fixed registry of named cost functions (corpus/FORMAT.md, "The cost function registry").</summary>
internal static class CostFunctions
{
    /// <summary>Builds the function that <paramref name="dto"/> names, for a schema that declares <paramref name="parameters"/>.</summary>
    /// <exception cref="ScenarioLoadException">The function or one of its fields is invalid.</exception>
    public static ComputedCost Build(
        string path, string schemaName, CostFunctionDto dto, IReadOnlyList<Variable> parameters)
    {
        var context = $"schema '{schemaName}' cost";
        ScenarioLoadException Error(string detail) => new(path, $"{context}: {detail}");

        var function = dto.Fn;
        if (string.IsNullOrWhiteSpace(function))
        {
            throw Error("'fn' is required");
        }

        T Required<T>(string field, T? value)
            where T : class => value ?? throw Error($"'{field}' is required for '{function}'");

        void Reject(string field, bool present)
        {
            if (present)
            {
                throw Error($"'{field}' is not a field of '{function}'");
            }
        }

        Cost CostOf(string field, double? value)
        {
            var number = value ?? throw Error($"'{field}' is required for '{function}'");
            try
            {
                return new Cost(number);
            }
            catch (ArgumentOutOfRangeException ex)
            {
                throw new ScenarioLoadException(path, $"{context}: '{field}' cost {number} is invalid ({ex.Message})", ex);
            }
        }

        // The one term of the token, read by the term parser inside a fact of its own.
        Term TermOf(string token)
        {
            Fact wrapped;
            try
            {
                wrapped = TermParser.ParseFact($"p({token})");
            }
            catch (TermParseException ex)
            {
                throw new ScenarioLoadException(path, $"{context}: '{token}' is not a valid term ({ex.Message})", ex);
            }

            return wrapped.Arguments is [var term] ? term : throw Error($"'{token}' must be one term");
        }

        int Position()
        {
            var token = Required("parameter", dto.Parameter);
            if (TermOf(token) is not Variable variable)
            {
                throw Error($"'{token}' must be a '?variable', not a constant");
            }

            for (var position = 0; position < parameters.Count; position++)
            {
                if (parameters[position] == variable)
                {
                    return position;
                }
            }

            throw Error($"'{token}' is not one of the schema's parameters");
        }

        switch (function)
        {
            case "argumentKnown":
                {
                    Reject("prices", dto.Prices is not null);
                    Reject("otherwise", dto.Otherwise is not null);
                    var position = Position();
                    var unknown = CostOf("unknown", dto.Unknown);
                    var known = CostOf("known", dto.Known);
                    return new ComputedCost(
                        (arguments, _) => arguments.At(position) is KnownArgument ? known : unknown);
                }

            case "argumentPrice":
                {
                    Reject("unknown", dto.Unknown is not null);
                    Reject("known", dto.Known is not null);
                    var position = Position();
                    var otherwise = CostOf("otherwise", dto.Otherwise);
                    var prices = new Dictionary<Constant, Cost>();
                    foreach (var (token, price) in Required("prices", dto.Prices))
                    {
                        if (TermOf(token) is not Constant constant)
                        {
                            throw Error($"'{token}' must be a constant, not a variable");
                        }

                        if (!prices.TryAdd(constant, CostOf("prices", price)))
                        {
                            throw Error($"'prices' lists '{token}' twice");
                        }
                    }

                    return new ComputedCost((arguments, _) =>
                        arguments.At(position).KnownValue is { } value && prices.TryGetValue(value, out var listed)
                            ? listed
                            : otherwise);
                }

            default:
                throw Error(
                    $"unknown cost function '{function}'; the registry contains only 'argumentKnown' and 'argumentPrice'");
        }
    }
}
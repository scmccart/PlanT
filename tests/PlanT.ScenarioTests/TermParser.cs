using System.Globalization;

using PlanT.Terms;

namespace PlanT.ScenarioTests;

/// <summary>
/// Parses the scenario corpus's compact term syntax into the model in <c>PlanT.Terms</c>:
/// <c>functor [ "(" arg { "," arg } ")" ]</c>, where each <c>arg</c> is either a <c>?variable</c>
/// or a constant typed by its lexical shape (identifier → string, integer → long, decimal →
/// double, <c>true</c>/<c>false</c> → bool). Terms are flat by design (no nested compounds), so
/// <c>f(g(x))</c> is a parse error, not a smaller term tree.
/// </summary>
internal static class TermParser
{
    /// <summary>Parses <paramref name="input"/> into a <see cref="Fact"/>, variables allowed.</summary>
    /// <exception cref="TermParseException">The input does not match the grammar.</exception>
    public static Fact ParseFact(string input)
    {
        var position = 0;
        var (fact, _) = ParseTermCore(input, ref position);
        SkipWhitespace(input, ref position);
        if (position != input.Length)
        {
            throw new TermParseException(input, position, "end of input");
        }

        return fact;
    }

    /// <summary>
    /// Parses <paramref name="input"/> into a <see cref="GroundFact"/>. Fails with a position at
    /// the offending <c>?variable</c> when the parsed fact is not ground.
    /// </summary>
    /// <exception cref="TermParseException">
    /// The input does not match the grammar, or parses to a non-ground fact.
    /// </exception>
    public static GroundFact ParseGroundFact(string input)
    {
        var position = 0;
        var (fact, argumentPositions) = ParseTermCore(input, ref position);
        SkipWhitespace(input, ref position);
        if (position != input.Length)
        {
            throw new TermParseException(input, position, "end of input");
        }

        for (var i = 0; i < fact.Arguments.Length; i++)
        {
            if (fact.Arguments[i] is Variable variable)
            {
                throw new TermParseException(
                    input, argumentPositions[i], $"a ground argument, found variable '?{variable.Name}'");
            }
        }

        return fact.TryGround(out var ground)
            ? ground
            : throw new TermParseException(input, position, "a ground fact");
    }

    private static (Fact Fact, IReadOnlyList<int> ArgumentPositions) ParseTermCore(string input, ref int position)
    {
        SkipWhitespace(input, ref position);
        var functor = ParseIdentifier(input, ref position, "a functor name");

        if (position >= input.Length || input[position] != '(')
        {
            return (new Fact(functor), []);
        }

        position++; // consume '('
        var arguments = new List<Term>();
        var argumentPositions = new List<int>();

        while (true)
        {
            SkipWhitespace(input, ref position);
            argumentPositions.Add(position);
            arguments.Add(ParseArgument(input, ref position));
            SkipWhitespace(input, ref position);

            if (position < input.Length && input[position] == ',')
            {
                position++;
                continue;
            }

            if (position < input.Length && input[position] == ')')
            {
                position++;
                break;
            }

            throw new TermParseException(input, position, "',' or ')'");
        }

        return (new Fact(functor, [.. arguments]), argumentPositions);
    }

    private static Term ParseArgument(string input, ref int position)
    {
        if (position >= input.Length)
        {
            throw new TermParseException(input, position, "a variable or constant");
        }

        var current = input[position];

        if (current == '?')
        {
            position++;
            var name = ParseIdentifier(input, ref position, "a variable name");
            return new Variable(name);
        }

        if (current == '-' || char.IsDigit(current))
        {
            return ParseNumber(input, ref position);
        }

        if (char.IsLetter(current))
        {
            var identifier = ParseIdentifier(input, ref position, "a constant");

            if (position < input.Length && input[position] == '(')
            {
                throw new TermParseException(
                    input, position, "a flat argument (nested compound terms are not supported)");
            }

            return identifier switch
            {
                "true" => Constant.Of(true),
                "false" => Constant.Of(false),
                _ => Constant.Of(identifier),
            };
        }

        throw new TermParseException(input, position, "a variable or constant");
    }

    private static Constant ParseNumber(string input, ref int position)
    {
        var start = position;
        if (input[position] == '-')
        {
            position++;
        }

        if (position >= input.Length || !char.IsDigit(input[position]))
        {
            throw new TermParseException(input, position, "a digit");
        }

        while (position < input.Length && char.IsDigit(input[position]))
        {
            position++;
        }

        var isDecimal = false;
        if (position < input.Length && input[position] == '.')
        {
            isDecimal = true;
            position++;
            if (position >= input.Length || !char.IsDigit(input[position]))
            {
                throw new TermParseException(input, position, "a digit after the decimal point");
            }

            while (position < input.Length && char.IsDigit(input[position]))
            {
                position++;
            }
        }

        var text = input[start..position];
        return isDecimal
            ? Constant.Of(double.Parse(text, CultureInfo.InvariantCulture))
            : Constant.Of(long.Parse(text, CultureInfo.InvariantCulture));
    }

    private static string ParseIdentifier(string input, ref int position, string expected)
    {
        if (position >= input.Length || !char.IsLetter(input[position]))
        {
            throw new TermParseException(input, position, expected);
        }

        var start = position;
        position++;
        while (position < input.Length && char.IsLetterOrDigit(input[position]))
        {
            position++;
        }

        return input[start..position];
    }

    private static void SkipWhitespace(string input, ref int position)
    {
        while (position < input.Length && char.IsWhiteSpace(input[position]))
        {
            position++;
        }
    }
}
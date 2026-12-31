using System.Globalization;

using Planter.Numbers;
using Planter.Terms;

namespace Planter.ScenarioTests;

/// <summary>
/// Parses the scenario corpus's compact term syntax into the model in <c>Planter.Terms</c>:
/// <c>functor [ "(" arg { "," arg } ")" ]</c>, where each <c>arg</c> is either a <c>?variable</c>
/// or a constant typed by its lexical shape (identifier → string, integer → long, decimal →
/// double, <c>true</c>/<c>false</c> → bool). Terms are flat by design (no nested compounds), so
/// <c>f(g(x))</c> is a parse error, not a smaller term tree. <see cref="ParseCondition"/> and
/// <see cref="ParseEffect"/> also read comparisons and sums.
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

    /// <summary>
    /// Parses <paramref name="input"/> as an item of a precondition list or of a goal: a term, or
    /// else a comparison, which starts with <c>?</c>, <c>-</c> or a digit (corpus/FORMAT.md,
    /// "Comparisons and sums"). Exactly one of the two results is not null.
    /// </summary>
    /// <exception cref="TermParseException">The input does not match the grammar.</exception>
    public static (Fact? Fact, Comparison? Comparison) ParseCondition(string input)
    {
        var position = 0;
        SkipWhitespace(input, ref position);
        if (!StartsOperand(input, position))
        {
            return (ParseFact(input), null);
        }

        var left = ParseExpression(input, ref position);
        var relation = ParseRelation(input, ref position);
        var right = ParseExpression(input, ref position);
        return position == input.Length
            ? (null, new Comparison(left, relation, right))
            : throw new TermParseException(input, position, "'+', '-' or end of input");
    }

    /// <summary>Parses <paramref name="input"/> as an effect: a term in which an argument may be a sum.</summary>
    /// <exception cref="TermParseException">The input does not match the grammar.</exception>
    public static Effect ParseEffect(string input)
    {
        var position = 0;
        var (functor, arguments) = ParseFunctorAnd(input, ref position, ParseEffectArgument);
        return position == input.Length
            ? Effect.Of(functor, [.. arguments])
            : throw new TermParseException(input, position, "end of input");
    }

    private static EffectArgument ParseEffectArgument(string input, ref int position) =>
        StartsOperand(input, position)
            ? EffectArgument.Of(ParseExpression(input, ref position))
            : EffectArgument.Of(ParseArgument(input, ref position));

    private static bool StartsOperand(string input, int position) =>
        position < input.Length && (input[position] == '?' || input[position] == '-' || char.IsDigit(input[position]));

    // Leaves position at the first thing after the expression that is not whitespace.
    private static Expression ParseExpression(string input, ref int position)
    {
        var expression = Expression.Of(ParseOperand(input, ref position));
        while (true)
        {
            SkipWhitespace(input, ref position);
            if (position >= input.Length || input[position] is not ('+' or '-'))
            {
                return expression;
            }

            var sign = input[position] == '+' ? Sign.Plus : Sign.Minus;
            position++;
            expression = expression.Then(sign, ParseOperand(input, ref position));
        }
    }

    private static Operand ParseOperand(string input, ref int position)
    {
        SkipWhitespace(input, ref position);
        if (!StartsOperand(input, position))
        {
            throw new TermParseException(input, position, "a variable or a number");
        }

        // What starts like a number is one.
        var term = ParseArgument(input, ref position);
        return term is Variable variable ? Operand.Of(variable) : Operand.Of(Number.From((Constant)term)!);
    }

    private static Relation ParseRelation(string input, ref int position)
    {
        if (position >= input.Length || input[position] is not ('<' or '>'))
        {
            throw new TermParseException(input, position, "'+', '-', '<', '<=', '>' or '>='");
        }

        var less = input[position] == '<';
        position++;
        var orEqual = position < input.Length && input[position] == '=';
        if (orEqual)
        {
            position++;
        }

        return (less, orEqual) switch
        {
            (true, false) => Relation.Less,
            (true, true) => Relation.AtMost,
            (false, false) => Relation.Greater,
            (false, true) => Relation.AtLeast,
        };
    }

    private delegate T ArgumentParser<T>(string input, ref int position);

    // A functor and its arguments, each read by argument, and the whitespace after them.
    private static (string Functor, List<T> Arguments) ParseFunctorAnd<T>(
        string input, ref int position, ArgumentParser<T> argument)
    {
        SkipWhitespace(input, ref position);
        var functor = ParseIdentifier(input, ref position, "a functor name");
        var arguments = new List<T>();

        if (position < input.Length && input[position] == '(')
        {
            position++;
            while (true)
            {
                SkipWhitespace(input, ref position);
                arguments.Add(argument(input, ref position));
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
        }

        SkipWhitespace(input, ref position);
        return (functor, arguments);
    }

    private static (Fact Fact, IReadOnlyList<int> ArgumentPositions) ParseTermCore(string input, ref int position)
    {
        var argumentPositions = new List<int>();
        var (functor, arguments) = ParseFunctorAnd(input, ref position, (string text, ref int at) =>
        {
            argumentPositions.Add(at);
            return ParseArgument(text, ref at);
        });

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
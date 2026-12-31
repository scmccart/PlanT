using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text;

using Planter.Goals;
using Planter.Numbers;
using Planter.Operators;
using Planter.Planning;
using Planter.Terms;

namespace Planter.Language;

/// <summary>
/// Writes a <see cref="Document"/> as canonical Planter language text: a pure computation that never
/// throws for any document.
/// </summary>
/// <remarks>
/// The layout is <c>docs/designs/language.md</c>, "Canonical layout", byte for byte and identical
/// in every Planter implementation. The text loads back (<see cref="DocumentLoader.Load"/>) to a
/// document equal to the one written, with the same static costs, and writing that document again
/// gives the same text.
/// </remarks>
public static class DocumentWriter
{
    /// <summary>Writes <paramref name="document"/> as canonical text.</summary>
    /// <remarks>
    /// <para>
    /// The facts come first, one per line in <c>docs/designs/planner.md</c>'s canonical condition
    /// order; then the limits in schema-set order, one per line; then the operators in schema-set
    /// order, with one blank line between them; then the goals in document order. The four groups
    /// are separated by one blank line, an empty group is
    /// omitted with its separator, and a non-empty text ends with one line feed. The empty document
    /// writes the empty text.
    /// </para>
    /// <para>
    /// This is the <b>language form</b>: it quotes a string constant that is not an identifier (or
    /// is a reserved word) and writes a double so it reads back as a double, so it is exact. A
    /// fact's <c>ToString</c> is the <b>display form</b>, for people; it never quotes a string and
    /// is unchanged by the language.
    /// </para>
    /// </remarks>
    /// <param name="document">The document to write.</param>
    /// <returns>
    /// The canonical text, or the first <see cref="WriteError"/> in writing order (the facts in
    /// canonical order, then each limit's key and patterns, then each operator's name, parameters, cost, <c>needs</c>, <c>adds</c>, and
    /// <c>drops</c>, then each goal's name and conditions) when the document holds a name or
    /// variable that is not an identifier or is a reserved word, a variable with a
    /// standardize-apart generation, or a host-computed cost. Every string constant has a written
    /// form.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code>
    /// var document = DocumentLoader.Load("at(guard, \"Old Tom\").\noperator Wait cost 1.").Value;
    /// var text = DocumentWriter.Write(document).Value;
    /// // text == "at(guard, \"Old Tom\").\n\noperator Wait.\n"
    /// </code>
    /// </example>
    public static Result<string, WriteError> Write(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var groups = new List<string>(4);
        var text = new StringBuilder();

        var facts = document.State.Facts.ToList();
        facts.Sort(static (a, b) => ConditionOrder.CompareConditions(a, b));
        foreach (var fact in facts)
        {
            if (!TryWriteTerm(text, fact, out var error))
            {
                return Result.Failure<string, WriteError>(error);
            }

            text.Append(".\n");
        }

        AddGroup(groups, text);

        foreach (var limit in document.Schemas.Limits)
        {
            if (!TryWriteLimit(text, limit, out var error))
            {
                return Result.Failure<string, WriteError>(error);
            }
        }

        AddGroup(groups, text);

        var operators = new List<string>(document.Schemas.Schemas.Count);
        foreach (var schema in document.Schemas.Schemas)
        {
            if (!TryWriteOperator(text, schema, out var error))
            {
                return Result.Failure<string, WriteError>(error);
            }

            operators.Add(text.ToString());
            text.Clear();
        }

        if (operators.Count > 0)
        {
            groups.Add(string.Join("\n", operators));
        }

        foreach (var goal in document.Goals)
        {
            if (!TryWriteGoal(text, goal, out var error))
            {
                return Result.Failure<string, WriteError>(error);
            }
        }

        AddGroup(groups, text);

        return Result.Success<string, WriteError>(string.Join("\n", groups));
    }

    private static void AddGroup(List<string> groups, StringBuilder text)
    {
        if (text.Length > 0)
        {
            groups.Add(text.ToString());
            text.Clear();
        }
    }

    private static bool TryWriteLimit(StringBuilder text, Limit limit, [NotNullWhen(false)] out WriteError? error)
    {
        error = null;
        text.Append("limit ").Append(limit.Count.ToString(CultureInfo.InvariantCulture));
        for (var index = 0; index < limit.Key.Length; index++)
        {
            text.Append(index == 0 ? " per " : ", ");
            if (!TryWriteVariable(text, limit.Key[index], out error))
            {
                return false;
            }
        }

        text.Append(' ');
        if (!TryWriteTerms(text, limit.Patterns, out error))
        {
            return false;
        }

        text.Append(".\n");
        return true;
    }

    private static bool TryWriteOperator(StringBuilder text, OperatorSchema schema, [NotNullWhen(false)] out WriteError? error)
    {
        text.Append("operator ");
        if (!TryWriteName(text, schema.Name, "operator name", out error))
        {
            return false;
        }

        if (!schema.Parameters.IsEmpty)
        {
            text.Append('(');
            for (var index = 0; index < schema.Parameters.Length; index++)
            {
                if (index > 0)
                {
                    text.Append(", ");
                }

                if (!TryWriteVariable(text, schema.Parameters[index], out error))
                {
                    return false;
                }
            }

            text.Append(')');
        }

        switch (schema.Cost)
        {
            case StaticCost { Value.Value: var value }:
                if (BitConverter.DoubleToInt64Bits(value) != BitConverter.DoubleToInt64Bits(1.0))
                {
                    text.Append(" cost ").Append(RenderCost(value));
                }

                break;
            default:
                error = new WriteError(
                    WriteErrorKind.UnwritableCost,
                    $"The operator '{schema.Name}' has a cost computed by the host, which the language cannot express.");
                return false;
        }

        if (!schema.Preconditions.IsEmpty || !schema.Comparisons.IsEmpty)
        {
            text.Append("\n    needs ");
            if (!TryWriteConditions(text, schema.Preconditions, schema.Comparisons, out error))
            {
                return false;
            }
        }

        if (!schema.AddList.IsEmpty)
        {
            text.Append("\n    adds ");
            if (!TryWriteEffects(text, schema.AddList, out error))
            {
                return false;
            }
        }

        if (!schema.DeleteList.IsEmpty)
        {
            text.Append("\n    drops ");
            if (!TryWriteTerms(text, schema.DeleteList, out error))
            {
                return false;
            }
        }

        text.Append(".\n");
        return true;
    }

    private static bool TryWriteGoal(StringBuilder text, NamedGoal goal, [NotNullWhen(false)] out WriteError? error)
    {
        error = null;
        if (goal.Name is { } name)
        {
            if (!TryWriteName(text, name, "goal name", out error))
            {
                return false;
            }

            text.Append(' ');
        }

        text.Append("?- ");
        if (!TryWriteConditions(text, goal.Goal.Conditions, goal.Goal.Comparisons, out error))
        {
            return false;
        }

        text.Append(".\n");
        return true;
    }

    /// <summary>Terms separated by a comma and one space, in the document's order.</summary>
    private static bool TryWriteTerms(StringBuilder text, IReadOnlyList<Fact> terms, [NotNullWhen(false)] out WriteError? error)
    {
        error = null;
        for (var index = 0; index < terms.Count; index++)
        {
            if (index > 0)
            {
                text.Append(", ");
            }

            if (!TryWriteTerm(text, terms[index], out error))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A bare functor, or <c>functor(arg, arg)</c>.</summary>
    private static bool TryWriteTerm(StringBuilder text, Fact term, [NotNullWhen(false)] out WriteError? error)
    {
        if (!TryWriteName(text, term.Functor, "functor", out error))
        {
            return false;
        }

        if (term.Arguments.IsEmpty)
        {
            return true;
        }

        text.Append('(');
        for (var index = 0; index < term.Arguments.Length; index++)
        {
            if (index > 0)
            {
                text.Append(", ");
            }

            if (!TryWriteArgument(text, term.Arguments[index], out error))
            {
                return false;
            }
        }

        text.Append(')');
        return true;
    }

    private static bool TryWriteArgument(StringBuilder text, Term argument, [NotNullWhen(false)] out WriteError? error) =>
        argument is Variable variable
            ? TryWriteVariable(text, variable, out error)
            : TryWriteConstant(text, (Constant)argument, out error);

    /// <summary>The terms, then the comparisons.</summary>
    private static bool TryWriteConditions(
        StringBuilder text,
        IReadOnlyList<Fact> terms,
        IReadOnlyList<Comparison> comparisons,
        [NotNullWhen(false)] out WriteError? error)
    {
        if (!TryWriteTerms(text, terms, out error))
        {
            return false;
        }

        for (var index = 0; index < comparisons.Count; index++)
        {
            if (index > 0 || terms.Count > 0)
            {
                text.Append(", ");
            }

            var comparison = comparisons[index];
            if (!TryWriteExpression(text, comparison.Left, out error))
            {
                return false;
            }

            text.Append(comparison.Relation switch
            {
                Relation.Less => " < ",
                Relation.AtMost => " <= ",
                Relation.Greater => " > ",
                _ => " >= ",
            });
            if (!TryWriteExpression(text, comparison.Right, out error))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryWriteEffects(
        StringBuilder text, IReadOnlyList<Effect> effects, [NotNullWhen(false)] out WriteError? error)
    {
        error = null;
        for (var index = 0; index < effects.Count; index++)
        {
            if (index > 0)
            {
                text.Append(", ");
            }

            if (!(effects[index] is FactEffect plain
                    ? TryWriteTerm(text, plain.Fact, out error)
                    : TryWriteComputed(text, (ComputedFact)effects[index], out error)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryWriteComputed(StringBuilder text, ComputedFact fact, [NotNullWhen(false)] out WriteError? error)
    {
        if (!TryWriteName(text, fact.Functor, "functor", out error))
        {
            return false;
        }

        // A computed fact holds a sum, so it has an argument.
        text.Append('(');
        for (var index = 0; index < fact.Arguments.Length; index++)
        {
            if (index > 0)
            {
                text.Append(", ");
            }

            if (!(fact.Arguments[index] is TermArgument term
                    ? TryWriteArgument(text, term.Term, out error)
                    : TryWriteExpression(text, ((SumArgument)fact.Arguments[index]).Sum, out error)))
            {
                return false;
            }
        }

        text.Append(')');
        return true;
    }

    /// <summary>Operands as arguments are written, with one space on either side of every sign.</summary>
    private static bool TryWriteExpression(
        StringBuilder text, Expression expression, [NotNullWhen(false)] out WriteError? error)
    {
        if (!TryWriteOperand(text, expression.First, out error))
        {
            return false;
        }

        foreach (var (sign, operand) in expression.Rest)
        {
            text.Append(sign == Sign.Plus ? " + " : " - ");
            if (!TryWriteOperand(text, operand, out error))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryWriteOperand(StringBuilder text, Operand operand, [NotNullWhen(false)] out WriteError? error) =>
        operand is VariableOperand variable
            ? TryWriteVariable(text, variable.Variable, out error)
            : TryWriteConstant(text, ((NumberOperand)operand).Number.Constant, out error);

    private static bool TryWriteName(StringBuilder text, string name, string role, [NotNullWhen(false)] out WriteError? error)
    {
        if (!Lexicon.IsIdentifier(name))
        {
            error = new WriteError(
                WriteErrorKind.UnwritableName,
                $"The {role} \"{name}\" is not an identifier, so it has no written form.");
            return false;
        }

        if (Lexicon.IsReserved(name))
        {
            error = new WriteError(
                WriteErrorKind.UnwritableName,
                $"The {role} '{name}' is a reserved word, so it has no written form.");
            return false;
        }

        text.Append(name);
        error = null;
        return true;
    }

    private static bool TryWriteVariable(StringBuilder text, Variable variable, [NotNullWhen(false)] out WriteError? error)
    {
        if (variable.Generation != 0)
        {
            error = new WriteError(
                WriteErrorKind.UnwritableVariable,
                $"The variable '{variable}' carries a standardize-apart generation, which '?{variable.Name}' cannot express.");
            return false;
        }

        if (!Lexicon.IsIdentifier(variable.Name) || Lexicon.IsReserved(variable.Name))
        {
            error = new WriteError(
                WriteErrorKind.UnwritableVariable,
                $"The variable name \"{variable.Name}\" is not an identifier or is a reserved word, so it has no written form.");
            return false;
        }

        text.Append('?').Append(variable.Name);
        error = null;
        return true;
    }

    /// <summary>
    /// Every constant has a written form: a string is quoted when it must be, and a double keeps a
    /// <c>.</c> or an <c>E</c> so it reads back as a double. A string constant is never blank (the
    /// term model rejects one), and a quoted string writes each line feed as <c>\n</c> so it closes
    /// on the line it opens on, so every string loads back equal.
    /// </summary>
    private static bool TryWriteConstant(StringBuilder text, Constant constant, [NotNullWhen(false)] out WriteError? error)
    {
        error = null;
        switch (constant)
        {
            case StringConstant { Value: var value }:
                if (Lexicon.IsIdentifier(value) && !Lexicon.IsReserved(value))
                {
                    text.Append(value);
                    break;
                }

                text.Append('"');
                foreach (var c in value)
                {
                    switch (c)
                    {
                        case '"':
                            text.Append("\\\"");
                            break;
                        case '\\':
                            text.Append("\\\\");
                            break;
                        case '\n':
                            text.Append("\\n");
                            break;
                        default:
                            // Every other code point, a carriage return and a tab among them, is itself.
                            text.Append(c);
                            break;
                    }
                }

                text.Append('"');
                break;
            case LongConstant { Value: var value }:
                text.Append(value.ToString(CultureInfo.InvariantCulture));
                break;
            case DoubleConstant { Value: var value }:
                // Zero of either sign is `0.0`; .NET would render negative zero as `-0`.
                var rendered = value == 0 ? "0" : value.ToString(CultureInfo.InvariantCulture);
                text.Append(rendered);
                if (!rendered.Contains('.', StringComparison.Ordinal) && !rendered.Contains('E', StringComparison.Ordinal))
                {
                    text.Append(".0");
                }

                break;
            case BoolConstant { Value: var value }:
                text.Append(value ? "true" : "false");
                break;
        }

        return true;
    }

    /// <summary>
    /// planner.md's canonical cost rendering: the canonical double rendering, unchanged, with zero
    /// of either sign written <c>0</c>.
    /// </summary>
    private static string RenderCost(double value) =>
        value == 0 ? "0" : value.ToString(CultureInfo.InvariantCulture);
}
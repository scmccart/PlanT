using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.Terms;

namespace PlanT.Language;

/// <summary>
/// Writes a <see cref="Document"/> as canonical PlanT language text: a pure computation that never
/// throws for any document.
/// </summary>
/// <remarks>
/// The layout is <c>docs/designs/language.md</c>, "Canonical layout", byte for byte and identical
/// in every PlanT implementation. The text loads back (<see cref="DocumentLoader.Load"/>) to a
/// document equal to the one written, with the same static costs, and writing that document again
/// gives the same text.
/// </remarks>
public static class DocumentWriter
{
    /// <summary>Writes <paramref name="document"/> as canonical text.</summary>
    /// <remarks>
    /// <para>
    /// The facts come first, one per line in <c>docs/designs/planner.md</c>'s canonical condition
    /// order; then the operators in schema-set order, with one blank line between them; then the
    /// goals in document order. The three groups are separated by one blank line, an empty group is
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
    /// canonical order, then each operator's name, parameters, cost, <c>needs</c>, <c>adds</c>, and
    /// <c>drops</c>, then each goal's name and conditions) when the document holds a name or
    /// variable that is not an identifier or is a reserved word, a variable with a
    /// standardize-apart generation, a host-computed cost, or a blank string constant.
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

        var groups = new List<string>(3);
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

        foreach (var (word, terms) in new[]
                 {
                     ("needs", schema.Preconditions),
                     ("adds", schema.AddList),
                     ("drops", schema.DeleteList),
                 })
        {
            if (terms.IsEmpty)
            {
                continue;
            }

            text.Append("\n    ").Append(word).Append(' ');
            if (!TryWriteTerms(text, terms, out error))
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
        if (!TryWriteTerms(text, goal.Goal.Conditions, out error))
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

            switch (term.Arguments[index])
            {
                case Variable variable:
                    if (!TryWriteVariable(text, variable, out error))
                    {
                        return false;
                    }

                    break;
                case Constant constant:
                    if (!TryWriteConstant(text, constant, out error))
                    {
                        return false;
                    }

                    break;
            }
        }

        text.Append(')');
        return true;
    }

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
    /// Every constant but a blank string has a written form: a string is quoted when it must be,
    /// and a double keeps a <c>.</c> or an <c>E</c> so it reads back as a double.
    /// <see cref="StringConstant"/> accepts a whitespace-only value, which quoted would load as a
    /// <c>blankString</c>, so a blank string is an <see cref="WriteErrorKind.UnwritableString"/>.
    /// </summary>
    private static bool TryWriteConstant(StringBuilder text, Constant constant, [NotNullWhen(false)] out WriteError? error)
    {
        error = null;
        switch (constant)
        {
            case StringConstant { Value: var value } when Lexicon.IsBlank(value):
                error = new WriteError(
                    WriteErrorKind.UnwritableString,
                    $"The string {Escaped(value)} is blank, so it has no written form.");
                return false;
            case StringConstant { Value: var value }:
                if (Lexicon.IsIdentifier(value) && !Lexicon.IsReserved(value))
                {
                    text.Append(value);
                    break;
                }

                text.Append('"');
                foreach (var c in value)
                {
                    if (c is '"' or '\\')
                    {
                        text.Append('\\');
                    }

                    text.Append(c);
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

    /// <summary>A blank string quoted with each code point escaped, so a message shows what is there.</summary>
    private static string Escaped(string value)
    {
        var quoted = new StringBuilder("\"");
        foreach (var c in value)
        {
            quoted.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}");
        }

        return quoted.Append('"').ToString();
    }

    /// <summary>
    /// planner.md's canonical cost rendering: the canonical double rendering, unchanged, with zero
    /// of either sign written <c>0</c>.
    /// </summary>
    private static string RenderCost(double value) =>
        value == 0 ? "0" : value.ToString(CultureInfo.InvariantCulture);
}
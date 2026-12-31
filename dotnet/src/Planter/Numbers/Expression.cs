using System.Collections.Immutable;
using System.Linq;
using System.Text;

using Planter.Terms;
using Planter.Unification;

namespace Planter.Numbers;

/// <summary><c>+</c> or <c>-</c>, between two operands of an <see cref="Expression"/>.</summary>
public enum Sign
{
    /// <summary><c>+</c></summary>
    Plus,

    /// <summary><c>-</c></summary>
    Minus,
}

/// <summary>
/// One operand of an <see cref="Expression"/>: a <see cref="VariableOperand"/> or a
/// <see cref="NumberOperand"/>. A variable, a <see cref="Number"/> or a <see cref="long"/> converts to
/// an operand.
/// </summary>
public abstract record Operand
{
    private protected Operand()
    {
    }

    /// <summary>The operand <paramref name="variable"/>, which a precondition or a goal condition has to bind.</summary>
    public static Operand Of(Variable variable) => new VariableOperand(variable);

    /// <summary>The operand <paramref name="number"/>.</summary>
    public static Operand Of(Number number) => new NumberOperand(number);

    /// <summary>The operand <paramref name="variable"/>.</summary>
    public static implicit operator Operand(Variable variable) => Of(variable);

    /// <summary>The operand <paramref name="number"/>.</summary>
    public static implicit operator Operand(Number number) => Of(number);

    /// <summary>The integer operand <paramref name="value"/>.</summary>
    public static implicit operator Operand(long value) => Of(Number.Of(value));

    internal Number? Evaluate(Func<Variable, Constant?> valueOf) => this switch
    {
        VariableOperand operand => valueOf(operand.Variable) is { } constant ? Number.From(constant) : null,
        _ => ((NumberOperand)this).Number,
    };

    internal Operand Renamed(Renaming renaming) =>
        this is VariableOperand operand ? Of(renaming.Rename(operand.Variable)) : this;
}

/// <summary>A variable as an operand.</summary>
public sealed record VariableOperand : Operand
{
    /// <summary>The operand <paramref name="variable"/>.</summary>
    public VariableOperand(Variable variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        Variable = variable;
    }

    /// <summary>The variable.</summary>
    public Variable Variable { get; }

    /// <summary>Renders the variable.</summary>
    public override string ToString() => Variable.ToString();
}

/// <summary>A number as an operand.</summary>
public sealed record NumberOperand : Operand
{
    /// <summary>The operand <paramref name="number"/>.</summary>
    public NumberOperand(Number number)
    {
        ArgumentNullException.ThrowIfNull(number);
        Number = number;
    }

    /// <summary>The number.</summary>
    public Number Number { get; }

    /// <summary>Renders the number.</summary>
    public override string ToString() => Number.ToString();
}

/// <summary>
/// One operand, or several joined by <c>+</c> and <c>-</c> and read from left to right. An
/// expression of two or more operands is a sum.
/// </summary>
/// <remarks>
/// Two expressions are equal when they are written alike. Nothing is worked out, so
/// <c>?h - 2 - 1</c> is not equal to <c>?h - 3</c>.
/// </remarks>
/// <example>
/// <code>
/// var expression = Expression.Of(new Variable("h")).Minus(3);
/// // expression.ToString() == "?h - 3"
/// </code>
/// </example>
public sealed record Expression
{
    private Expression(Operand first, ImmutableArray<(Sign Sign, Operand Operand)> rest)
    {
        First = first;
        Rest = rest;
    }

    /// <summary>The first operand.</summary>
    public Operand First { get; }

    /// <summary>The operands after the first, each with the sign before it.</summary>
    public ImmutableArray<(Sign Sign, Operand Operand)> Rest { get; }

    /// <summary>Whether this is a sum: two operands or more.</summary>
    public bool IsSum => !Rest.IsEmpty;

    /// <summary>The variables, in the order they are written. One that is written twice comes twice.</summary>
    public IEnumerable<Variable> Variables =>
        Rest.Select(static part => part.Operand).Prepend(First)
            .OfType<VariableOperand>()
            .Select(static operand => operand.Variable);

    /// <summary>The expression of one operand.</summary>
    public static Expression Of(Operand operand)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return new Expression(operand, []);
    }

    /// <summary>This expression, <c>+ operand</c>.</summary>
    public Expression Plus(Operand operand) => Then(Sign.Plus, operand);

    /// <summary>This expression, <c>- operand</c>.</summary>
    public Expression Minus(Operand operand) => Then(Sign.Minus, operand);

    /// <summary>This expression, then <paramref name="sign"/> and <paramref name="operand"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sign"/> is not a defined sign.</exception>
    public Expression Then(Sign sign, Operand operand)
    {
        if (sign is not (Sign.Plus or Sign.Minus))
        {
            throw new ArgumentOutOfRangeException(nameof(sign), sign, "Not a defined sign.");
        }

        ArgumentNullException.ThrowIfNull(operand);
        return new Expression(First, Rest.Add((sign, operand)));
    }

    /// <summary>
    /// The number this expression gives when <paramref name="valueOf"/> holds the values of its
    /// variables, or <see langword="null"/> when it gives nothing: a variable without a value or with
    /// one that is not a number, or a result out of range after any one sign.
    /// </summary>
    /// <param name="valueOf">The value of a variable, or <see langword="null"/> when it has none.</param>
    public Number? Evaluate(Func<Variable, Constant?> valueOf)
    {
        ArgumentNullException.ThrowIfNull(valueOf);

        var total = First.Evaluate(valueOf);
        foreach (var (sign, operand) in Rest)
        {
            if (total is null || operand.Evaluate(valueOf) is not { } next)
            {
                return null;
            }

            total = total.Combine(sign, next);
        }

        return total;
    }

    /// <summary>Structural equality: the same operands and signs, in the same order.</summary>
    public bool Equals(Expression? other) =>
        other is not null && First.Equals(other.First) && Rest.SequenceEqual(other.Rest);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(First);
        foreach (var part in Rest)
        {
            hash.Add(part);
        }

        return hash.ToHashCode();
    }

    /// <summary>Renders the expression as the Planter language writes it: <c>?h - 3</c>.</summary>
    public override string ToString()
    {
        var text = new StringBuilder(First.ToString());
        foreach (var (sign, operand) in Rest)
        {
            text.Append(sign == Sign.Plus ? " + " : " - ").Append(operand);
        }

        return text.ToString();
    }

    internal Expression Renamed(Renaming renaming) => new(
        First.Renamed(renaming),
        [.. Rest.Select(part => (part.Sign, part.Operand.Renamed(renaming)))]);
}
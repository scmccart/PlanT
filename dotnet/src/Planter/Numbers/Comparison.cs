using System.Linq;

using Planter.Terms;
using Planter.Unification;

namespace Planter.Numbers;

/// <summary>How the two sides of a <see cref="Comparison"/> must stand to each other.</summary>
public enum Relation
{
    /// <summary><c>&lt;</c></summary>
    Less,

    /// <summary><c>&lt;=</c></summary>
    AtMost,

    /// <summary><c>&gt;</c></summary>
    Greater,

    /// <summary><c>&gt;=</c></summary>
    AtLeast,
}

/// <summary>A condition on numbers, such as <c>?ammo &gt;= 1</c>. It is not a fact, and it binds no variable.</summary>
public sealed record Comparison
{
    /// <summary>The comparison <c>left relation right</c>.</summary>
    /// <param name="left">The left side.</param>
    /// <param name="relation">The relation the sides must have.</param>
    /// <param name="right">The right side.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="relation"/> is not a defined relation.</exception>
    public Comparison(Expression left, Relation relation, Expression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (relation is < Relation.Less or > Relation.AtLeast)
        {
            throw new ArgumentOutOfRangeException(nameof(relation), relation, "Not a defined relation.");
        }

        Left = left;
        Relation = relation;
        Right = right;
    }

    /// <summary>The left side.</summary>
    public Expression Left { get; }

    /// <summary>The relation the sides must have.</summary>
    public Relation Relation { get; }

    /// <summary>The right side.</summary>
    public Expression Right { get; }

    /// <summary>The variables of both sides, in the order they are written.</summary>
    public IEnumerable<Variable> Variables => Left.Variables.Concat(Right.Variables);

    /// <summary>
    /// Whether the comparison is true when <paramref name="valueOf"/> holds the values of its
    /// variables. It is false when either side gives nothing. The two exact values are compared, so
    /// the integer 4 and the double 4.0 are neither greater nor less than each other.
    /// </summary>
    /// <param name="valueOf">The value of a variable, or <see langword="null"/> when it has none.</param>
    public bool Holds(Func<Variable, Constant?> valueOf)
    {
        if (Left.Evaluate(valueOf) is not { } left || Right.Evaluate(valueOf) is not { } right)
        {
            return false;
        }

        var order = left.CompareTo(right);
        return Relation switch
        {
            Relation.Less => order < 0,
            Relation.AtMost => order <= 0,
            Relation.Greater => order > 0,
            _ => order >= 0,
        };
    }

    /// <summary>Renders the comparison as the Planter language writes it: <c>?h &lt;= 0</c>.</summary>
    public override string ToString()
    {
        var sign = Relation switch
        {
            Relation.Less => "<",
            Relation.AtMost => "<=",
            Relation.Greater => ">",
            _ => ">=",
        };
        return $"{Left} {sign} {Right}";
    }

    internal bool HoldsUnder(Substitution bindings) =>
        Holds(variable => bindings.Walk(variable) as Constant);

    internal Comparison Renamed(Renaming renaming) =>
        new(Left.Renamed(renaming), Relation, Right.Renamed(renaming));
}
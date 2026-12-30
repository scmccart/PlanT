namespace Planter.Language;

/// <summary>
/// A 1-based line and column in a loaded text, with columns counted in Unicode code points.
/// </summary>
/// <remarks>
/// A line feed (U+000A) ends a line. Every other code point, including a carriage return and a
/// tab, advances the column by one, and an unpaired UTF-16 surrogate counts as one code point. A
/// single leading U+FEFF occupies no column. See <c>docs/designs/language.md</c>, "Characters and
/// positions". Positions order by line, then column.
/// </remarks>
/// <param name="Line">The 1-based line.</param>
/// <param name="Column">The 1-based column, counted in code points.</param>
public readonly record struct Position(int Line, int Column) : IComparable<Position>
{
    /// <summary>Line 1, column 1: the start of every text, and the end of the empty text.</summary>
    public static Position Start { get; } = new(1, 1);

    /// <summary>Orders by <see cref="Line"/>, then by <see cref="Column"/>.</summary>
    public int CompareTo(Position other)
    {
        var line = Line.CompareTo(other.Line);
        return line != 0 ? line : Column.CompareTo(other.Column);
    }

    /// <summary>Whether <paramref name="left"/> comes before <paramref name="right"/>.</summary>
    public static bool operator <(Position left, Position right) => left.CompareTo(right) < 0;

    /// <summary>Whether <paramref name="left"/> comes after <paramref name="right"/>.</summary>
    public static bool operator >(Position left, Position right) => left.CompareTo(right) > 0;

    /// <summary>Whether <paramref name="left"/> comes before or at <paramref name="right"/>.</summary>
    public static bool operator <=(Position left, Position right) => left.CompareTo(right) <= 0;

    /// <summary>Whether <paramref name="left"/> comes after or at <paramref name="right"/>.</summary>
    public static bool operator >=(Position left, Position right) => left.CompareTo(right) >= 0;

    /// <summary>Renders <c>line:column</c>, for example <c>3:14</c>.</summary>
    public override string ToString() => $"{Line}:{Column}";
}
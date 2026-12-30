using System.Diagnostics.CodeAnalysis;

namespace Planter.Terms;

/// <summary>
/// The term model's one blank rule for symbols: a functor, a variable name, or a string constant
/// (<c>docs/designs/planner.md</c>, "Symbols").
/// </summary>
/// <remarks>
/// The rule is planner.md's fixed list of the 25 code points with the Unicode White_Space property,
/// checked as written and never against the runtime's Unicode table, so it is the same in every
/// Planter implementation and does not change with a runtime's Unicode version. The language layer's
/// <c>blankString</c> check uses this same test.
/// </remarks>
internal static class Symbols
{
    /// <summary>
    /// True when <paramref name="value"/> is <see langword="null"/>, empty, or holds only code
    /// points on the list.
    /// </summary>
    /// <remarks>
    /// Every listed code point is a single UTF-16 unit and none is a surrogate, so testing the units
    /// gives the code-point answer: a string holding any surrogate is not blank.
    /// </remarks>
    public static bool IsBlank([NotNullWhen(false)] string? value)
    {
        if (value is null)
        {
            return true;
        }

        foreach (var c in value)
        {
            if (!IsWhiteSpace(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The 25 White_Space code points of planner.md's table. Not <see cref="char.IsWhiteSpace(char)"/>:
    /// the rule is this list, not whatever the runtime's table says.
    /// </summary>
    private static bool IsWhiteSpace(char c) => c switch
    {
        // U+0009 to U+000D: tab, line feed, vertical tab, form feed, carriage return.
        >= (char)0x0009 and <= (char)0x000D => true,

        // Space, next line, no-break space, Ogham space mark.
        (char)0x0020 or (char)0x0085 or (char)0x00A0 or (char)0x1680 => true,

        // U+2000 to U+200A: en quad through hair space.
        >= (char)0x2000 and <= (char)0x200A => true,

        // Line separator, paragraph separator, narrow no-break space, medium mathematical space,
        // ideographic space.
        (char)0x2028 or (char)0x2029 or (char)0x202F or (char)0x205F or (char)0x3000 => true,

        _ => false,
    };
}
namespace Planter.ScenarioTests;

/// <summary>
/// Thrown by <see cref="TermParser"/> when a term string does not match the grammar. Carries the
/// offending input, the 0-based character position where parsing failed, and what was expected
/// there, so a scenario author sees exactly where their term string went wrong.
/// </summary>
internal sealed class TermParseException : FormatException
{
    /// <summary>The full term string that failed to parse.</summary>
    public string Input { get; }

    /// <summary>The 0-based character position within <see cref="Input"/> where parsing failed.</summary>
    public int Position { get; }

    public TermParseException(string input, int position, string expected)
        : base($"Cannot parse term '{input}' at position {position}: expected {expected}.")
    {
        Input = input;
        Position = position;
    }
}
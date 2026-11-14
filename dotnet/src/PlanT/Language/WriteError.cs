namespace PlanT.Language;

/// <summary>
/// The kind of a write failure: what a document holds that the language cannot express. The
/// fixed list in <c>docs/designs/language.md</c>, "Write failures".
/// </summary>
/// <remarks>
/// Exhaustive by design, like <see cref="LoadErrorKind"/>: the list is a closed contract shared by
/// every PlanT implementation (ADR-0011).
/// </remarks>
public enum WriteErrorKind
{
    /// <summary>A functor, operator name, or goal name that is not an identifier or is a reserved word.</summary>
    UnwritableName,

    /// <summary>
    /// A variable whose name is not an identifier or is a reserved word, or that carries a
    /// standardize-apart generation.
    /// </summary>
    UnwritableVariable,

    /// <summary>An operator whose cost is computed by the host.</summary>
    UnwritableCost,

    /// <summary>
    /// A string constant that is blank: empty, or only code points on the fixed list of
    /// <c>docs/designs/language.md</c>, "Strings" (the 25 Unicode White_Space code points).
    /// <see cref="Terms.StringConstant"/> accepts such a value, but quoted it would load as a
    /// <c>blankString</c>, so it has no written form.
    /// </summary>
    UnwritableString,
}

/// <summary>The contract name of each <see cref="WriteErrorKind"/>.</summary>
public static class WriteErrorKindExtensions
{
    /// <summary>
    /// The kind's name exactly as <c>docs/designs/language.md</c> writes it
    /// (<c>unwritableName</c>, <c>unwritableVariable</c>, <c>unwritableCost</c>,
    /// <c>unwritableString</c>).
    /// </summary>
    /// <param name="kind">The kind to name.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a defined kind.</exception>
    public static string Name(this WriteErrorKind kind) => kind switch
    {
        WriteErrorKind.UnwritableName => "unwritableName",
        WriteErrorKind.UnwritableVariable => "unwritableVariable",
        WriteErrorKind.UnwritableCost => "unwritableCost",
        WriteErrorKind.UnwritableString => "unwritableString",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a defined write error kind."),
    };
}

/// <summary>
/// The failure side of <see cref="DocumentWriter.Write"/>: the first thing, in writing order, that
/// the language cannot express.
/// </summary>
/// <remarks>Created only by <see cref="DocumentWriter.Write"/>. The message wording is not part of the contract.</remarks>
public sealed record WriteError
{
    internal WriteError(WriteErrorKind kind, string message)
    {
        Kind = kind;
        Message = message;
    }

    /// <summary>The failure's kind.</summary>
    public WriteErrorKind Kind { get; }

    /// <summary>A human-readable description naming the unwritable item. Its wording is not part of the contract.</summary>
    public string Message { get; }

    /// <summary>Renders <c>kind: message</c>.</summary>
    public override string ToString() => $"{Kind.Name()}: {Message}";
}
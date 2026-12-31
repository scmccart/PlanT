using System.Collections;
using System.Collections.Immutable;
using System.Linq;

namespace Planter.Language;

/// <summary>
/// One load error: its <see cref="Kind"/>, its <see cref="Position"/>, and a human-readable
/// <see cref="Message"/>.
/// </summary>
/// <remarks>
/// The kind and the position are the contract every Planter implementation shares; the message
/// wording is not, and may change. Created only by <see cref="DocumentLoader.Load"/>.
/// </remarks>
public sealed record LoadError
{
    internal LoadError(LoadErrorKind kind, Position position, string message)
    {
        Kind = kind;
        Position = position;
        Message = message;
    }

    /// <summary>The error's kind, from the fixed list in <c>docs/designs/language.md</c>.</summary>
    public LoadErrorKind Kind { get; }

    /// <summary>Where the error is positioned; each kind's rule is in <c>docs/designs/language.md</c>.</summary>
    public Position Position { get; }

    /// <summary>The 1-based line of <see cref="Position"/>.</summary>
    public int Line => Position.Line;

    /// <summary>The 1-based column of <see cref="Position"/>, counted in code points.</summary>
    public int Column => Position.Column;

    /// <summary>A human-readable description. Its wording is not part of the contract.</summary>
    public string Message { get; }

    /// <summary>Renders <c>kind at line:column: message</c>, for example <c>nonGroundFact at 1:8: ...</c>.</summary>
    public override string ToString() => $"{Kind.Name()} at {Position}: {Message}";
}

/// <summary>
/// The failure side of <see cref="DocumentLoader.Load"/>: every error one load reported, all from
/// one <see cref="Phase"/>.
/// </summary>
/// <remarks>
/// Always non-empty. A syntax failure holds exactly one error, the first one in the text. A
/// semantic failure holds every semantic error, sorted by line, then column, then kind name
/// (<see cref="LoadErrorKindExtensions.Name(LoadErrorKind)"/>, ordinal), with exact duplicates
/// (the same kind at the same position) removed. Two failures are equal when their phases are
/// equal and their errors are equal in order.
/// </remarks>
public sealed class LoadErrors : IReadOnlyList<LoadError>, IEquatable<LoadErrors>
{
    private readonly ImmutableArray<LoadError> _errors;

    private LoadErrors(LoadPhase phase, ImmutableArray<LoadError> errors)
    {
        Phase = phase;
        _errors = errors;
    }

    /// <summary>A syntax failure: the single first error.</summary>
    internal static LoadErrors Syntax(LoadError error) => new(LoadPhase.Syntax, [error]);

    /// <summary>A semantic failure. The caller passes a non-empty, sorted, de-duplicated list.</summary>
    internal static LoadErrors Semantic(ImmutableArray<LoadError> errors) => new(LoadPhase.Semantic, errors);

    /// <summary>The phase that failed.</summary>
    public LoadPhase Phase { get; }

    /// <summary>The number of errors: exactly one for a syntax failure, one or more for a semantic one.</summary>
    public int Count => _errors.Length;

    /// <summary>The error at <paramref name="index"/>, in reporting order.</summary>
    public LoadError this[int index] => _errors[index];

    /// <inheritdoc/>
    public IEnumerator<LoadError> GetEnumerator() => ((IEnumerable<LoadError>)_errors).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Structural equality: the same phase and the same errors, in order.</summary>
    public bool Equals(LoadErrors? other) =>
        other is not null && Phase == other.Phase && _errors.SequenceEqual(other._errors);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as LoadErrors);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Phase);
        foreach (var error in _errors)
        {
            hash.Add(error);
        }

        return hash.ToHashCode();
    }

    /// <summary>Renders the phase and every error, for example <c>syntax error: nonGroundFact at 1:8: ...</c>.</summary>
    public override string ToString()
    {
        var phase = Phase == LoadPhase.Syntax ? "syntax" : "semantic";
        var noun = _errors.Length == 1 ? "error" : "errors";
        return $"{phase} {noun}: {string.Join("; ", _errors)}";
    }
}
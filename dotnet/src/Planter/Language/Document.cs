using System.Collections.Immutable;
using System.Linq;

using Planter.Operators;
using Planter.States;

namespace Planter.Language;

/// <summary>Which part of the goal-naming rule a list of goals breaks.</summary>
public enum DocumentErrorKind
{
    /// <summary>A goal is anonymous, and the document holds two or more goals.</summary>
    UnnamedGoal,

    /// <summary>A goal repeats the name of an earlier goal.</summary>
    DuplicateGoalName,
}

/// <summary>
/// Why <see cref="Document.Create"/> rejected a list of goals: the goal-naming rule says that with
/// two or more goals, every goal is named and the names are distinct.
/// </summary>
/// <remarks>Created only by <see cref="Document.Create"/>. The message wording is not part of any contract.</remarks>
public sealed record DocumentError
{
    internal DocumentError(DocumentErrorKind kind, int goalIndex, string message)
    {
        Kind = kind;
        GoalIndex = goalIndex;
        Message = message;
    }

    /// <summary>Which part of the rule the goal breaks.</summary>
    public DocumentErrorKind Kind { get; }

    /// <summary>The offending goal's 0-based index in the document's goal list.</summary>
    public int GoalIndex { get; }

    /// <summary>A human-readable description.</summary>
    public string Message { get; }

    /// <summary>Renders the message.</summary>
    public override string ToString() => Message;
}

/// <summary>
/// A planning domain and problem: the initial <see cref="State"/>, the operator
/// <see cref="Schemas"/>, and the <see cref="Goals"/>. The value a Planter language text loads to
/// (<see cref="DocumentLoader.Load"/>) and the writer writes from (<see cref="DocumentWriter.Write"/>).
/// </summary>
/// <remarks>
/// <para>
/// An immutable value with structural equality: two documents are equal when their states are
/// equal, their limits are pairwise equal in order, their operator schemas are pairwise equal in
/// order <b>with equal costs</b>, and their goals are pairwise equal in order with equal names. <see cref="OperatorSchema"/>'s own equality
/// ignores the cost, so the document compares costs itself: two static costs are equal when their
/// values are equal (so a cost of <c>-0</c> equals a cost of <c>0</c>), and a host-computed cost is
/// equal only to a <see cref="ComputedCost"/> wrapping an equal delegate.
/// </para>
/// <para>
/// Construction enforces the goal-naming rule, so a document that breaks it cannot exist and the
/// writer never re-checks it. A document comes from <see cref="DocumentLoader.Load"/> or from
/// <see cref="Create"/>; either way <see cref="DocumentWriter.Write"/> accepts it.
/// </para>
/// </remarks>
public sealed class Document : IEquatable<Document>
{
    internal Document(State state, SchemaSet schemas, ImmutableArray<NamedGoal> goals)
    {
        State = state;
        Schemas = schemas;
        Goals = goals;
    }

    /// <summary>The initial state: the text's facts.</summary>
    public State State { get; }

    /// <summary>The validated operator schemas and limits, each in clause order.</summary>
    public SchemaSet Schemas { get; }

    /// <summary>The goals, in clause order.</summary>
    public ImmutableArray<NamedGoal> Goals { get; }

    /// <summary>
    /// Builds a document from its initial state, its schema set, and its goals in order, enforcing
    /// the goal-naming rule.
    /// </summary>
    /// <param name="state">The initial state.</param>
    /// <param name="schemas">The validated operator schemas.</param>
    /// <param name="goals">The goals, in order.</param>
    /// <returns>
    /// The document, or the first goal-naming violation in goal order when there are two or more
    /// goals and one is anonymous or repeats an earlier goal's name.
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>, or <paramref name="goals"/> holds <see langword="null"/>.</exception>
    public static Result<Document, DocumentError> Create(State state, SchemaSet schemas, IEnumerable<NamedGoal> goals)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(schemas);
        ArgumentNullException.ThrowIfNull(goals);

        var goalArray = goals.ToImmutableArray();
        if (goalArray.Any(static goal => goal is null))
        {
            throw new ArgumentNullException(nameof(goals), "Document goals must not contain null.");
        }

        var violations = GoalNamingViolations(goalArray.Select(static goal => goal.Name).ToList());
        return violations.Count > 0
            ? Result.Failure<Document, DocumentError>(violations[0])
            : Result.Success<Document, DocumentError>(new Document(state, schemas, goalArray));
    }

    /// <summary>
    /// Every goal-naming violation in <paramref name="names"/> (each goal's name, in document
    /// order), in that order. One list serves both <see cref="Create"/> and the loader's semantic
    /// phase, so the two can never disagree about the rule.
    /// </summary>
    internal static List<DocumentError> GoalNamingViolations(IReadOnlyList<string?> names)
    {
        var violations = new List<DocumentError>();
        if (names.Count < 2)
        {
            return violations;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < names.Count; index++)
        {
            var name = names[index];
            if (name is null)
            {
                violations.Add(new DocumentError(
                    DocumentErrorKind.UnnamedGoal,
                    index,
                    $"Goal {index} is unnamed, but a document with two or more goals must name every goal."));
            }
            else if (!seen.Add(name))
            {
                violations.Add(new DocumentError(
                    DocumentErrorKind.DuplicateGoalName,
                    index,
                    $"Goal {index} repeats the name '{name}' of an earlier goal; goal names must be distinct."));
            }
        }

        return violations;
    }

    /// <summary>
    /// Structural equality: equal states, pairwise-equal limits, pairwise-equal operator schemas with equal costs, and
    /// pairwise-equal goals with equal names. See the type remarks.
    /// </summary>
    public bool Equals(Document? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (!State.Equals(other.State)
            || !Schemas.Limits.SequenceEqual(other.Schemas.Limits)
            || Schemas.Schemas.Count != other.Schemas.Schemas.Count)
        {
            return false;
        }

        for (var index = 0; index < Schemas.Schemas.Count; index++)
        {
            var mine = Schemas.Schemas[index];
            var theirs = other.Schemas.Schemas[index];
            if (!mine.Equals(theirs) || !mine.Cost.Equals(theirs.Cost))
            {
                return false;
            }
        }

        return Goals.SequenceEqual(other.Goals);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as Document);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(State);
        foreach (var limit in Schemas.Limits)
        {
            hash.Add(limit);
        }

        foreach (var schema in Schemas.Schemas)
        {
            hash.Add(schema);
        }

        foreach (var goal in Goals)
        {
            hash.Add(goal);
        }

        return hash.ToHashCode();
    }

    /// <summary>Equivalent to <see cref="Equals(Document?)"/>, with <see langword="null"/> equal only to <see langword="null"/>.</summary>
    public static bool operator ==(Document? left, Document? right) => left is null ? right is null : left.Equals(right);

    /// <summary>The negation of <see cref="operator ==(Document?, Document?)"/>.</summary>
    public static bool operator !=(Document? left, Document? right) => !(left == right);
}
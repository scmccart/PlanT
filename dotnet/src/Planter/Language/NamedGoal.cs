using Planter.Goals;

namespace Planter.Language;

/// <summary>
/// A goal with an optional name, as a <see cref="Document"/> lists it: <c>warm ?- hasFirewood.</c>
/// is the goal <c>hasFirewood</c> named <c>warm</c>, and <c>?- hasFirewood.</c> the same goal
/// unnamed.
/// </summary>
/// <remarks>
/// Structural equality: the same <see cref="Name"/> (or both anonymous) and equal goals. Whether a
/// name can be written is the writer's concern (<see cref="WriteErrorKind.UnwritableName"/>); a
/// name only has to be non-blank to exist.
/// </remarks>
public sealed record NamedGoal
{
    private NamedGoal(string? name, Goal goal)
    {
        Name = name;
        Goal = goal;
    }

    /// <summary>The goal's name, or <see langword="null"/> for an anonymous goal.</summary>
    public string? Name { get; }

    /// <summary>The goal itself.</summary>
    public Goal Goal { get; }

    /// <summary>An unnamed goal. A document may hold one only when it holds no other goal.</summary>
    /// <param name="goal">The goal.</param>
    /// <exception cref="ArgumentNullException"><paramref name="goal"/> is <see langword="null"/>.</exception>
    public static NamedGoal Anonymous(Goal goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return new NamedGoal(null, goal);
    }

    /// <summary>A goal named <paramref name="name"/>.</summary>
    /// <param name="name">The goal's name; must not be empty or whitespace.</param>
    /// <param name="goal">The goal.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="goal"/> is <see langword="null"/>.</exception>
    public static NamedGoal Named(string name, Goal goal)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException($"Goal name must not be empty or whitespace; got '{name}'.", nameof(name));
        }

        ArgumentNullException.ThrowIfNull(goal);
        return new NamedGoal(name, goal);
    }

    /// <summary>Renders the goal as a plain-text summary, for example <c>warm ?- hasFirewood</c>.</summary>
    public override string ToString()
    {
        var conditions = string.Join(", ", Goal.Conditions);
        return Name is null ? $"?- {conditions}" : $"{Name} ?- {conditions}";
    }
}
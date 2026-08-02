namespace PlanT.Terms;

/// <summary>
/// A placeholder (<c>?tree</c>). Identity is <c>(Name, Generation)</c>: the public constructor
/// always produces generation 0 (host-created); only <c>Renaming</c> (Epic 01 Task 6) can mint
/// higher generations via the internal constructor, making a collision between a user variable
/// and a generated one unrepresentable.
/// </summary>
public sealed record Variable : Term
{
    /// <summary>The variable's user-facing name (<c>tree</c> in <c>?tree</c>), without the leading <c>?</c>.</summary>
    public string Name { get; }

    /// <summary>0 for a host-created variable; a positive, process-wide unique value for a fresh copy minted by <c>Renaming</c>.</summary>
    public int Generation { get; }

    /// <summary>Constructs a host-created variable (<see cref="Generation"/> 0).</summary>
    /// <param name="name">The variable's name; must not be empty or whitespace.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace.</exception>
    public Variable(string name)
        : this(name, generation: 0)
    {
    }

    internal Variable(string name, int generation)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException(
                $"Variable name must not be empty or whitespace; got '{name}'.", nameof(name));
        }

        Name = name;
        Generation = generation;
    }

    /// <summary>Renders reference notation: <c>?tree</c>, or <c>?tree#5</c> for a fresh (non-zero generation) copy.</summary>
    public override string ToString() => Generation == 0 ? $"?{Name}" : $"?{Name}#{Generation}";
}
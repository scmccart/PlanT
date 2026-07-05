namespace PlanT.Terms;

/// <summary>
/// A placeholder (<c>?tree</c>). Identity is <c>(Name, Generation)</c>: the public constructor
/// always produces generation 0 (host-created); only <c>Renaming</c> (Epic 01 Task 6) can mint
/// higher generations via the internal constructor, making a collision between a user variable
/// and a generated one unrepresentable.
/// </summary>
public sealed record Variable : Term
{
    public string Name { get; }

    public int Generation { get; }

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

    public override string ToString() => Generation == 0 ? $"?{Name}" : $"?{Name}#{Generation}";
}
namespace Planter.Terms;

/// <summary>
/// A placeholder (<c>?tree</c>). Identity is <c>(Name, Generation)</c>: the public constructor
/// always produces generation 0 (host-created); only <c>Renaming</c> can mint
/// higher generations via the internal constructor, making a collision between a user variable
/// and a generated one unrepresentable.
/// </summary>
public sealed record Variable : Term
{
    /// <summary>
    /// The variable's user-facing name (<c>tree</c> in <c>?tree</c>). Never blank, and never begins
    /// with <c>?</c>: the <c>?</c> is notation added when the variable is rendered.
    /// </summary>
    public string Name { get; }

    /// <summary>0 for a host-created variable; a positive, process-wide unique value for a fresh copy minted by <c>Renaming</c>.</summary>
    public int Generation { get; }

    /// <summary>Constructs a host-created variable (<see cref="Generation"/> 0).</summary>
    /// <param name="name">
    /// The variable's name, without the <c>?</c> it renders with (<c>tree</c>, not <c>?tree</c>);
    /// must not be empty or whitespace only, and must not begin with <c>?</c>. A <c>?</c> later in
    /// the name is allowed.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty or whitespace only, or begins with <c>?</c>.
    /// </exception>
    public Variable(string name)
        : this(Validated(name), generation: 0)
    {
    }

    /// <summary>
    /// Constructs a variable of any generation, unchecked: <c>Renaming</c> calls it only with the
    /// name of an existing variable, which already passed the public constructor's rules.
    /// </summary>
    internal Variable(string name, int generation)
    {
        Name = name;
        Generation = generation;
    }

    /// <summary>Renders reference notation: <c>?tree</c>, or <c>?tree#5</c> for a fresh (non-zero generation) copy.</summary>
    public override string ToString() => Generation == 0 ? $"?{Name}" : $"?{Name}#{Generation}";

    private static string Validated(string name)
    {
        if (Symbols.IsBlank(name))
        {
            throw new ArgumentException(
                $"Variable name must not be empty or whitespace only; got '{name}'.", nameof(name));
        }

        if (name[0] == '?')
        {
            throw new ArgumentException(
                $"Variable name must not begin with a leading '?'; got '{name}'. The '?' is notation added when a variable is rendered, never part of its name.",
                nameof(name));
        }

        return name;
    }
}
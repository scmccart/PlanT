namespace Planter.Terms;

/// <summary>
/// The argument vocabulary for facts: exactly a <see cref="Constant"/> or a <see cref="Variable"/>.
/// Closed via a private-protected constructor so the hierarchy cannot be extended outside this assembly.
/// </summary>
public abstract record Term
{
    private protected Term()
    {
    }
}
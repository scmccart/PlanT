using System.Globalization;

namespace Planter.Operators;

/// <summary>
/// A validated action cost: finite and non-negative by construction. An invalid cost cannot
/// exist as a value — the constructor and the implicit <see cref="double"/> conversion apply the
/// same rule, so a bad static cost fails at schema definition and a host cost function that
/// computes a negative amount throws inside its own body, at the earliest detectable point.
/// </summary>
public readonly record struct Cost
{
    /// <summary>The cost amount. Always finite and non-negative.</summary>
    public double Value { get; }

    /// <summary>Constructs a validated cost.</summary>
    /// <param name="value">The cost amount; must be finite and non-negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is negative, infinite, or NaN.</exception>
    public Cost(double value)
    {
        Value = double.IsFinite(value) && value >= 0
            ? value
            : throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                $"Cost value must be finite and non-negative; got '{value.ToString(CultureInfo.InvariantCulture)}'.");
    }

    /// <summary>Validating conversion from <see cref="double"/> — same rule as the constructor, so <c>cost: 4</c> just works.</summary>
    public static implicit operator Cost(double value) => new(value);
}
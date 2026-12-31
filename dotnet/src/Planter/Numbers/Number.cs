using System.Diagnostics;

using Planter.Terms;

namespace Planter.Numbers;

/// <summary>
/// A number: an integer or a double constant. It carries the one arithmetic that the search,
/// simulation and validation share (<c>docs/designs/planner.md</c>, "Numbers"; ADR-0021).
/// </summary>
/// <remarks>
/// Arithmetic is total: it gives a number or nothing, and never throws. An integer result outside 64
/// signed bits and a double result that is not finite are nothing. Equality is that of the constants,
/// so <c>4</c> and <c>4.0</c> are different numbers, although a <see cref="Comparison"/> finds
/// neither greater than the other.
/// </remarks>
public sealed record Number
{
    // 2^63, which is one more than the largest integer.
    private const double TwoTo63 = 9_223_372_036_854_775_808.0;

    private Number(Constant constant)
    {
        Constant = constant;
    }

    /// <summary>This number as a constant: a <see cref="LongConstant"/> or a <see cref="DoubleConstant"/>.</summary>
    public Constant Constant { get; }

    /// <summary>The integer <paramref name="value"/>.</summary>
    public static Number Of(long value) => new(new LongConstant(value));

    /// <summary>The finite double <paramref name="value"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> is NaN or infinite.</exception>
    public static Number Of(double value) => new(new DoubleConstant(value));

    /// <summary>The number <paramref name="constant"/> is, or <see langword="null"/> when it is a string or a boolean.</summary>
    public static Number? From(Constant constant)
    {
        ArgumentNullException.ThrowIfNull(constant);

        return constant is LongConstant or DoubleConstant ? new Number(constant) : null;
    }

    /// <summary>The integer <paramref name="value"/>.</summary>
    public static implicit operator Number(long value) => Of(value);

    /// <summary>The number as its constant renders.</summary>
    public override string ToString() => Constant.ToString()!;

    // this + other, or this − other. Two integers give an integer, anything else a double.
    internal Number? Combine(Sign sign, Number other)
    {
        if (Constant is LongConstant a && other.Constant is LongConstant b)
        {
            var exact = sign == Sign.Plus ? (Int128)a.Value + b.Value : (Int128)a.Value - b.Value;
            return exact < long.MinValue || exact > long.MaxValue ? null : Of((long)exact);
        }

        var left = NearestDouble();
        var right = other.NearestDouble();
        var result = sign == Sign.Plus ? left + right : left - right;
        if (!double.IsFinite(result))
        {
            return null;
        }

        // Negative zero is zero.
        return Of(result == 0 ? 0.0 : result);
    }

    // By exact value, also between an integer and a double.
    internal int CompareTo(Number other) => (Constant, other.Constant) switch
    {
        (LongConstant a, LongConstant b) => a.Value.CompareTo(b.Value),
        (LongConstant a, DoubleConstant b) => CompareMixed(a.Value, b.Value),
        (DoubleConstant a, LongConstant b) => -CompareMixed(b.Value, a.Value),
        _ => NearestDouble().CompareTo(other.NearestDouble()),
    };

    // An integer converts to the nearest double, ties to even.
    private double NearestDouble() => Constant switch
    {
        LongConstant integer => integer.Value,
        DoubleConstant real => real.Value,
        _ => throw new UnreachableException("A number holds a number."),
    };

    // Converting the integer would lose its last digits, so the double's whole part is converted
    // instead, which is exact once it is known to be in range.
    private static int CompareMixed(long integer, double real)
    {
        if (real >= TwoTo63)
        {
            return -1;
        }

        if (real < -TwoTo63)
        {
            return 1;
        }

        var whole = Math.Truncate(real);
        var byWhole = integer.CompareTo((long)whole);
        return byWhole != 0 ? byWhole : whole.CompareTo(real);
    }
}
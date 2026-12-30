using System.Globalization;

namespace Planter.Terms;

/// <summary>
/// A specific object or value (<c>oak3</c>, <c>42</c>, <c>4.5</c>, <c>true</c>). A closed
/// discriminated union: exactly <see cref="StringConstant"/>, <see cref="LongConstant"/>,
/// <see cref="DoubleConstant"/>, or <see cref="BoolConstant"/>.
/// </summary>
public abstract record Constant : Term
{
    private protected Constant()
    {
    }

    /// <summary>Terse authoring sugar over <see cref="StringConstant"/>'s constructor.</summary>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty or whitespace only.</exception>
    public static StringConstant Of(string value) => new(value);

    /// <summary>Terse authoring sugar over <see cref="LongConstant"/>'s constructor.</summary>
    public static LongConstant Of(long value) => new(value);

    /// <summary>Terse authoring sugar over <see cref="DoubleConstant"/>'s constructor.</summary>
    public static DoubleConstant Of(double value) => new(value);

    /// <summary>Terse authoring sugar over <see cref="BoolConstant"/>'s constructor.</summary>
    public static BoolConstant Of(bool value) => new(value);
}

/// <summary>
/// A string-valued constant. <see cref="Value"/> is never blank: never empty, and never only
/// whitespace (the 25 Unicode White_Space code points <c>docs/designs/planner.md</c>, "Symbols",
/// lists). A value that passes is kept exactly as given, never trimmed.
/// </summary>
/// <param name="Value">The string payload; must not be empty or whitespace only.</param>
/// <exception cref="ArgumentException"><paramref name="Value"/> is empty or whitespace only.</exception>
public sealed record StringConstant(string Value) : Constant
{
    /// <summary>The string payload, exactly as given. Validated non-blank at construction.</summary>
    public string Value { get; } = !Symbols.IsBlank(Value)
        ? Value
        : throw new ArgumentException(
            $"String constant value must not be empty or whitespace only; got '{Value}'.", nameof(Value));

    /// <summary>Renders the raw string payload.</summary>
    public override string ToString() => Value;
}

/// <summary>An integer-valued constant.</summary>
/// <param name="Value">The integer payload.</param>
public sealed record LongConstant(long Value) : Constant
{
    /// <summary>Renders the integer payload using the invariant culture.</summary>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A floating-point constant. <see cref="Value"/> must be finite (NaN/±∞ rejected).</summary>
/// <param name="Value">The floating-point payload; must be finite.</param>
public sealed record DoubleConstant(double Value) : Constant
{
    /// <summary>The floating-point payload. Validated finite at construction.</summary>
    public double Value { get; } = double.IsFinite(Value)
        ? Value
        : throw new ArgumentException(
            $"Constant payload must be finite; got double '{Value.ToString(CultureInfo.InvariantCulture)}'.",
            nameof(Value));

    /// <summary>Renders the floating-point payload using the invariant culture.</summary>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A boolean-valued constant.</summary>
/// <param name="Value">The boolean payload.</param>
public sealed record BoolConstant(bool Value) : Constant
{
    /// <summary>Renders <c>true</c> or <c>false</c>.</summary>
    public override string ToString() => Value ? "true" : "false";
}
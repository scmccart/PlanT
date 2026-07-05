using System.Globalization;

namespace PlanT.Terms;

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
    public static StringConstant Of(string value) => new(value);

    /// <summary>Terse authoring sugar over <see cref="LongConstant"/>'s constructor.</summary>
    public static LongConstant Of(long value) => new(value);

    /// <summary>Terse authoring sugar over <see cref="DoubleConstant"/>'s constructor.</summary>
    public static DoubleConstant Of(double value) => new(value);

    /// <summary>Terse authoring sugar over <see cref="BoolConstant"/>'s constructor.</summary>
    public static BoolConstant Of(bool value) => new(value);
}

/// <summary>A string-valued constant. <see cref="Value"/> must be non-empty.</summary>
public sealed record StringConstant(string Value) : Constant
{
    public string Value { get; } = !string.IsNullOrEmpty(Value)
        ? Value
        : throw new ArgumentException(
            $"String constant value must not be empty; got '{Value}'.", nameof(Value));

    public override string ToString() => Value;
}

/// <summary>An integer-valued constant.</summary>
public sealed record LongConstant(long Value) : Constant
{
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A floating-point constant. <see cref="Value"/> must be finite (NaN/±∞ rejected).</summary>
public sealed record DoubleConstant(double Value) : Constant
{
    public double Value { get; } = double.IsFinite(Value)
        ? Value
        : throw new ArgumentException(
            $"Constant payload must be finite; got double '{Value.ToString(CultureInfo.InvariantCulture)}'.",
            nameof(Value));

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A boolean-valued constant.</summary>
public sealed record BoolConstant(bool Value) : Constant
{
    public override string ToString() => Value ? "true" : "false";
}
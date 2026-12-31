using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;

using Planter.Terms;

namespace Planter.Operators;

/// <summary>
/// A statement that few facts of some shape can hold together, such as "a unit is in one place".
/// It says that in every state the operators can reach from the start facts, for each value of the
/// <see cref="Key"/>, at most <see cref="Count"/> distinct facts match the
/// <see cref="Patterns"/>. With no key, all matching facts count together.
/// </summary>
/// <remarks>
/// <b>The planner believes a limit and never checks it against the operators.</b> A true one lets it
/// answer an impossible goal at once, and drop work under the backward strategy. A false one can hide
/// a plan, though it can never make the planner return a plan that does not validate.
/// <para/>
/// This is authoring data, and construction judges nothing:
/// <see cref="SchemaSet.Create(IEnumerable{OperatorSchema}, IEnumerable{Limit})"/> checks it, so that
/// a malformed limit is reported together with every other finding of the model.
/// <para/>
/// Two limits are equal when their counts are, their keys hold the same variables, and their
/// patterns are pairwise equal in order.
/// </remarks>
public sealed record Limit
{
    /// <summary>The largest count a limit can have.</summary>
    public const int MaxCount = int.MaxValue;

    /// <summary>States that at most <paramref name="count"/> facts match <paramref name="patterns"/> for each value of the variables in <paramref name="key"/>.</summary>
    /// <param name="count">How many facts can hold together. A count below 1 is rejected at registration.</param>
    /// <param name="key">The variables whose values are counted apart. It is a set: its order and any repeats are not kept.</param>
    /// <param name="patterns">The facts that count.</param>
    public Limit(int count, IEnumerable<Variable> key, IEnumerable<Fact> patterns)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(patterns);

        Count = count;
        Patterns = patterns.ToImmutableArray();

        // By first use in the first pattern, which every key variable of a valid limit is in. The
        // name orders the others, so that equality does not depend on the order they were given in.
        // The names compare as UTF-8 bytes, which is code point order, as in the other ports.
        var first = Patterns.IsEmpty ? ImmutableArray<Term>.Empty : Patterns[0].Arguments;
        Key = key
            .Distinct()
            .OrderBy(variable => first.IndexOf(variable) is var at && at >= 0 ? at : int.MaxValue)
            .ThenBy(
                static variable => Encoding.UTF8.GetBytes(variable.Name),
                Comparer<byte[]>.Create(static (a, b) => a.AsSpan().SequenceCompareTo(b)))
            .ThenBy(static variable => variable.Generation)
            .ToImmutableArray();
    }

    /// <summary>How many facts can hold together.</summary>
    public int Count { get; }

    /// <summary>The variables whose values are counted apart, each once, in the order the first pattern uses them.</summary>
    public ImmutableArray<Variable> Key { get; }

    /// <summary>The facts that count.</summary>
    public ImmutableArray<Fact> Patterns { get; }

    /// <summary>Structural equality across every field.</summary>
    // ImmutableArray<T>'s default equality is not element-wise (see Fact.Equals).
    public bool Equals(Limit? other) =>
        other is not null
        && Count == other.Count
        && Key.SequenceEqual(other.Key)
        && Patterns.SequenceEqual(other.Patterns);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Count);
        foreach (var variable in Key)
        {
            hash.Add(variable);
        }

        foreach (var pattern in Patterns)
        {
            hash.Add(pattern);
        }

        return hash.ToHashCode();
    }

    /// <summary>
    /// The clause of the Planter language that states the limit, without its period:
    /// <c>limit 1 per ?item in(?item, ?room), holding(?item)</c>. Like every display form, it does
    /// not quote strings.
    /// </summary>
    public override string ToString()
    {
        var text = new StringBuilder("limit ").Append(Count.ToString(CultureInfo.InvariantCulture));
        if (!Key.IsEmpty)
        {
            text.Append(" per ").AppendJoin(", ", Key);
        }

        if (!Patterns.IsEmpty)
        {
            text.Append(' ').AppendJoin(", ", Patterns);
        }

        return text.ToString();
    }
}
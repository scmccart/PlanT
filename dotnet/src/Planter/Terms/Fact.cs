using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace Planter.Terms;

/// <summary>
/// A functor applied to argument <see cref="Term"/>s (<c>mature(?tree)</c>, <c>at(agent, camp)</c>,
/// or the zero-argument <c>axeAvailable</c>). Not itself a <see cref="Term"/>, so a fact can never
/// appear as another fact's argument — nested compounds are a compile-time impossibility.
/// </summary>
/// <remarks>
/// A plain class, not a record: a record hierarchy's strongly-typed <c>Equals(Fact?)</c> bridge is
/// compiler-synthesized fresh on every derived record and cannot be replaced or suppressed (see
/// CS0111 on any attempt to declare it in <see cref="GroundFact"/>) — it requires <c>other</c> to
/// actually be that derived type before delegating further, which makes cross-hierarchy equality
/// unavoidably direction-dependent (`fact.Equals(ground)` true, `ground.Equals(fact)` false).
/// Equality here must be symmetric — Task 5's unifier post-condition compares applied terms across
/// both a <see cref="GroundFact"/> and an equivalent plain, ground <see cref="Fact"/> — so equality
/// is hand-written entirely on <see cref="Fact"/>, non-virtually, and <see cref="GroundFact"/> adds
/// no equality members of its own; it inherits Fact's verbatim, which is what keeps every direction
/// consistent.
/// </remarks>
public class Fact : IEquatable<Fact>
{
    /// <summary>
    /// The predicate name (<c>mature</c> in <c>mature(?tree)</c>). Never empty or whitespace only
    /// (the 25 Unicode White_Space code points <c>docs/designs/planner.md</c>, "Symbols", lists).
    /// </summary>
    public string Functor { get; }

    /// <summary>The fact's arguments; an empty array is a propositional (zero-argument) fact.</summary>
    public ImmutableArray<Term> Arguments { get; }

    /// <summary>True when every argument is a <see cref="Constant"/> (no <see cref="Variable"/>s).</summary>
    public bool IsGround { get; }

    /// <summary>Constructs a fact from a functor and zero or more arguments.</summary>
    /// <param name="functor">The predicate name; must not be empty or whitespace only.</param>
    /// <param name="arguments">The fact's arguments, in order; empty for a propositional fact.</param>
    /// <exception cref="ArgumentException"><paramref name="functor"/> is empty or whitespace only.</exception>
    public Fact(string functor, params Term[] arguments)
    {
        if (Symbols.IsBlank(functor))
        {
            throw new ArgumentException(
                $"Fact functor must not be empty or whitespace only; got '{functor}'.", nameof(functor));
        }

        Functor = functor;
        Arguments = arguments.ToImmutableArray();
        IsGround = Arguments.All(static argument => argument is Constant);
    }

    /// <summary>Parse-don't-validate conversion: succeeds exactly when <see cref="IsGround"/>.</summary>
    public bool TryGround([NotNullWhen(true)] out GroundFact? ground)
    {
        if (this is GroundFact self)
        {
            ground = self;
            return true;
        }

        if (!IsGround)
        {
            ground = null;
            return false;
        }

        var constants = new Constant[Arguments.Length];
        for (var i = 0; i < Arguments.Length; i++)
        {
            constants[i] = (Constant)Arguments[i];
        }

        ground = new GroundFact(Functor, constants);
        return true;
    }

    // ImmutableArray<T> has reference equality by default, so arguments are compared by sequence,
    // not by array reference. No type check beyond `is Fact`: a ground Fact and its GroundFact
    // counterpart must compare equal regardless of which side is the receiver.
    /// <summary>
    /// Structural equality: same <see cref="Functor"/> and same <see cref="Arguments"/> in order.
    /// Symmetric across <see cref="Fact"/> and <see cref="GroundFact"/> — see the type remarks.
    /// </summary>
    public bool Equals(Fact? other) =>
        other is not null
        && Functor == other.Functor
        && Arguments.SequenceEqual(other.Arguments);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as Fact);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Functor);
        foreach (var argument in Arguments)
        {
            hash.Add(argument);
        }

        return hash.ToHashCode();
    }

    /// <summary>Equivalent to <see cref="Equals(Fact?)"/>, with <see langword="null"/> equal only to <see langword="null"/>.</summary>
    public static bool operator ==(Fact? left, Fact? right) => left is null ? right is null : left.Equals(right);

    /// <summary>The negation of <see cref="operator ==(Fact?, Fact?)"/>.</summary>
    public static bool operator !=(Fact? left, Fact? right) => !(left == right);

    /// <summary>Renders reference notation: <c>mature(?tree)</c>, or just the functor when propositional.</summary>
    public override string ToString() =>
        Arguments.IsEmpty ? Functor : $"{Functor}({string.Join(", ", Arguments)})";
}

/// <summary>A <see cref="Fact"/> whose arguments are all <see cref="Constant"/>s — ground by construction.</summary>
public sealed class GroundFact : Fact
{
    /// <summary>Constructs a ground fact from a functor and zero or more constant arguments.</summary>
    /// <param name="functor">The predicate name; must not be empty or whitespace only.</param>
    /// <param name="arguments">The fact's constant arguments, in order; empty for a propositional fact.</param>
    /// <exception cref="ArgumentException"><paramref name="functor"/> is empty or whitespace only.</exception>
    public GroundFact(string functor, params Constant[] arguments)
        : base(functor, arguments)
    {
    }
}
using System.Collections.Immutable;
using System.Linq;

using Planter.Terms;
using Planter.Unification;

namespace Planter.Numbers;

/// <summary>
/// One argument of a fact that an operator adds: a <see cref="TermArgument"/> or a
/// <see cref="SumArgument"/>. A term or an <see cref="Expression"/> converts to an argument.
/// </summary>
public abstract record EffectArgument
{
    private protected EffectArgument()
    {
    }

    /// <summary>The constant or variable <paramref name="term"/>.</summary>
    public static EffectArgument Of(Term term) => new TermArgument(term);

    /// <summary>
    /// The argument <paramref name="expression"/>: a <see cref="SumArgument"/> when it is a sum, and
    /// otherwise the <see cref="TermArgument"/> of its one variable or number.
    /// </summary>
    public static EffectArgument Of(Expression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        if (expression.IsSum)
        {
            return new SumArgument(expression);
        }

        return new TermArgument(expression.First is VariableOperand operand
            ? operand.Variable
            : ((NumberOperand)expression.First).Number.Constant);
    }

    /// <summary>The constant or variable <paramref name="term"/>.</summary>
    public static implicit operator EffectArgument(Term term) => Of(term);

    /// <summary>The same as <see cref="Of(Expression)"/>.</summary>
    public static implicit operator EffectArgument(Expression expression) => Of(expression);
}

/// <summary>An argument that is a constant or a variable.</summary>
public sealed record TermArgument : EffectArgument
{
    /// <summary>The argument <paramref name="term"/>.</summary>
    public TermArgument(Term term)
    {
        ArgumentNullException.ThrowIfNull(term);
        Term = term;
    }

    /// <summary>The constant or variable.</summary>
    public Term Term { get; }

    /// <summary>Renders the term.</summary>
    public override string ToString() => Term.ToString()!;
}

/// <summary>An argument that is a sum, always of two operands or more.</summary>
public sealed record SumArgument : EffectArgument
{
    internal SumArgument(Expression sum)
    {
        Sum = sum;
    }

    /// <summary>The sum.</summary>
    public Expression Sum { get; }

    /// <summary>Renders the sum.</summary>
    public override string ToString() => Sum.ToString();
}

/// <summary>
/// What an operator adds: a fact as it is written (<see cref="FactEffect"/>), or one with a computed
/// number (<see cref="ComputedFact"/>), which becomes a fact when the step is made. A fact converts to
/// an effect.
/// </summary>
public abstract record Effect
{
    private protected Effect()
    {
    }

    /// <summary>The functor.</summary>
    public abstract string Functor { get; }

    /// <summary>The number of arguments.</summary>
    public abstract int Arity { get; }

    /// <summary>The effect that adds <paramref name="fact"/> as it is written.</summary>
    public static Effect Of(Fact fact) => new FactEffect(fact);

    /// <summary>
    /// The effect <c>functor(arguments…)</c>. It is a <see cref="FactEffect"/> when no argument is a
    /// sum, and a <see cref="ComputedFact"/> otherwise.
    /// </summary>
    /// <param name="functor">The predicate name; must not be empty or whitespace only.</param>
    /// <param name="arguments">The arguments, in order.</param>
    /// <exception cref="ArgumentException"><paramref name="functor"/> is empty or whitespace only.</exception>
    public static Effect Of(string functor, params EffectArgument[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (Symbols.IsBlank(functor))
        {
            throw new ArgumentException(
                $"Effect functor must not be empty or whitespace only; got '{functor}'.", nameof(functor));
        }

        foreach (var argument in arguments)
        {
            ArgumentNullException.ThrowIfNull(argument, nameof(arguments));
        }

        return arguments.All(static argument => argument is TermArgument)
            ? new FactEffect(new Fact(functor, [.. arguments.Select(static argument => ((TermArgument)argument).Term)]))
            : new ComputedFact(functor, [.. arguments]);
    }

    /// <summary>The effect that adds <paramref name="fact"/> as it is written.</summary>
    public static implicit operator Effect(Fact fact) => Of(fact);

    // The variables that stand as arguments of their own, outside any sum, in order.
    internal IEnumerable<Variable> PlainVariables => this switch
    {
        FactEffect effect => effect.Fact.Arguments.OfType<Variable>(),
        _ => ((ComputedFact)this).Arguments
            .OfType<TermArgument>()
            .Select(static argument => argument.Term)
            .OfType<Variable>(),
    };

    // The variables of the sums, in order.
    internal IEnumerable<Variable> SumVariables => this is ComputedFact computed
        ? computed.Arguments.OfType<SumArgument>().SelectMany(static argument => argument.Sum.Variables)
        : [];

    internal Effect Renamed(Renaming renaming) => this switch
    {
        FactEffect effect => new FactEffect(renaming.Apply(effect.Fact)),
        _ => new ComputedFact(
            Functor,
            [.. ((ComputedFact)this).Arguments.Select(argument => argument switch
            {
                TermArgument term => EffectArgument.Of(renaming.Apply(term.Term)),
                _ => new SumArgument(((SumArgument)argument).Sum.Renamed(renaming)),
            })]),
    };
}

/// <summary>An effect without a sum: a fact, perhaps with variables.</summary>
public sealed record FactEffect : Effect
{
    /// <summary>The effect that adds <paramref name="fact"/>.</summary>
    public FactEffect(Fact fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        Fact = fact;
    }

    /// <summary>The fact.</summary>
    public Fact Fact { get; }

    /// <inheritdoc/>
    public override string Functor => Fact.Functor;

    /// <inheritdoc/>
    public override int Arity => Fact.Arguments.Length;

    /// <summary>Renders the fact.</summary>
    public override string ToString() => Fact.ToString();
}

/// <summary>A fact with at least one sum among its arguments. Built with <see cref="Effect.Of(string, EffectArgument[])"/>.</summary>
public sealed record ComputedFact : Effect
{
    internal ComputedFact(string functor, ImmutableArray<EffectArgument> arguments)
    {
        Functor = functor;
        Arguments = arguments;
    }

    /// <inheritdoc/>
    public override string Functor { get; }

    /// <summary>The arguments, in order.</summary>
    public ImmutableArray<EffectArgument> Arguments { get; }

    /// <inheritdoc/>
    public override int Arity => Arguments.Length;

    /// <summary>Structural equality: the same functor and arguments, as written.</summary>
    public bool Equals(ComputedFact? other) =>
        other is not null && Functor == other.Functor && Arguments.SequenceEqual(other.Arguments);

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

    /// <summary>Renders the fact: <c>hp(?e, ?h - 3)</c>.</summary>
    public override string ToString() => $"{Functor}({string.Join(", ", Arguments)})";
}
using System;
using System.Collections;
using System.Collections.Generic;

namespace PlanT;

/// <summary>
/// Generic pattern that supports variables for any state-based entity by deferring concrete fact construction until bindings are applied.
/// </summary>
/// <typeparam name="TState">The enumeration that represents the available state dimensions.</typeparam>
/// <typeparam name="TFact">The fact type that the pattern ultimately materializes.</typeparam>
public class Pattern<TState, TFact> : IPattern
    where TState : struct, Enum
    where TFact : IStructuralEquatable
{
    private readonly TState _state;
    private readonly object _entityId; // Can be string or Variable<string>
    private readonly Func<TState, string, TFact> _factConstructor;

    /// <summary>
    /// Initializes a new <see cref="Pattern{TState, TFact}"/> that references a concrete entity identifier.
    /// </summary>
    /// <param name="state">The state dimension the pattern targets.</param>
    /// <param name="entityId">The identifier of the concrete entity within the state dimension.</param>
    /// <param name="factConstructor">A factory that produces the concrete fact representation when the pattern is grounded.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="entityId"/> is null or white space.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="factConstructor"/> is <see langword="null"/>.</exception>
    public Pattern(TState state, string entityId, Func<TState, string, TFact> factConstructor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityId);
        ArgumentNullException.ThrowIfNull(factConstructor);

        _state = state;
        _entityId = entityId;
        _factConstructor = factConstructor;
    }

    /// <summary>
    /// Initializes a new <see cref="Pattern{TState, TFact}"/> that references a variable entity identifier.
    /// </summary>
    /// <param name="state">The state dimension the pattern targets.</param>
    /// <param name="entityId">The variable that will be bound during unification.</param>
    /// <param name="factConstructor">A factory that produces the concrete fact representation when the pattern is grounded.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entityId"/> or <paramref name="factConstructor"/> is <see langword="null"/>.</exception>
    public Pattern(TState state, Variable<string> entityId, Func<TState, string, TFact> factConstructor)
    {
        ArgumentNullException.ThrowIfNull(entityId);
        ArgumentNullException.ThrowIfNull(factConstructor);

        _state = state;
        _entityId = entityId;
        _factConstructor = factConstructor;
    }

    /// <summary>
    /// Gets a value indicating whether the pattern no longer contains variables.
    /// </summary>
    public bool IsGround => _entityId is string;

    /// <summary>
    /// Gets the type of fact that this pattern will yield once grounded.
    /// </summary>
    public Type FactType => typeof(TFact);

    /// <summary>
    /// Enumerates the variables referenced by the pattern.
    /// </summary>
    /// <returns>An enumerable containing the variables captured by the pattern.</returns>
    public IEnumerable<Variable> GetVariables()
    {
        if (_entityId is Variable<string> var)
            yield return var;
    }

    /// <summary>
    /// Substitutes any bound variables with their concrete values, returning either this pattern or a grounded <see cref="ConcreteFact"/>.
    /// </summary>
    /// <param name="binding">The binding that provides concrete values for variables.</param>
    /// <returns>The substituted pattern instance.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="binding"/> is <see langword="null"/>.</exception>
    public IPattern Substitute(VariableBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);

        if (_entityId is Variable<string> var && binding.IsBound(var))
        {
            var groundValue = binding.GetValue(var);
            // When the pattern becomes ground, return a ConcreteFact
            return new ConcreteFact(_factConstructor(_state, groundValue));
        }
        return this;
    }

    /// <summary>
    /// Attempts to match the pattern against a concrete fact and produces bindings for any variables.
    /// </summary>
    /// <param name="fact">The fact to evaluate.</param>
    /// <param name="binding">The resulting binding when the match succeeds.</param>
    /// <returns><see langword="true"/> when the fact satisfies the pattern; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="fact"/> is <see langword="null"/>.</exception>
    public bool Matches(IStructuralEquatable fact, out VariableBinding binding)
    {
        ArgumentNullException.ThrowIfNull(fact);

        binding = new VariableBinding();

        // Check if fact matches our expected type
        if (fact.GetType() == typeof((TState, string)))
        {
            var (factState, factId) = ((TState, string))fact;

            if (!factState.Equals(_state))
                return false;

            if (_entityId is Variable<string> var)
            {
                return binding.TryBind(var, factId);
            }
            else if (_entityId is string id)
            {
                return id == factId;
            }
        }

        return false;
    }

    /// <summary>
    /// Determines whether the specified object is equal to the current pattern by using the provided comparer.
    /// </summary>
    /// <param name="other">The object to compare with this instance.</param>
    /// <param name="comparer">The comparer that defines the equality semantics.</param>
    /// <returns><see langword="true"/> if the current instance and <paramref name="other"/> are equal; otherwise, <see langword="false"/>.</returns>
    public bool Equals(object? other, IEqualityComparer comparer)
    {
        return other is Pattern<TState, TFact> pattern &&
               _state.Equals(pattern._state) &&
               comparer.Equals(_entityId, pattern._entityId);
    }

    /// <summary>
    /// Returns a hash code for the current pattern based on the provided comparer.
    /// </summary>
    /// <param name="comparer">The comparer that supplies hash codes for individual members.</param>
    /// <returns>A hash code for the current pattern.</returns>
    public int GetHashCode(IEqualityComparer comparer)
    {
        return HashCode.Combine(_state, comparer.GetHashCode(_entityId));
    }

    /// <summary>
    /// Determines whether the specified object is equal to the current pattern instance.
    /// </summary>
    /// <param name="obj">The object to compare with the current pattern.</param>
    /// <returns><see langword="true"/> when the objects are equal; otherwise, <see langword="false"/>.</returns>
    public override bool Equals(object? obj)
    {
        return Equals(obj, EqualityComparer<object>.Default);
    }

    /// <summary>
    /// Serves as the default hash function for the pattern.
    /// </summary>
    /// <returns>A hash code for the current pattern.</returns>
    public override int GetHashCode()
    {
        return GetHashCode(EqualityComparer<object>.Default);
    }

    /// <summary>
    /// Returns a string that represents the current pattern for debugging purposes.
    /// </summary>
    /// <returns>A string representation of the pattern.</returns>
    public override string ToString()
    {
        return $"{typeof(TFact).Name}({_state}, {_entityId})";
    }
}
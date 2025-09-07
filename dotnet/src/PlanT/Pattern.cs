using System;
using System.Collections;
using System.Collections.Generic;

namespace PlanT;

/// <summary>
/// Generic pattern that supports variables for any state-based entity
/// </summary>
public class Pattern<TState, TFact> : IPattern
    where TState : struct, Enum
    where TFact : IStructuralEquatable
{
    private readonly TState _state;
    private readonly object _entityId; // Can be string or Variable<string>
    private readonly Func<TState, string, TFact> _factConstructor;

    public Pattern(TState state, string entityId, Func<TState, string, TFact> factConstructor)
    {
        _state = state;
        _entityId = entityId;
        _factConstructor = factConstructor;
    }

    public Pattern(TState state, Variable<string> entityId, Func<TState, string, TFact> factConstructor)
    {
        _state = state;
        _entityId = entityId;
        _factConstructor = factConstructor;
    }

    public bool IsGround => _entityId is string;

    public IEnumerable<Variable> GetVariables()
    {
        if (_entityId is Variable<string> var)
            yield return var;
    }

    public IPattern Substitute(VariableBinding binding)
    {
        if (_entityId is Variable<string> var && binding.IsBound(var))
        {
            var groundValue = binding.GetValue(var);
            // When the pattern becomes ground, return a ConcreteFact
            return new ConcreteFact(_factConstructor(_state, groundValue));
        }
        return this;
    }

    public bool Matches(IStructuralEquatable fact, out VariableBinding binding)
    {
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

    public bool Equals(object? other, IEqualityComparer comparer)
    {
        return other is Pattern<TState, TFact> pattern && 
               _state.Equals(pattern._state) && 
               comparer.Equals(_entityId, pattern._entityId);
    }

    public int GetHashCode(IEqualityComparer comparer)
    {
        return HashCode.Combine(_state, comparer.GetHashCode(_entityId));
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj, EqualityComparer<object>.Default);
    }

    public override int GetHashCode()
    {
        return GetHashCode(EqualityComparer<object>.Default);
    }

    public override string ToString()
    {
        return $"{typeof(TFact).Name}({_state}, {_entityId})";
    }
}
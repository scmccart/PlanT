using System.Collections;

namespace PlanT;

/// <summary>
/// Manages variable bindings during pattern matching and unification.
/// Maps variables to their concrete values.
/// </summary>
public class VariableBinding
{
    private readonly Dictionary<Variable, object> _bindings = new();

    /// <summary>
    /// Creates an empty variable binding.
    /// </summary>
    public VariableBinding() { }

    /// <summary>
    /// Creates a variable binding with the specified initial bindings.
    /// </summary>
    /// <param name="bindings">Initial variable bindings</param>
    public VariableBinding(Dictionary<Variable, object> bindings)
    {
        _bindings = new Dictionary<Variable, object>(bindings);
    }

    /// <summary>
    /// Attempts to bind a variable to a value. Returns false if the variable is already bound to a different value.
    /// </summary>
    /// <typeparam name="T">The type of the variable and value</typeparam>
    /// <param name="variable">The variable to bind</param>
    /// <param name="value">The value to bind to the variable</param>
    /// <returns>True if the binding was successful, false if there was a conflict</returns>
    public bool TryBind<T>(Variable<T> variable, T value)
    {
        if (_bindings.TryGetValue(variable, out var existingValue))
        {
            return EqualityComparer<T>.Default.Equals((T)existingValue, value);
        }

        _bindings[variable] = value!;
        return true;
    }

    /// <summary>
    /// Gets the value bound to a variable.
    /// </summary>
    /// <typeparam name="T">The type of the variable</typeparam>
    /// <param name="variable">The variable to get the value for</param>
    /// <returns>The bound value</returns>
    /// <exception cref="InvalidOperationException">Thrown if the variable is not bound</exception>
    public T GetValue<T>(Variable<T> variable)
    {
        if (_bindings.TryGetValue(variable, out var value))
        {
            return (T)value;
        }

        throw new InvalidOperationException($"Variable '{variable.Name}' is not bound");
    }

    /// <summary>
    /// Checks if a variable has a binding.
    /// </summary>
    /// <param name="variable">The variable to check</param>
    /// <returns>True if the variable is bound</returns>
    public bool IsBound(Variable variable) => _bindings.ContainsKey(variable);

    /// <summary>
    /// Gets all variables that have bindings.
    /// </summary>
    public IEnumerable<Variable> BoundVariables => _bindings.Keys;

    /// <summary>
    /// Merges this binding with another binding. Returns null if there are conflicting bindings.
    /// </summary>
    /// <param name="other">The other binding to merge with</param>
    /// <returns>A new merged binding, or null if there are conflicts</returns>
    public VariableBinding? Merge(VariableBinding other)
    {
        var merged = new Dictionary<Variable, object>(_bindings);

        foreach (var (variable, value) in other._bindings)
        {
            if (merged.TryGetValue(variable, out var existingValue))
            {
                if (!existingValue.Equals(value))
                {
                    return null; // Conflict
                }
            }
            else
            {
                merged[variable] = value;
            }
        }

        return new VariableBinding(merged);
    }

    /// <summary>
    /// Creates a copy of this variable binding.
    /// </summary>
    /// <returns>A new VariableBinding with the same bindings</returns>
    public VariableBinding Copy() => new(_bindings);

    /// <summary>
    /// Gets the number of variable bindings.
    /// </summary>
    public int Count => _bindings.Count;

    /// <summary>
    /// Returns a human-readable representation of the current bindings for debugging purposes.
    /// </summary>
    /// <returns>A string representation of the bindings.</returns>
    public override string ToString()
    {
        if (_bindings.Count == 0)
            return "{}";

        var bindings = _bindings.Select(kvp => $"{kvp.Key.Name} -> {kvp.Value}");
        return $"{{{string.Join(", ", bindings)}}}";
    }
}
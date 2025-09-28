using System.Collections;

namespace PlanT;

/// <summary>
/// Base class for variables used in patterns. Variables represent placeholders that can be bound to concrete values during unification.
/// </summary>
/// <param name="Name">The symbolic name of the variable.</param>
/// <param name="Type">The runtime type of values that may be assigned to the variable.</param>
public abstract record Variable(string Name, Type Type)
{
    /// <summary>
    /// Returns the variable name to make diagnostics easier to read.
    /// </summary>
    /// <returns>The name of the variable.</returns>
    public sealed override string ToString() => Name;
}

/// <summary>
/// A strongly-typed variable that can be bound to values of type T during pattern matching.
/// </summary>
/// <typeparam name="T">The type of values this variable can be bound to</typeparam>
/// <param name="Name">The symbolic name assigned to the variable.</param>
public record Variable<T>(string Name) : Variable(Name, typeof(T))
{
    /// <summary>
    /// Creates a new typed variable with the specified name.
    /// </summary>
    /// <param name="name">The name of the variable</param>
    /// <returns>A new Variable&lt;T&gt; instance</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null or white space.</exception>
    public static Variable<T> Create(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new(name);
    }
}
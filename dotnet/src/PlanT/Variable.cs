using System.Collections;

namespace PlanT;

/// <summary>
/// Base class for variables used in patterns. Variables represent placeholders that can be bound to concrete values during unification.
/// </summary>
public abstract record Variable(string Name, Type Type)
{
    public sealed override string ToString() => Name;
}

/// <summary>
/// A strongly-typed variable that can be bound to values of type T during pattern matching.
/// </summary>
/// <typeparam name="T">The type of values this variable can be bound to</typeparam>
public record Variable<T>(string Name) : Variable(Name, typeof(T))
{
    /// <summary>
    /// Creates a new typed variable with the specified name.
    /// </summary>
    /// <param name="name">The name of the variable</param>
    /// <returns>A new Variable&lt;T&gt; instance</returns>
    public static Variable<T> Create(string name) => new(name);
}
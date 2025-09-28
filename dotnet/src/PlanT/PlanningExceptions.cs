using System;

namespace PlanT;

/// <summary>
/// Represents errors that occur during planning.
/// </summary>
public class PlanningException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PlanningException"/> class.
    /// </summary>
    /// <param name="message">The exception message.</param>
    protected PlanningException(string message)
        : base(message)
    {
    }
}
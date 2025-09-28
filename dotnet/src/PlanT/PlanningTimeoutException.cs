using System;

namespace PlanT;

/// <summary>
/// Indicates that the planner exceeded the configured time budget.
/// </summary>
public sealed class PlanningTimeoutException : PlanningException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PlanningTimeoutException"/> class.
    /// </summary>
    /// <param name="timeout">The timeout that was exceeded.</param>
    public PlanningTimeoutException(TimeSpan timeout)
        : base($"Planning timed out after {timeout}.")
    {
    }
}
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

/// <summary>
/// Indicates that the planner was unable to find a valid operator to advance the current state.
/// </summary>
public sealed class NoApplicableOperatorException : PlanningException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NoApplicableOperatorException"/> class.
    /// </summary>
    public NoApplicableOperatorException()
        : base("No applicable operators were found for the current state. Planning failed.")
    {
    }
}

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

/// <summary>
/// Indicates that the planner exceeded the configured iteration budget.
/// </summary>
public sealed class PlanningIterationLimitException : PlanningException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PlanningIterationLimitException"/> class.
    /// </summary>
    /// <param name="maxIterations">The iteration limit that was exceeded.</param>
    public PlanningIterationLimitException(int maxIterations)
        : base($"Planning exceeded the maximum iteration limit of {maxIterations}.")
    {
    }
}

/// <summary>
/// Indicates that the planner detected a repeated state when loop detection is enabled.
/// </summary>
public sealed class PlanningLoopDetectedException : PlanningException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PlanningLoopDetectedException"/> class.
    /// </summary>
    public PlanningLoopDetectedException()
        : base("The planner detected a repeated state. Review operator effects or disable loop detection if intentional.")
    {
    }
}
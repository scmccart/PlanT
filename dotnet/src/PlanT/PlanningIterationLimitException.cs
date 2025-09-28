namespace PlanT;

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
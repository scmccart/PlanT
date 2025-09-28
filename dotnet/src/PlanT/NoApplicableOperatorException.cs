namespace PlanT;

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
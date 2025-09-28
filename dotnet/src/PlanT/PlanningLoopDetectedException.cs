namespace PlanT;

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
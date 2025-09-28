using System.Collections.Generic;

namespace PlanT;

/// <summary>
/// Defines a strategy that converts internal planning steps into a consumer-ready plan representation.
/// </summary>
internal interface IPlanStepExtractor
{
    /// <summary>
    /// Creates the final plan representation.
    /// </summary>
    /// <param name="steps">The internal planning steps.</param>
    /// <returns>The ordered plan steps.</returns>
    IReadOnlyList<PlanStep> ExtractSteps(IReadOnlyList<PlanningStep> steps);
}
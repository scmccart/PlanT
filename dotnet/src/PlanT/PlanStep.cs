using System.Collections.Generic;

namespace PlanT;

/// <summary>
/// Represents a single step within a generated plan along with the concrete operators that were applied.
/// </summary>
public sealed record PlanStep
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PlanStep"/> record.
    /// </summary>
    /// <param name="operators">The operators executed during this step of the plan.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="operators"/> is <see langword="null"/>.</exception>
    public PlanStep(IReadOnlyList<Operator> operators)
    {
        Operators = operators ?? throw new ArgumentNullException(nameof(operators));
    }

    /// <summary>
    /// Gets the operators executed during this step of the plan.
    /// </summary>
    public IReadOnlyList<Operator> Operators { get; }
}
using System.Collections.Generic;
using System.Threading;

namespace PlanT;

/// <summary>
/// Defines a strategy that selects applicable operators for a given planning state.
/// </summary>
internal interface IApplicableOperatorSelector
{
    /// <summary>
    /// Gets the operators that can be applied to the provided state.
    /// </summary>
    /// <param name="state">The current planning state.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the enumeration.</param>
    /// <returns>An enumerable of applicable operators.</returns>
    IEnumerable<Operator> GetApplicableOperators(State state, CancellationToken cancellationToken);
}
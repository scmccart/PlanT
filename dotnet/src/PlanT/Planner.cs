using System.Collections;
using System.Collections.Frozen;

namespace PlanT;

/// <summary>
/// Provides a forward-search planner that incrementally builds a solution by applying applicable operators to the current state.
/// </summary>
/// <param name="initialState">The collection of facts that describe the starting world state for the planner.</param>
/// <param name="operators">The available operators, including both ground and variable definitions, that the planner can apply.</param>
/// <exception cref="ArgumentNullException">Thrown when <paramref name="initialState"/> or <paramref name="operators"/> is <see langword="null"/>.</exception>
public class Planner(IEnumerable<IStructuralEquatable> initialState, IEnumerable<Operator> operators)
{
    private readonly IEnumerable<IStructuralEquatable> _initialState = initialState ?? throw new ArgumentNullException(nameof(initialState));
    private readonly IEnumerable<Operator> _operators = operators ?? throw new ArgumentNullException(nameof(operators));

    /// <summary>
    /// Plans a sequence of actions to achieve the specified goals.
    /// Enhanced to support both concrete and variable operators.
    /// </summary>
    /// <param name="goals">The goal facts to achieve</param>
    /// <returns>A sequence of plan steps</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="goals"/> is <see langword="null"/>.</exception>
    public IEnumerable<PlanStep> Plan(IEnumerable<IStructuralEquatable> goals)
    {
        ArgumentNullException.ThrowIfNull(goals);

        var newState = new State(_initialState);
        var stepStack = new Stack<PlanningStep>();

        while (!newState.Satisfies(goals))
        {
            var applicableOps = GetApplicableOperators(newState).ToFrozenSet();

            if (!applicableOps.Any())
            {
                // No applicable operators found - planning failed
                throw new InvalidOperationException("No applicable operators found. Planning failed.");
            }

            newState = newState.Apply(applicableOps);
            stepStack.Push(new(newState, applicableOps));
        }

        return stepStack
            .Select(s => new PlanStep(s.AppliedOperators))
            .ToArray();
    }

    /// <summary>
    /// Gets all operators that are applicable in the given state.
    /// This includes both ground operators and instantiated variable operators.
    /// </summary>
    /// <param name="state">The current state</param>
    /// <returns>All applicable ground operators</returns>
    private IEnumerable<Operator> GetApplicableOperators(State state)
    {
        foreach (var op in _operators)
        {
            if (op.IsGround)
            {
                // Direct application for ground operators (current behavior)
                if (state.Satisfies(op))
                {
                    yield return op;
                }
            }
            else
            {
                // Find all valid variable bindings and instantiate
                foreach (var binding in state.FindBindings(op.Preconditions))
                {
                    var groundOp = op.Instantiate(binding);
                    if (state.Satisfies(groundOp))
                    {
                        yield return groundOp;
                    }
                }
            }
        }
    }
}

using System.Collections;
using System.Collections.Frozen;

namespace PlanT;

public class Planner(IEnumerable<IStructuralEquatable> initialState, IEnumerable<Operator> operators)
{
    private readonly State _initialState = new State(initialState);
    private readonly IEnumerable<Operator> _operators = operators;

    /// <summary>
    /// Plans a sequence of actions to achieve the specified goals.
    /// Enhanced to support both concrete and variable operators.
    /// </summary>
    /// <param name="goals">The goal facts to achieve</param>
    /// <returns>A sequence of plan steps</returns>
    public IEnumerable<PlanStep> Plan(IEnumerable<IStructuralEquatable> goals)
    {
        var newState = _initialState;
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

internal record PlanningStep(State State, IEnumerable<Operator> AppliedOperators);

public record PlanStep(IEnumerable<Operator> Operators);

using System.Collections;
using System.Collections.Frozen;

namespace PlanT;

public class Planner(IEnumerable<IStructuralEquatable> initialState, IEnumerable<Operator> operators)
{
    private readonly State _initialState = new State(initialState);

    public IEnumerable<PlanStep> Plan(IEnumerable<IStructuralEquatable> goals)
    {
        var newState = _initialState;

        var stepStack = new Stack<PlanningStep>();

        while (!newState.Satisfies(goals))
        {
            var opsToApply = operators
                .Where(newState.Satisfies)
                .ToFrozenSet();

            newState = newState.Apply(opsToApply);

            stepStack.Push(new(newState, opsToApply));
        }

        return stepStack
            .Select(s => new PlanStep(s.AppliedOperators))
            .ToArray();
    }
}

internal record PlanningStep(State State, IEnumerable<Operator> AppliedOperators);

public record PlanStep(IEnumerable<Operator> Operators);

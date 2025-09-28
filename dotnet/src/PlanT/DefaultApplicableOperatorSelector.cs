using System.Collections.Immutable;

namespace PlanT;

internal sealed class DefaultApplicableOperatorSelector : IApplicableOperatorSelector
{
    private readonly ImmutableArray<Operator> _operators;

    public DefaultApplicableOperatorSelector(ImmutableArray<Operator> operators)
    {
        _operators = operators;
    }

    public IEnumerable<Operator> GetApplicableOperators(State state, CancellationToken cancellationToken)
    {
        foreach (var op in _operators)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (op.IsGround)
            {
                if (state.Satisfies(op))
                {
                    yield return op;
                }
            }
            else
            {
                foreach (var binding in state.FindBindings(op.Preconditions))
                {
                    cancellationToken.ThrowIfCancellationRequested();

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
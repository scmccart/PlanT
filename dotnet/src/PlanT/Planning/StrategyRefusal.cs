using PlanT.Terms;

namespace PlanT.Planning;

/// <summary>
/// What a <see cref="PlanningFailureKind.StrategyCannotHandleModel"/> failure names.
/// </summary>
/// <param name="Strategy">The strategy that refused the model.</param>
/// <param name="Operator">
/// The name of the first operator, in registration order, that the strategy cannot handle, or
/// <see langword="null"/> when it is the goal.
/// </param>
/// <param name="Reason">What about the operator or the goal the strategy cannot handle.</param>
public sealed record StrategyRefusal(PlanningStrategy Strategy, string? Operator, RefusalReason Reason)
{
    /// <summary>Names the strategy, the operator or the goal, and the reason.</summary>
    public override string ToString()
    {
        var subject = Operator is null ? "the goal" : $"operator '{Operator}'";
        return $"strategy '{Strategy.Name}', {subject}: {Reason}";
    }
}

/// <summary>What about an operator or a goal a strategy cannot handle. Later versions may add reasons.</summary>
public abstract record RefusalReason
{
    private protected RefusalReason()
    {
    }
}

/// <summary>
/// It compares or computes numbers. A backward search would have to do that before it knows them, so
/// <see cref="PlanningStrategy.Backward"/> refuses such a model, and the forward strategies do for now.
/// </summary>
public sealed record UsesNumbers : RefusalReason
{
    /// <summary>Says that numbers are compared or computed.</summary>
    public override string ToString() => "it compares or computes numbers";
}

/// <summary>
/// No precondition mentions this parameter, so nothing says which constants a forward search
/// should try for it. <b>Remedy:</b> bind the parameter with a precondition, or name
/// <see cref="PlanningStrategy.Backward"/>.
/// </summary>
/// <param name="Parameter">The operator's first such parameter.</param>
public sealed record UnboundParameter(Variable Parameter) : RefusalReason
{
    /// <summary>Says which parameter nothing binds.</summary>
    public override string ToString() => $"no precondition binds parameter '{Parameter}'";
}
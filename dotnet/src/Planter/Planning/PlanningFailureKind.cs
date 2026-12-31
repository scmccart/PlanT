namespace Planter.Planning;

/// <summary>
/// How a bounded planning call ended without producing a plan. Every kind is paired with
/// <see cref="PlanningDiagnostics"/> in <see cref="PlanningFailure"/> describing how far the
/// search got.
/// </summary>
public enum PlanningFailureKind
{
    /// <summary>
    /// The search finished without reaching a solution node, not even an unground one (see
    /// <see cref="UngroundPlanStep"/>).
    /// </summary>
    /// <remarks>
    /// With <see cref="BackwardStrategy.MaxSelectionRevisits"/> unbounded, the default, the goal has
    /// no plan within <see cref="PlannerOptions.MaxPlanLength"/>. ADR-0020 states this claim and
    /// proves it. <see cref="PlanningDiagnostics.PlanLengthBoundPruned"/> says whether the length
    /// limit cut anything. With <see cref="BackwardStrategy.MaxSelectionRevisits"/> set, it means
    /// only that this search found no plan: one may exist whose last step achieves a condition the
    /// search did not try (docs/designs/planner.md, "Completeness Boundary").
    /// <para/>
    /// When the goal's own conditions break a <see cref="Operators.Limit"/>, every strategy answers
    /// this at once, without a search, and <see cref="PlanningFailure.ImpossibleBy"/> names the
    /// limit. All of this holds for a model whose limits are true.
    /// </remarks>
    SearchExhausted,

    /// <summary><see cref="PlannerOptions.MaxIterations"/> was reached before a solution node was found.</summary>
    IterationLimitReached,

    /// <summary><see cref="PlannerOptions.Timeout"/> elapsed before a solution node was found.</summary>
    TimeoutReached,

    /// <summary>
    /// The caller's cancellation token was signaled before a solution node was found. Per
    /// ADR-0002, cancellation of a bounded search is an expected outcome, not a defect: it exits
    /// through this failure value like every other bound, and never surfaces as an
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    Cancelled,

    /// <summary>
    /// The open list emptied without a groundable solution, but at least one solution node was
    /// found whose steps could not be fully grounded under its final substitution: some
    /// parameter, precondition, add fact, or delete fact still resolved to a variable rather than
    /// a constant. Such a node is skipped and the search continues, so this is reported only at
    /// exhaustion. <see cref="PlanningFailure.Ungrounded"/> describes the first such node popped
    /// (lowest f, then insertion order), naming the schema and the first offending symbol, in
    /// parameters → preconditions → adds → deletes order. The diagnostics report nodes expanded
    /// and elapsed time at exhaustion, an empty closest goal set, and that first node's plan
    /// length as the closest partial plan length.
    /// </summary>
    /// <remarks>
    /// Per ADR-0005, this is a residual, caller-reachable outcome of the search — not a defect.
    /// <b>Remedy:</b> pass a ground goal, or give the schema a precondition that binds the
    /// parameter against a state fact.
    /// <para/>
    /// <c>SchemaSet.Create</c>'s bindable-parameter rule (also ADR-0005) rejects the class of
    /// schema that can *never* ground, but it cannot see the goal a schema is eventually planned
    /// against: a schema that is well-formed under that rule can still resolve a goal condition
    /// to one of the goal's own variables, which nothing then pins to a constant. That residual
    /// case exits through this failure value on the same footing as
    /// <see cref="SearchExhausted"/> or a tripped bound, exactly as ADR-0002 requires for every
    /// other bounded-search exit. A tripped bound (<see cref="IterationLimitReached"/>,
    /// <see cref="TimeoutReached"/>, <see cref="Cancelled"/>, <see cref="NodeLimitReached"/>)
    /// reports its own kind even if an
    /// unground solution had already been skipped.
    /// </remarks>
    UngroundPlanStep,

    /// <summary>
    /// The search needed to create one more node than <see cref="PlannerOptions.MaxNodesCreated"/>
    /// allows. <see cref="PlannerOptions.MaxIterations"/> caps the nodes popped and this caps the
    /// nodes pushed: a node that had passed every other check could not be pushed, so
    /// <see cref="PlanningDiagnostics.NodesCreated"/> equals the limit. The search stops there,
    /// inside the expansion, and does not look through the nodes already created for a solution.
    /// <b>Remedy:</b> raise the limit or set it to <see langword="null"/> for the call, or shrink
    /// the search (ADR-0019).
    /// </summary>
    /// <remarks>
    /// It keeps its place so the numeric values of the kinds do not change. A host that matches on
    /// the kind needs a case for it.
    /// </remarks>
    NodeLimitReached,

    /// <summary>
    /// The strategy cannot handle the model, so it did not search.
    /// <see cref="PlanningFailure.Refusal"/> names the strategy, the operator or the goal, and the
    /// reason. <see cref="UnboundParameter"/> comes from a forward strategy; <b>remedy:</b> bind the
    /// parameter with a precondition, or name <see cref="PlanningStrategy.Backward"/>.
    /// <see cref="UsesNumbers"/> comes from the backward strategy; <b>remedy:</b> name a forward
    /// strategy.
    /// </summary>
    StrategyCannotHandleModel,

    /// <summary>
    /// A forward strategy found more ground steps than <see cref="PlannerOptions.MaxGroundSteps"/>
    /// allows. It did not search, unless some operator computes a number: steps are then made during
    /// the search. <b>Remedy:</b> raise the limit or set it to <see langword="null"/> for the call,
    /// shrink the model, or name <see cref="PlanningStrategy.Backward"/> for a model that neither
    /// compares nor computes numbers.
    /// </summary>
    GroundStepLimitReached,

    /// <summary>
    /// A limit the model states is false: the start facts break it, or a state that the plan found
    /// passes through does. <see cref="PlanningFailure.Breach"/> says which limit, where, and by
    /// which facts. The plan is not returned, and the search does not go on. <b>Remedy:</b> correct
    /// the limit, the start facts or the operators.
    /// </summary>
    LimitBroken,
}
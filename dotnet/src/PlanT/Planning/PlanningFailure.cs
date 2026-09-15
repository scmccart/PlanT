namespace PlanT.Planning;

/// <summary>
/// The failure side of a planning call: which <see cref="PlanningFailureKind"/> ended the search
/// without a plan, plus <see cref="PlanningDiagnostics"/> describing how far it got. Constructed
/// only through <see cref="Of"/> or <see cref="UngroundPlanStep"/>, and every property is get-only
/// (so a <see langword="with"/> expression cannot rewrite one), which is what makes the illegal
/// pairings — an <see cref="PlanningFailureKind.UngroundPlanStep"/> failure with no
/// <see cref="Ungrounded"/> payload, or any other kind carrying one — unrepresentable.
/// </summary>
public sealed record PlanningFailure
{
    /// <summary>Which kind of failure ended the search.</summary>
    public PlanningFailureKind Kind { get; }

    /// <summary>How far the search got before failing.</summary>
    public PlanningDiagnostics Diagnostics { get; }

    /// <summary>
    /// The schema and symbol that failed to ground in the first skipped unground solution, when
    /// <see cref="Kind"/> is <see cref="PlanningFailureKind.UngroundPlanStep"/>.
    /// <see langword="null"/> for every other kind.
    /// </summary>
    public UngroundedStep? Ungrounded { get; }

    private PlanningFailure(PlanningFailureKind kind, PlanningDiagnostics diagnostics, UngroundedStep? ungrounded)
    {
        Kind = kind;
        Diagnostics = diagnostics;
        Ungrounded = ungrounded;
    }

    /// <summary>
    /// A failure of any kind that carries no payload. <see cref="PlanningFailureKind.UngroundPlanStep"/>
    /// is rejected here — it must name what failed to ground, via <see cref="UngroundPlanStep"/>.
    /// </summary>
    public static PlanningFailure Of(PlanningFailureKind kind, PlanningDiagnostics diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);

        if (kind == PlanningFailureKind.UngroundPlanStep)
        {
            throw new ArgumentException(
                $"{PlanningFailureKind.UngroundPlanStep} must carry its ungrounded step; use {nameof(UngroundPlanStep)}.",
                nameof(kind));
        }

        return new PlanningFailure(kind, diagnostics, null);
    }

    /// <summary>
    /// A <see cref="PlanningFailureKind.UngroundPlanStep"/> failure naming the schema and symbol
    /// that failed to ground.
    /// </summary>
    public static PlanningFailure UngroundPlanStep(PlanningDiagnostics diagnostics, UngroundedStep ungrounded)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(ungrounded);

        return new PlanningFailure(PlanningFailureKind.UngroundPlanStep, diagnostics, ungrounded);
    }
}
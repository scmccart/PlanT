using Planter.Operators;

namespace Planter.Planning;

/// <summary>
/// The failure side of a planning call: which <see cref="PlanningFailureKind"/> ended the search
/// without a plan, plus <see cref="PlanningDiagnostics"/> describing how far it got. Constructed
/// only through <see cref="Of"/>, <see cref="UngroundPlanStep"/>,
/// <see cref="StrategyCannotHandleModel"/>, <see cref="LimitBroken"/> or
/// <see cref="GoalBreaksLimit"/>, and every property is get-only (so a
/// <see langword="with"/> expression cannot rewrite one), which is what makes the illegal pairings —
/// a kind without its payload, or a payload on another kind — unrepresentable.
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

    /// <summary>
    /// What the strategy could not handle, when <see cref="Kind"/> is
    /// <see cref="PlanningFailureKind.StrategyCannotHandleModel"/>. <see langword="null"/> for every
    /// other kind.
    /// </summary>
    public StrategyRefusal? Refusal { get; }

    /// <summary>
    /// The limit that turned out to be false, and where, when <see cref="Kind"/> is
    /// <see cref="PlanningFailureKind.LimitBroken"/>. <see langword="null"/> for every other kind.
    /// </summary>
    public LimitBreach? Breach { get; }

    /// <summary>
    /// The limit that the goal's own conditions break, when that is why <see cref="Kind"/> is
    /// <see cref="PlanningFailureKind.SearchExhausted"/>. <see langword="null"/> when a search gave
    /// that answer, and for every other kind.
    /// </summary>
    public Limit? ImpossibleBy { get; }

    private PlanningFailure(
        PlanningFailureKind kind,
        PlanningDiagnostics diagnostics,
        UngroundedStep? ungrounded = null,
        StrategyRefusal? refusal = null,
        LimitBreach? breach = null,
        Limit? impossibleBy = null)
    {
        Kind = kind;
        Diagnostics = diagnostics;
        Ungrounded = ungrounded;
        Refusal = refusal;
        Breach = breach;
        ImpossibleBy = impossibleBy;
    }

    /// <summary>
    /// A failure of any kind that carries no payload. <see cref="PlanningFailureKind.UngroundPlanStep"/>,
    /// <see cref="PlanningFailureKind.StrategyCannotHandleModel"/> and
    /// <see cref="PlanningFailureKind.LimitBroken"/> are rejected here — they must carry their
    /// payload, via <see cref="UngroundPlanStep"/>, <see cref="StrategyCannotHandleModel"/> and
    /// <see cref="LimitBroken"/>.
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

        if (kind == PlanningFailureKind.StrategyCannotHandleModel)
        {
            throw new ArgumentException(
                $"{kind} must carry its refusal; use {nameof(StrategyCannotHandleModel)}.", nameof(kind));
        }

        if (kind == PlanningFailureKind.LimitBroken)
        {
            throw new ArgumentException($"{kind} must carry its breach; use {nameof(LimitBroken)}.", nameof(kind));
        }

        return new PlanningFailure(kind, diagnostics);
    }

    /// <summary>A <see cref="PlanningFailureKind.LimitBroken"/> failure naming the limit and where it broke.</summary>
    public static PlanningFailure LimitBroken(PlanningDiagnostics diagnostics, LimitBreach breach)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(breach);

        return new PlanningFailure(PlanningFailureKind.LimitBroken, diagnostics, breach: breach);
    }

    /// <summary>
    /// A <see cref="PlanningFailureKind.SearchExhausted"/> failure of a call that ran no search,
    /// because the goal's own conditions break <paramref name="limit"/>.
    /// </summary>
    public static PlanningFailure GoalBreaksLimit(PlanningDiagnostics diagnostics, Limit limit)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(limit);

        return new PlanningFailure(PlanningFailureKind.SearchExhausted, diagnostics, impossibleBy: limit);
    }

    /// <summary>
    /// A <see cref="PlanningFailureKind.StrategyCannotHandleModel"/> failure naming the strategy,
    /// the operator or the goal, and the reason.
    /// </summary>
    public static PlanningFailure StrategyCannotHandleModel(PlanningDiagnostics diagnostics, StrategyRefusal refusal)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(refusal);

        return new PlanningFailure(PlanningFailureKind.StrategyCannotHandleModel, diagnostics, refusal: refusal);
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
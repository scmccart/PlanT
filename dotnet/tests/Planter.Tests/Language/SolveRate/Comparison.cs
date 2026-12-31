using System.Collections.Immutable;
using System.Linq;

using Planter.Planning;

namespace Planter.Tests.Language.SolveRate;

/// <summary>
/// What a run checks (<c>fixtures/solve-rate/README.md</c>, "What a run checks"), as a pure function
/// of the reference, the baseline, and the observed outcomes.
/// </summary>
internal static class Comparison
{
    /// <summary>What a refusal of a world is when nothing in the world is a reason for one.</summary>
    public const string RefusedWithoutNumbers =
        "the strategy refuses the world, which holds neither a comparison nor a sum";

    /// <summary>Whether the configuration's strategy refused the world: it could not plan with its model.</summary>
    /// <param name="outcomes">The world's outcomes under the configuration.</param>
    public static bool IsRefused(ImmutableArray<Observation?> outcomes) =>
        outcomes.Any(call => call is Failed { Kind: PlanningFailureKind.StrategyCannotHandleModel });

    /// <summary>
    /// Every way one world's outcomes under one configuration fail the run, each as a sentence naming
    /// the goal by its pool names. A goal is solved when a valid plan was returned for it. A plan that
    /// costs more than the least cost fails the run only when the configuration promises the cheapest
    /// plan, and a solvable goal reported as exhausted only when it promises that exhaustion is proof.
    /// With no baseline the solved set is not compared; the missing file is a fault of its own.
    /// </summary>
    /// <param name="guarantees">What the configuration's strategy promises.</param>
    /// <param name="goals">The world's reference.</param>
    /// <param name="baseline">The goals the configuration's baseline lists, if it has one.</param>
    /// <param name="outcomes">
    /// One for each reference goal, in the same order, and <see langword="null"/> for a goal that
    /// holds at the start, which is not planned.
    /// </param>
    public static ImmutableArray<string> Failures(
        Guarantees guarantees,
        ImmutableArray<ReferenceGoal> goals,
        ImmutableArray<ImmutableArray<string>>? baseline,
        ImmutableArray<Observation?> outcomes)
    {
        var listed = baseline?.Select(Fixture.GoalText).ToHashSet(StringComparer.Ordinal);
        var lost = new List<string>();
        var gained = new List<string>();
        var wrong = new List<string>();
        foreach (var (entry, observation) in goals.Zip(outcomes))
        {
            var goal = Fixture.GoalText(entry.Goal);
            var solved = observation is Solved;
            if (listed is not null)
            {
                if (listed.Contains(goal) && !solved)
                {
                    lost.Add($"lost {goal}: {Describe(observation)}");
                }

                if (!listed.Contains(goal) && solved)
                {
                    gained.Add($"gained {goal}");
                }
            }

            if (observation is InvalidPlan invalid)
            {
                wrong.Add($"invalid plan for {goal}: {invalid.Detail}");
            }
            else if (observation is Solved plan)
            {
                if (entry.Answer == Answer.Impossible)
                {
                    wrong.Add($"plan for the impossible goal {goal}: the reference is contradicted");
                }
                else if (plan.Cost < entry.LeastCost)
                {
                    wrong.Add(FormattableString.Invariant(
                        $"plan for {goal} costs {plan.Cost}, below the least cost {entry.LeastCost}: the reference is contradicted"));
                }
                else if (guarantees.Cheapest && plan.Cost > entry.LeastCost)
                {
                    wrong.Add(FormattableString.Invariant(
                        $"plan for {goal} costs {plan.Cost}, above the least cost {entry.LeastCost}: the strategy promises the cheapest plan"));
                }
            }
            else if (guarantees.ExhaustionIsProof
                && entry.Answer == Answer.Solvable
                && observation is Failed { Kind: PlanningFailureKind.SearchExhausted })
            {
                wrong.Add($"the solvable goal {goal} is reported as exhausted: the strategy promises that exhaustion is proof");
            }
        }

        return [.. lost, .. gained, .. wrong];
    }

    /// <summary>
    /// What the limits of a <c>with-limits</c> model cost beside the <c>plain</c> one under one
    /// configuration, each as a sentence naming the goal: a goal only the plain model solves, or
    /// proves impossible. True limits cost neither, so any entry fails the run. Each model is its
    /// measured goals and their outcomes, in the same order.
    /// </summary>
    public static ImmutableArray<string> LimitCosts(
        (ImmutableArray<ReferenceGoal> Goals, ImmutableArray<Observation?> Outcomes) plain,
        (ImmutableArray<ReferenceGoal> Goals, ImmutableArray<Observation?> Outcomes) limited)
    {
        var kept = limited.Goals.Zip(limited.Outcomes)
            .Where(call => Achieved(call.First, call.Second) is not null)
            .Select(call => Fixture.GoalText(call.First.Goal))
            .ToHashSet(StringComparer.Ordinal);
        return [.. plain.Goals.Zip(plain.Outcomes)
            .Select(call => (Goal: Fixture.GoalText(call.First.Goal), Reached: Achieved(call.First, call.Second)))
            .Where(call => call.Reached is not null && !kept.Contains(call.Goal))
            .Select(call => $"the limits cost {call.Goal}: the plain model {call.Reached}")];
    }

    /// <summary>What a call got right about its goal, or null when it settled nothing.</summary>
    private static string? Achieved(ReferenceGoal entry, Observation? observation) => (entry.Answer, observation) switch
    {
        (Answer.Solvable, Solved) => "solves it",
        (Answer.Impossible, Failed { Kind: PlanningFailureKind.SearchExhausted }) => "proves it impossible",
        _ => null,
    };

    /// <summary>Why an outcome is not a solved goal.</summary>
    private static string Describe(Observation? observation) => observation switch
    {
        null => "holds at the start, so it is not planned",
        InvalidPlan invalid => $"invalid plan: {invalid.Detail}",
        Failed failed => $"{failed.Kind}",
        _ => "solved",
    };
}
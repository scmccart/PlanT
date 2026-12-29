using System.Collections.Immutable;
using System.Linq;

using PlanT.Planning;

namespace PlanT.Tests.Language.SolveRate;

/// <summary>
/// What a run checks (<c>fixtures/solve-rate/README.md</c>, "What a run checks"), as a pure function
/// of the reference, the baseline, and the observed outcomes.
/// </summary>
internal static class Comparison
{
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

    /// <summary>Why an outcome is not a solved goal.</summary>
    private static string Describe(Observation? observation) => observation switch
    {
        null => "holds at the start, so it is not planned",
        InvalidPlan invalid => $"invalid plan: {invalid.Detail}",
        Failed failed => $"{failed.Kind}",
        _ => "solved",
    };
}
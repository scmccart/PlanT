using System.Collections.Immutable;
using System.Linq;

using Planter.Goals;
using Planter.Numbers;
using Planter.Terms;

namespace Planter.Planning.Forward;

// A reached fact that meets a goal condition on its own. Fact is null for one that is known to
// hold. Key is the fact as FactTable holds it.
internal readonly record struct ConditionMatch(int? Fact, int[] Key);

// One goal condition, with every reached fact that meets it on its own and can hold in a state.
internal sealed record Condition(ConditionMatch[] Matches)
{
    // Whether a fixed fact meets it, so that it is met in every state.
    public bool Always { get; } = Matches.Any(static match => match.Fact is null);
}

// The goal, with its variables replaced by slots.
internal sealed class GoalTest
{
    private readonly List<Variable> _slots = [];
    private readonly ImmutableArray<Comparison> _comparisons;

    // For each condition, the comparisons whose variables all occur in it.
    private readonly Comparison[][] _own;

    public GoalTest(FactTable facts, Goal goal)
    {
        Patterns = goal.Conditions.Select(condition => facts.Pattern(condition, _slots)).ToArray();
        _comparisons = goal.Comparisons;
        _own = goal.Conditions.Select(condition => goal.ComparisonsOf(condition).ToArray()).ToArray();
    }

    public Pattern[] Patterns { get; }

    // Whether the fact meets the condition, taken on its own.
    public bool IsMetBy(int condition, int fact, FactTable facts)
    {
        var pattern = Patterns[condition];
        if (pattern.Functor != facts.FunctorOf(fact))
        {
            return false;
        }

        var values = new int[_slots.Count];
        Array.Fill(values, FactTable.Unbound);
        return FactTable.Bind(pattern.Args, facts.ArgsOf(fact), values, [])
            && AllHold(_own[condition], values, facts.Constants);
    }

    // Whether one binding of the goal's variables makes every condition a fact of the state whose
    // facts holds marks, and every comparison true. conditions lists the facts to try. Conditions
    // that share variables can take exponentially many tries, so each one is a checkpoint. It
    // backtracks on an explicit stack, so a goal may have any length.
    public Result<bool, PlanningFailureKind> IsSatisfied(
        List<Constant> constants, Condition[] conditions, bool[] holds, Planner.SearchBounds bounds)
    {
        var values = new int[_slots.Count];
        Array.Fill(values, FactTable.Unbound);
        var trail = new List<int>();

        // For each condition up to the one in hand: its next match to try, and the trail before it.
        var tries = new Stack<(int Next, int Depth)>();
        tries.Push((0, 0));
        while (tries.TryPop(out var current))
        {
            var position = tries.Count;
            if (position == conditions.Length)
            {
                if (AllHold(_comparisons.AsSpan(), values, constants))
                {
                    return Result.Success<bool, PlanningFailureKind>(true);
                }

                continue;
            }

            var condition = conditions[position];
            FactTable.Unbind(values, trail, current.Depth);
            if (current.Next == condition.Matches.Length)
            {
                continue;
            }

            tries.Push((current.Next + 1, current.Depth));
            var match = condition.Matches[current.Next];
            if (match.Fact is int fact && !holds[fact])
            {
                continue;
            }

            if (bounds.CheckCandidate() is PlanningFailureKind stop)
            {
                return Result.Failure<bool, PlanningFailureKind>(stop);
            }

            if (FactTable.Bind(Patterns[position].Args, match.Key.AsSpan(1), values, trail))
            {
                tries.Push((0, trail.Count));
            }
        }

        return Result.Success<bool, PlanningFailureKind>(false);
    }

    private bool AllHold(ReadOnlySpan<Comparison> comparisons, int[] values, List<Constant> constants)
    {
        if (comparisons.IsEmpty)
        {
            return true;
        }

        var valueOf = FactTable.Lookup(_slots, values, constants);
        foreach (var comparison in comparisons)
        {
            if (!comparison.Holds(valueOf))
            {
                return false;
            }
        }

        return true;
    }
}
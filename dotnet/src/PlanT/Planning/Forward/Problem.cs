using System.Linq;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.States;
using PlanT.Terms;

namespace PlanT.Planning.Forward;

// One kept ground step.
internal sealed class Step
{
    // Position of its operator in the schema set.
    public required int Schema { get; init; }

    // The constant of each of the operator's variables, in slot order (see Operator).
    public required int[] Values { get; init; }

    public required double Cost { get; init; }

    // Its distinct changeable preconditions, in the order the operator first lists them.
    public required int[] Needs { get; init; }

    // The changeable facts it makes true, ascending.
    public required int[] Adds { get; init; }

    // The changeable facts it makes false, ascending, without any that it also adds.
    public required int[] Deletes { get; init; }

    // The interchangeable object it names, when it names exactly one distinct such object.
    public int? Member { get; set; }
}

// A reached fact that matches a goal condition on its own. Fact is null for a fixed fact, which
// holds in every state. Key is the fact as FactTable holds it.
internal readonly record struct ConditionMatch(int? Fact, int[] Key);

// One goal condition, with every reached fact that matches it on its own and can hold in a state.
internal sealed record Condition(int[] Args, ConditionMatch[] Matches)
{
    // Whether a fixed fact matches it, so that it is matched in every state.
    public bool Always { get; } = Matches.Any(static match => match.Fact is null);
}

// How setup ended when it did not end in a Problem.
internal readonly record struct SetupFailure(PlanningFailureKind Kind, int GroundSteps);

// A planning problem with only what the search needs. Facts are numbered from zero, and only
// changeable facts have a number: a fixed fact has the same truth in every state.
internal sealed class Problem
{
    // In step order.
    public required Step[] Steps { get; init; }

    public required int FactCount { get; init; }

    // The changeable facts of the start state, ascending.
    public required int[] Start { get; init; }

    public required Condition[] Conditions { get; init; }

    public required int GoalSlots { get; init; }

    // The conditions that each changeable fact matches.
    public required int[][] ConditionsOf { get; init; }

    // The steps that need each changeable fact.
    public required int[][] NeededBy { get; init; }

    public required AlikeObjects Alike { get; init; }

    public required int GroundSteps { get; init; }

    public required Operator[] Operators { get; init; }

    public required List<Constant> Constants { get; init; }

    // Whether one binding of the goal's variables makes every condition a fact of the state whose
    // facts holds marks. Conditions that share variables can take exponentially many tries, so each
    // one is a checkpoint. It backtracks on an explicit stack, so a goal may have any length.
    public Result<bool, PlanningFailureKind> IsSatisfied(bool[] holds, Planner.SearchBounds bounds)
    {
        var values = new int[GoalSlots];
        Array.Fill(values, FactTable.Unbound);
        var trail = new List<int>();

        // For each condition up to the one in hand: its next match to try, and the trail before it.
        var tries = new Stack<(int Next, int Depth)>();
        tries.Push((0, 0));
        while (tries.TryPop(out var current))
        {
            var position = tries.Count;
            if (position == Conditions.Length)
            {
                return Result.Success<bool, PlanningFailureKind>(true);
            }

            var condition = Conditions[position];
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

            if (FactTable.Bind(condition.Args, match.Key.AsSpan(1), values, trail))
            {
                tries.Push((0, trail.Count));
            }
        }

        return Result.Success<bool, PlanningFailureKind>(false);
    }

    // Runs setup. detectAlike is false only in tests, which check that grouping interchangeable
    // objects changes no answer.
    public static Result<Problem, SetupFailure> Prepare(
        State initialState,
        SchemaSet schemas,
        Goal goal,
        PlannerOptions options,
        Planner.SearchBounds bounds,
        bool detectAlike)
    {
        var facts = new FactTable();
        foreach (var fact in initialState.Facts)
        {
            var key = new int[fact.Arguments.Length + 1];
            key[0] = facts.Functor(fact.Functor, fact.Arguments.Length);
            for (var i = 0; i < fact.Arguments.Length; i++)
            {
                key[i + 1] = facts.Constant((Constant)fact.Arguments[i]);
            }

            facts.Add(key);
        }

        facts.StartCount = facts.Count;
        var operators = schemas.Schemas.Select(facts.Operator).ToArray();
        var goalSlots = new List<Variable>();
        var goalPatterns = goal.Conditions.Select(condition => facts.Pattern(condition, goalSlots)).ToArray();

        var found = new FoundSteps(operators);
        var reached = Reaching.Run(facts, operators, found, options.MaxGroundSteps, bounds);
        var groundSteps = found.Count;
        Result<Problem, SetupFailure> Fail(PlanningFailureKind kind) =>
            Result.Failure<Problem, SetupFailure>(new SetupFailure(kind, groundSteps));
        if (reached is PlanningFailureKind stopped)
        {
            return Fail(stopped);
        }

        // Step 3: each condition on its own must match a reached fact.
        var goalMatches = new List<int>[goalPatterns.Length];
        var values = new int[goalSlots.Count];
        for (var c = 0; c < goalPatterns.Length; c++)
        {
            var pattern = goalPatterns[c];
            var matching = new List<int>();
            foreach (var fact in facts.OfFunctor(pattern.Functor))
            {
                Array.Fill(values, FactTable.Unbound);
                if (FactTable.Bind(pattern.Args, facts.ArgsOf(fact), values, []))
                {
                    matching.Add(fact);
                }
            }

            if (matching.Count == 0)
            {
                return Fail(PlanningFailureKind.SearchExhausted);
            }

            goalMatches[c] = matching;
        }

        var kept = Contributing(facts.Count, found, goalMatches.SelectMany(static m => m));

        // Step order: operators in registration order, then the values, slot by slot.
        var rank = CanonicalRanks(facts.Constants);
        var order = Enumerable.Range(0, found.Count).Where(step => kept[step]).ToList();
        order.Sort((a, b) =>
        {
            var byOperator = found.OperatorOf(a).CompareTo(found.OperatorOf(b));
            if (byOperator != 0)
            {
                return byOperator;
            }

            var left = found.Values(a);
            var right = found.Values(b);
            for (var slot = 0; slot < left.Length; slot++)
            {
                var byValue = rank[left[slot]].CompareTo(rank[right[slot]]);
                if (byValue != 0)
                {
                    return byValue;
                }
            }

            return 0;
        });

        // A fact is changeable when a kept step adds or deletes it. Deleting a fact that is never
        // reached changes nothing.
        var number = new int[facts.Count];
        Array.Fill(number, FactTable.Unbound);
        var changeable = new List<int>();
        void Number(int fact)
        {
            if (number[fact] == FactTable.Unbound)
            {
                number[fact] = changeable.Count;
                changeable.Add(fact);
            }
        }

        var deletesOf = new List<List<int>>(order.Count);
        foreach (var step in order)
        {
            var deletes = new List<int>();
            foreach (var delete in operators[found.OperatorOf(step)].Deletes)
            {
                if (facts.TryFind(FactTable.Instantiate(delete, found.Values(step)), out var fact))
                {
                    deletes.Add(fact);
                }
            }

            foreach (var fact in found.Adds(step))
            {
                Number(fact);
            }

            foreach (var fact in deletes)
            {
                Number(fact);
            }

            deletesOf.Add(deletes);
        }

        var steps = new Step[order.Count];
        for (var i = 0; i < steps.Length; i++)
        {
            var step = order[i];
            var schema = found.OperatorOf(step);
            var stepValues = found.Values(step).ToArray();

            // Step 5: the price.
            var cost = schemas.Schemas[schema].Cost;
            double price;
            if (cost is StaticCost fixedCost)
            {
                price = fixedCost.Value.Value;
            }
            else
            {
                if (bounds.CheckCandidate() is PlanningFailureKind priceStop)
                {
                    return Fail(priceStop);
                }

                var arguments = new StepArguments(schemas.Schemas[schema].Parameters.Select(
                    (parameter, position) =>
                        (parameter, (Constant?)facts.Constants[stepValues[operators[schema].Parameters[position]]])));
                price = cost.Evaluate(arguments, initialState).Value;
            }

            // A fixed precondition holds in every state: it is wanted, so were it not a start fact
            // a kept step would add it.
            var needs = new List<int>();
            foreach (var fact in found.Needs(step))
            {
                var numbered = number[fact];
                if (numbered != FactTable.Unbound && !needs.Contains(numbered))
                {
                    needs.Add(numbered);
                }
            }

            var adds = Numbered(found.Adds(step), number);
            var deletes = Numbered(
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(deletesOf[i]), number);
            steps[i] = new Step
            {
                Schema = schema,
                Values = stepValues,
                Cost = price,
                Needs = [.. needs],
                Adds = adds,
                Deletes = [.. deletes.Where(fact => Array.BinarySearch(adds, fact) < 0)],
            };
        }

        AlikeObjects alike;
        if (detectAlike)
        {
            var detected = AlikeObjects.Detect(
                facts,
                operators,
                goalPatterns,
                schema => schemas.Schemas[schema].Cost is ComputedCost,
                steps,
                changeable,
                rank,
                bounds);
            if (!detected.IsSuccess)
            {
                return Fail(detected.Error);
            }

            alike = detected.Value;
        }
        else
        {
            alike = AlikeObjects.None;
        }

        var conditions = new Condition[goalPatterns.Length];
        for (var c = 0; c < conditions.Length; c++)
        {
            var matches = new List<ConditionMatch>();
            foreach (var fact in goalMatches[c])
            {
                var id = number[fact];
                if (id != FactTable.Unbound)
                {
                    matches.Add(new ConditionMatch(id, facts.Fact(fact)));
                }
                else if (fact < facts.StartCount)
                {
                    // A fixed fact that is not a start fact holds in no state.
                    matches.Add(new ConditionMatch(null, facts.Fact(fact)));
                }
            }

            conditions[c] = new Condition(goalPatterns[c].Args, [.. matches]);
        }

        var start = Enumerable.Range(0, facts.StartCount)
            .Select(fact => number[fact])
            .Where(static fact => fact != FactTable.Unbound)
            .Order()
            .ToArray();

        var conditionsOf = Lists(changeable.Count);
        for (var c = 0; c < conditions.Length; c++)
        {
            foreach (var match in conditions[c].Matches)
            {
                if (match.Fact is int fact)
                {
                    conditionsOf[fact].Add(c);
                }
            }
        }

        var neededBy = Lists(changeable.Count);
        for (var s = 0; s < steps.Length; s++)
        {
            foreach (var fact in steps[s].Needs)
            {
                neededBy[fact].Add(s);
            }
        }

        return Result.Success<Problem, SetupFailure>(new Problem
        {
            Steps = steps,
            FactCount = changeable.Count,
            Start = start,
            Conditions = conditions,
            GoalSlots = goalSlots.Count,
            ConditionsOf = [.. conditionsOf.Select(static list => list.ToArray())],
            NeededBy = [.. neededBy.Select(static list => list.ToArray())],
            Alike = alike,
            GroundSteps = groundSteps,
            Operators = operators,
            Constants = facts.Constants,
        });
    }

    private static List<int>[] Lists(int count) => [.. Enumerable.Range(0, count).Select(static _ => new List<int>())];

    // The facts' numbers, ascending and without repeats.
    private static int[] Numbered(ReadOnlySpan<int> facts, int[] number)
    {
        var numbered = new SortedSet<int>();
        foreach (var fact in facts)
        {
            numbered.Add(number[fact]);
        }

        return [.. numbered];
    }

    // Step 4 of setup: the steps that can contribute to the goal.
    private static bool[] Contributing(int factCount, FoundSteps found, IEnumerable<int> goalFacts)
    {
        var adders = Lists(factCount);
        for (var step = 0; step < found.Count; step++)
        {
            foreach (var fact in found.Adds(step))
            {
                adders[fact].Add(step);
            }
        }

        var wanted = new bool[factCount];
        var kept = new bool[found.Count];
        var queue = new Stack<int>(goalFacts);
        while (queue.TryPop(out var fact))
        {
            if (wanted[fact])
            {
                continue;
            }

            wanted[fact] = true;
            foreach (var step in adders[fact])
            {
                if (!kept[step])
                {
                    kept[step] = true;
                    foreach (var need in found.Needs(step))
                    {
                        queue.Push(need);
                    }
                }
            }
        }

        return kept;
    }

    // Each constant's place in the canonical order of constants.
    private static int[] CanonicalRanks(List<Constant> constants)
    {
        var order = Enumerable.Range(0, constants.Count).ToArray();
        Array.Sort(order, (a, b) => ConditionOrder.CompareConstants(constants[a], constants[b]));
        var rank = new int[constants.Count];
        for (var place = 0; place < order.Length; place++)
        {
            rank[order[place]] = place;
        }

        return rank;
    }
}
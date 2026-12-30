using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.Planning.Forward;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

using static Planter.Tests.Planning.ForwardWorld;

namespace Planter.Tests.Planning;

/// <summary>Forward progression against an exhaustive search, on generated worlds.</summary>
public class ForwardPropertyTests
{
    // xorshift64*, seeded by the world's number, so that a failure names a world to run again.
    private sealed class Draw(ulong state)
    {
        private ulong _state = state;

        public int Below(int limit)
        {
            _state ^= _state >> 12;
            _state ^= _state << 25;
            _state ^= _state >> 27;
            return (int)(unchecked(_state * 0x2545_F491_4F6C_DD1D) >> 33) % limit;
        }

        public bool Percent(int chance) => Below(100) < chance;

        public T Pick<T>(IReadOnlyList<T> from) => from[Below(from.Count)];
    }

    private static readonly (string Name, int Arity)[] Predicates = [("p", 1), ("q", 1), ("r", 2), ("s", 0), ("u", 1)];

    private static string RandomFact(Draw random, IReadOnlyList<string> terms)
    {
        var (name, arity) = Predicates[random.Below(Predicates.Length)];
        var arguments = Enumerable.Range(0, arity).Select(_ => random.Pick(terms)).ToArray();
        return arguments.Length == 0 ? name : $"{name}({string.Join(',', arguments)})";
    }

    private static readonly string[] Members = ["m0", "m1", "m2"];

    private static readonly string[] Variables = ["?x", "?y"];

    private static List<string> RandomFacts(Draw random, int count, IReadOnlyList<string> terms) =>
        [.. Enumerable.Range(0, count).Select(_ => RandomFact(random, terms))];

    // A small world of whole costs. m0, m1 and m2 hold the same facts in most worlds, and nothing
    // names them there, so they are interchangeable.
    private static ForwardWorld RandomWorld(int seed)
    {
        var random = new Draw(unchecked((ulong)seed * 0x9E37_79B9_7F4A_7C15) | 1);
        var alike = random.Percent(70);
        string[] named = alike ? ["a"] : ["a", "m0", "m1"];
        var start = new List<string>();
        for (var remaining = random.Below(3); remaining >= 0; remaining--)
        {
            var fact = RandomFact(random, ["a", "m"]);
            start.AddRange(Members.Select(member => fact.Replace("m", member, StringComparison.Ordinal)));
        }

        if (!alike)
        {
            start.AddRange(RandomFacts(random, 1, named));
        }

        var operators = new List<OperatorSchema>();
        var operatorCount = 1 + random.Below(4);
        for (var number = 0; number < operatorCount; number++)
        {
            var needs = RandomFacts(random, 1 + random.Below(2), ["?x", "?y", "?x", "?y", named[0]]);
            var bound = Variables
                .Where(v => needs.Any(need => need.Contains(v, StringComparison.Ordinal)))
                .ToList();
            List<string> terms = [.. bound, .. random.Percent(20) ? named : named[..1]];
            var adds = RandomFacts(random, 1 + random.Below(2), terms);
            var deletes = needs.Where(_ => random.Percent(45)).ToList();
            if (random.Percent(20))
            {
                deletes.AddRange(RandomFacts(random, 1, terms));
            }

            // Now and then a variable of the preconditions is not a parameter.
            var parameters = bound.Where(_ => random.Percent(85)).ToList();
            var schema = Op(
                string.Join(' ', parameters.Prepend($"Op{number}")),
                string.Join(' ', needs),
                string.Join(' ', adds),
                string.Join(' ', deletes),
                new double[] { 0, 1, 1, 2, 3 }[random.Below(5)]);
            operators.Add(random.Percent(15)
                ? Priced(schema, static (arguments, _) =>
                    Enumerable.Range(0, arguments.Count)
                        .Sum(i => arguments.At(i).KnownValue!.ToString()!.Sum(static c => (int)c)) % 4)
                : schema);
        }

        var goal = RandomFacts(random, 1 + random.Below(3), ["?x", "?z", "?x", named[0]]);
        return ForwardWorld.Of(string.Join(' ', start), operators, string.Join(' ', goal));
    }

    // Every step that matches in the state, with the state after it and its cost.
    private static List<(State To, double Price)> AllMoves(ForwardWorld world, State from)
    {
        var moves = new List<(State, double)>();
        foreach (var schema in world.Schemas.Schemas)
        {
            List<Substitution> bindings = [Substitution.Empty];
            foreach (var need in schema.Preconditions)
            {
                bindings = [.. bindings.SelectMany(binding => from.Match(need, binding).Select(static found => found.Bindings))];
            }

            foreach (var binding in bindings)
            {
                GroundFact[] Grounded(IEnumerable<Fact> list) => [.. list.Select(fact => Ground(binding.Apply(fact)))];
                var arguments = new StepArguments(
                    schema.Parameters.Select(p => (p, binding.Apply(p) as Constant)));
                moves.Add((
                    from.Apply(Grounded(schema.DeleteList), Grounded(schema.PlainAdds)),
                    schema.Cost.Evaluate(arguments, world.Start).Value));
            }
        }

        return moves;
    }

    // The least cost of reaching the goal within maxLength steps, or null when it cannot be reached:
    // every step that matches is applied to every state, layer by layer. False when the world has
    // more states than this search lists.
    private static bool TryExhaustive(ForwardWorld world, int? maxLength, out double? least)
    {
        least = null;
        var costs = new Dictionary<State, double> { [world.Start] = 0 };
        var moves = new Dictionary<State, List<(State To, double Price)>>();
        for (var length = 0; maxLength != length; length++)
        {
            var next = new Dictionary<State, double>(costs);
            var changed = false;
            foreach (var (from, reached) in costs)
            {
                if (!moves.TryGetValue(from, out var found))
                {
                    moves[from] = found = AllMoves(world, from);
                }

                foreach (var (to, price) in found)
                {
                    var total = reached + price;
                    if (!next.TryGetValue(to, out var known) || total < known)
                    {
                        next[to] = total;
                        changed = true;
                    }
                }
            }

            if (next.Count > 400)
            {
                return false;
            }

            costs = next;
            if (!changed)
            {
                break;
            }
        }

        foreach (var (state, cost) in costs)
        {
            if (world.Goal.IsSatisfiedBy(state, out _) && (least is null || cost < least))
            {
                least = cost;
            }
        }

        return true;
    }

    [Fact]
    public void GeneratedWorldsAgreeWithAnExhaustiveSearch()
    {
        int solved = 0, impossible = 0, limited = 0, skipping = 0;
        for (var seed = 0; seed < 6_000; seed++)
        {
            var world = RandomWorld(seed);
            if (world.Goal.IsSatisfiedBy(world.Start, out _))
            {
                continue;
            }

            var maxLength = new int?[] { null, 1, 2, 4 }[seed % 4];
            if (!TryExhaustive(world, maxLength, out var least))
            {
                continue;
            }

            foreach (var (strategyOptions, estimate) in new[] { (Forward, Estimate.Max), (ForwardFast, Estimate.Sum) })
            {
                var options = strategyOptions with { MaxPlanLength = maxLength };
                var outcome = world.Plan(options);
                var untouched = world.PlanWithoutAlike(options, estimate);
                skipping += outcome.Counts() != untouched.Counts() ? 1 : 0;
                foreach (var found in new[] { outcome, untouched })
                {
                    var label = $"world {seed}, {estimate}: the least cost is {least?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}";
                    if (least is null)
                    {
                        Assert.True(
                            !found.IsSuccess && found.Error.Kind == PlanningFailureKind.SearchExhausted, label);
                        impossible++;
                        continue;
                    }

                    Assert.True(found.IsSuccess, label);
                    var plan = found.Value.Plan;
                    Assert.True(plan.Validate(world.Start).IsValid, label);
                    Assert.True(maxLength is null || plan.Steps.Length <= maxLength, label);
                    Assert.Equal(plan.Steps.Sum(static step => step.Cost.Value), plan.TotalCost.Value);
                    if (estimate == Estimate.Max)
                    {
                        Assert.True(plan.TotalCost.Value == least, $"{label}, and the plan costs {plan.TotalCost.Value}");
                    }

                    solved++;
                    limited += maxLength is null ? 0 : 1;
                }
            }
        }

        // The generator still makes worlds that try each rule.
        Assert.True(solved > 1_000, $"{solved} solved");
        Assert.True(impossible > 1_000, $"{impossible} impossible");
        Assert.True(limited > 500, $"{limited} with a length limit");
        Assert.True(skipping > 100, $"{skipping} where a step was skipped");
    }

    private static readonly string[] Objects = ["a", "b", "c"];

    // Every state the operators can reach from the start, with the least number of steps to it.
    private static Dictionary<State, int> Reachable(ForwardWorld world)
    {
        var depths = new Dictionary<State, int> { [world.Start] = 0 };
        var queue = new Queue<State>([world.Start]);
        while (queue.TryDequeue(out var from))
        {
            foreach (var (to, _) in AllMoves(world, from))
            {
                if (depths.TryAdd(to, depths[from] + 1))
                {
                    queue.Enqueue(to);
                }
            }
        }

        return depths;
    }

    // A small world for the limit test. Most operators delete what they need, so the worlds keep
    // things in places and have limits to state. Half the goals are taken from a reachable state, so
    // that enough of them have a plan.
    private static ForwardWorld LimitWorld(Draw random)
    {
        (string Name, int Arity)[] predicates = [("p", 1), ("q", 1), ("r", 2)];
        string Atom(IReadOnlyList<string> terms)
        {
            var (name, arity) = predicates[random.Below(predicates.Length)];
            return $"{name}({string.Join(',', Enumerable.Range(0, arity).Select(_ => random.Pick(terms)))})";
        }

        var start = string.Join(' ', Enumerable.Range(0, 2 + random.Below(3)).Select(_ => Atom(Objects)));
        var operators = new List<OperatorSchema>();
        var operatorCount = 2 + random.Below(3);
        for (var number = 0; number < operatorCount; number++)
        {
            var needs = Enumerable.Range(0, 1 + random.Below(2)).Select(_ => Atom(["?x", "?y", "a"])).ToList();
            var bound = Variables.Where(v => needs.Any(need => need.Contains(v, StringComparison.Ordinal))).ToList();
            operators.Add(Op(
                string.Join(' ', bound.Prepend($"Op{number}")),
                string.Join(' ', needs),
                Atom([.. bound, "a", "b"]),
                string.Join(' ', needs.Where(_ => random.Percent(75))),
                1));
        }

        var world = ForwardWorld.Of(start, operators, "s");
        var goal = Enumerable.Range(0, 1 + random.Below(3)).Select(_ => Atom([.. Objects, "?z"])).ToList();
        if (random.Percent(50))
        {
            var states = Reachable(world).Keys.ToList();
            var held = states[random.Below(states.Count)].Facts.Select(static fact => fact.ToString().Replace(" ", "", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .ToList();
            goal = [.. Enumerable.Range(0, 1 + random.Below(3)).Select(_ => random.Pick(held))];
        }

        return world with { Goal = Goal.Of(Facts(string.Join(' ', goal.Distinct()))) };
    }

    // Random limits, each with the least count that is true in every one of the states. The patterns
    // share only the key, as registration requires. The counting is the test's own.
    private static List<Limit> TrueLimits(Draw random, IReadOnlyCollection<State> states)
    {
        var key = new Variable("k");
        var limits = new List<Limit>();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var keyed = random.Percent(50);
            var fresh = 0;
            var patterns = new List<Fact>();
            for (var remaining = random.Below(2); remaining >= 0; remaining--)
            {
                var (name, arity) = Predicates[random.Below(3)];
                if (keyed && arity == 0)
                {
                    continue;
                }

                var keyAt = random.Below(Math.Max(arity, 1));
                patterns.Add(new Fact(name, [.. Enumerable.Range(0, arity).Select(at =>
                    keyed && at == keyAt ? key
                    : random.Percent(30) ? Constant.Of(random.Pick(Objects))
                    : (Term)new Variable($"f{fresh++}"))]));
            }

            if (patterns.Count == 0)
            {
                continue;
            }

            var count = 0;
            foreach (var state in states)
            {
                var matched = patterns.SelectMany(pattern => state.Match(pattern, Substitution.Empty)
                    .Select(found => (Key: keyed ? found.Bindings.Walk(key) : null, found.Fact)));
                count = Math.Max(
                    count,
                    matched.Distinct().GroupBy(static match => match.Key).Select(static group => group.Count())
                        .DefaultIfEmpty().Max());
            }

            limits.Add(new Limit(Math.Max(count, 1), keyed ? [key] : [], patterns));
        }

        return limits;
    }

    // A true limit only removes search: forward gives the same least cost or the same "impossible"
    // with and without it, and backward never calls a goal impossible that has a plan.
    [Fact]
    public void TrueLimitsChangeNoAnswer()
    {
        int solvable = 0, impossible = 0, provedByLimits = 0;
        for (var seed = 0; seed < 2_000; seed++)
        {
            var random = new Draw(unchecked((ulong)seed * 0x9E37_79B9_7F4A_7C15) | 1);
            var plain = LimitWorld(random);
            if (plain.Goal.IsSatisfiedBy(plain.Start, out _))
            {
                continue;
            }

            var depths = Reachable(plain);
            var limits = TrueLimits(random, depths.Keys);
            var limited = plain with { Schemas = SchemaSet.Create(plain.Schemas.Schemas, limits).Value };
            var label = $"world {seed}, {string.Join("; ", limits)}";
            var holding = depths.Keys.Where(state => plain.Goal.IsSatisfiedBy(state, out _)).ToList();
            var hasPlan = holding.Count > 0;

            static (double? Cost, PlanningFailureKind? Kind) Answer(Result<PlanningSuccess, PlanningFailure> outcome) =>
                outcome.IsSuccess ? (outcome.Value.Plan.TotalCost.Value, null) : (null, outcome.Error.Kind);

            var without = Answer(plain.Plan(Forward));
            Assert.True(without == Answer(limited.Plan(Forward)), label);
            Assert.True((without.Cost is not null) == hasPlan, label);

            // Without a length limit some searches reject candidates without end and create no node.
            var options = Fixtures.TestOptions.Backward with { MaxIterations = 300, MaxPlanLength = 5 };
            var with = limited.Plan(options);
            var exhausted = !with.IsSuccess && with.Error.Kind == PlanningFailureKind.SearchExhausted;
            if (holding.Any(state => depths[state] <= 5))
            {
                solvable++;
                Assert.False(exhausted, label);
            }
            else
            {
                impossible++;
                var bare = plain.Plan(options);
                if (exhausted && (bare.IsSuccess || bare.Error.Kind != PlanningFailureKind.SearchExhausted))
                {
                    provedByLimits++;
                }
            }

            if (with.IsSuccess)
            {
                Assert.True(with.Value.Plan.Validate(plain.Start).IsValid, label);
            }
            else
            {
                Assert.True(with.Error.Kind != PlanningFailureKind.LimitBroken, label);
            }
        }

        // Otherwise the limits did nothing and the test shows nothing.
        var summary = $"{solvable} solvable, {impossible} impossible, {provedByLimits} proved by limits";
        TestContext.Current.TestOutputHelper?.WriteLine(summary);
        Assert.True(solvable > 150 && impossible > 300 && provedByLimits > 20, summary);
    }

    [Fact]
    public void TheOrderOfTheStartFactsChangesNothing()
    {
        for (var seed = 0; seed < 1_500; seed++)
        {
            var world = RandomWorld(seed);
            var first = world.Plan(Forward);
            var second = (world with { Start = State.From(world.Start.Facts.Reverse()) }).Plan(Forward);

            Assert.True(first.Counts() == second.Counts(), $"world {seed}");
            Assert.True(first.IsSuccess == second.IsSuccess, $"world {seed}");
            if (first.IsSuccess)
            {
                Assert.Equal(first.Steps(), second.Steps());
            }
        }
    }
}
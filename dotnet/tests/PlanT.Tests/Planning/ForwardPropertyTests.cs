using System.Linq;

using PlanT.Operators;
using PlanT.Planning;
using PlanT.Planning.Forward;
using PlanT.States;
using PlanT.Terms;
using PlanT.Unification;

using Xunit;

using static PlanT.Tests.Planning.ForwardWorld;

namespace PlanT.Tests.Planning;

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
                    from.Apply(Grounded(schema.DeleteList), Grounded(schema.AddList)),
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
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

using Planter.Goals;
using Planter.Numbers;
using Planter.Operators;
using Planter.Planning;
using Planter.Planning.Forward;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

using static Planter.Tests.Planning.ForwardWorld;

namespace Planter.Tests.Planning;

/// <summary>
/// Forward progression with comparisons and sums (design "Numbers" and "Models That Compute"),
/// written in the notation of <see cref="ForwardWorld"/> with numbers:
/// "hp(?e,?h-3) ammo(?a) ?a&gt;=1".
/// </summary>
public partial class ForwardNumbersTests
{
    // A sign directly after an operand joins it to the next one.
    [GeneratedRegex("(?<=[^+-])([+-])")]
    private static partial Regex Signs();

    private static bool IsNumber(string text) => text[0] == '-' || char.IsAsciiDigit(text[0]);

    private static Number NumberOf(string text) => text.Contains('.', StringComparison.Ordinal)
        ? Number.Of(double.Parse(text, CultureInfo.InvariantCulture))
        : Number.Of(long.Parse(text, CultureInfo.InvariantCulture));

    private static Operand OperandOf(string text) =>
        text.StartsWith('?') ? new Variable(text[1..]) : NumberOf(text);

    private static Expression ExpressionOf(string text)
    {
        var parts = Signs().Split(text);
        var sum = Expression.Of(OperandOf(parts[0]));
        for (var i = 1; i < parts.Length; i += 2)
        {
            sum = sum.Then(parts[i] == "+" ? Sign.Plus : Sign.Minus, OperandOf(parts[i + 1]));
        }

        return sum;
    }

    private static EffectArgument ArgumentOf(string text) =>
        text[0] == '?' || IsNumber(text) ? ExpressionOf(text) : TermOf(text);

    private static Effect EffectOf(string text)
    {
        var open = text.IndexOf('(', StringComparison.Ordinal);
        return open < 0
            ? Effect.Of(text)
            : Effect.Of(text[..open], [.. text[(open + 1)..^1].Split(',').Select(ArgumentOf)]);
    }

    private static Comparison ComparisonOf(string text)
    {
        var at = text.AsSpan().IndexOfAny('<', '>');
        var orEqual = text[at + 1] == '=';
        var relation = (text[at], orEqual) switch
        {
            ('<', false) => Relation.Less,
            ('<', true) => Relation.AtMost,
            (_, false) => Relation.Greater,
            _ => Relation.AtLeast,
        };
        return new Comparison(
            ExpressionOf(text[..at]), relation, ExpressionOf(text[(at + (orEqual ? 2 : 1))..]));
    }

    private static string[] Items(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static Fact Plain(string text)
    {
        var open = text.IndexOf('(', StringComparison.Ordinal);
        return open < 0
            ? new Fact(text)
            : new Fact(text[..open], [.. text[(open + 1)..^1].Split(',').Select(
                static argument => IsNumber(argument)
                    ? NumberOf(argument).Constant
                    : TermOf(argument))]);
    }

    private static Fact[] PlainFacts(string text) => [.. Items(text).Select(Plain)];

    // The facts, then the comparisons.
    private static (Fact[] Facts, Comparison[] Comparisons) Conditions(string text)
    {
        static bool Compares(string item) => item.Contains('<', StringComparison.Ordinal)
            || item.Contains('>', StringComparison.Ordinal);

        return (
            [.. Items(text).Where(static item => !Compares(item)).Select(Plain)],
            [.. Items(text).Where(Compares).Select(ComparisonOf)]);
    }

    private static OperatorSchema NumOp(string head, string needs, string adds, string deletes, double cost = 1)
    {
        var parts = Items(head);
        var (facts, comparisons) = Conditions(needs);
        return new OperatorSchema(
            parts[0],
            [.. parts.Skip(1).Select(static parameter => new Variable(parameter[1..]))],
            facts,
            [],
            PlainFacts(deletes),
            new StaticCost(new Cost(cost)))
            .WithComparisons(comparisons)
            .WithAddList(Items(adds).Select(EffectOf));
    }

    private static ForwardWorld NumWorld(string start, IEnumerable<OperatorSchema> operators, string goal)
    {
        var (conditions, comparisons) = Conditions(goal);
        var schemas = SchemaSet.Create(operators);
        Assert.True(schemas.IsSuccess);
        return new ForwardWorld(
            State.From(PlainFacts(start).Select(Ground)),
            schemas.Value,
            Goal.WithComparisons(conditions, comparisons));
    }

    private static OperatorSchema Collect() => NumOp("Collect", "coins(?n)", "coins(?n+1)", "coins(?n)");

    private static OperatorSchema Shoot() => NumOp(
        "Shoot ?e", "hp(?e,?h) ammo(?a) ?a>=1", "hp(?e,?h-3) ammo(?a-1)", "hp(?e,?h) ammo(?a)");

    private static void AssertExhausted(ForwardWorld world)
    {
        foreach (var options in new[] { Forward, ForwardFast })
        {
            Assert.Equal(PlanningFailureKind.SearchExhausted, world.Plan(options).Failure().Kind);
        }
    }

    private static string[] Repeat(string step, int count) => [.. Enumerable.Repeat(step, count)];

    // --- Models that compute --------------------------------------------------------------------

    [Fact]
    public void ACounterWithoutALimitIsCountedUp()
    {
        var world = NumWorld("coins(0)", [Collect()], "coins(?n) ?n>=3");

        foreach (var options in new[] { Forward, ForwardFast })
        {
            var outcome = world.Plan(options);
            Assert.Equal(Repeat("Collect", 3), outcome.Steps());
            Assert.Equal((3, 4), outcome.Counts());
            Assert.Equal(3, outcome.Diagnostics().GroundSteps);
        }
    }

    [Fact]
    public void TheStepLimitCanEndTheSearch()
    {
        var world = NumWorld("coins(0)", [Collect()], "coins(?n) ?n>=100");

        var outcome = world.Plan(Forward with { MaxGroundSteps = 50 });
        Assert.Equal(PlanningFailureKind.GroundStepLimitReached, outcome.Failure().Kind);
        Assert.Equal(50, outcome.Diagnostics().GroundSteps);
        Assert.Equal((0, 1), outcome.Counts());

        outcome = world.Plan(Forward with { MaxGroundSteps = 100 });
        Assert.Equal(100, outcome.Steps().Length);
        Assert.Equal(100, outcome.Diagnostics().GroundSteps);
    }

    [Fact]
    public void AStepThatNeedsNothingIsMadeWhenNoFactHolds()
    {
        var make = NumOp("Make", "", "c(0)", "");
        var raise = NumOp("Inc", "c(?n) ?n<5", "c(?n+1)", "c(?n)");
        var world = NumWorld("", [make, raise], "c(?n) ?n>=2");

        foreach (var options in new[] { Forward, ForwardFast })
        {
            Assert.Equal(["Make", "Inc", "Inc"], world.Plan(options).Steps());
        }
    }

    [Fact]
    public void AGoalWithAFalseComparisonOfNumbersEndsBeforeSetup()
    {
        var walk = NumOp("Walk", "coins(?n)", "walked", "");
        foreach (var schema in new[] { Collect(), walk })
        {
            foreach (var goal in new[] { "1>2", "coins(?n) ?n>=3 1>2" })
            {
                var world = NumWorld("coins(0)", [schema], goal);
                foreach (var options in new[] { Forward, ForwardFast })
                {
                    var outcome = world.Plan(options);
                    Assert.Equal(PlanningFailureKind.SearchExhausted, outcome.Failure().Kind);
                    Assert.Equal((0, 0), outcome.Counts());
                    Assert.Equal(0, outcome.Diagnostics().GroundSteps);
                }
            }
        }

        var holds = NumWorld("coins(0)", [Collect()], "coins(?n) ?n>=1 2>1");
        Assert.Equal(["Collect"], holds.Plan(Forward).Steps());
    }

    [Fact]
    public void AGoalThatNothingCanChangeIsExhaustedAtOnce()
    {
        var world = NumWorld("hpMe(10) coins(0)", [Collect()], "hpMe(?h) ?h<5");

        AssertExhausted(world);
        var outcome = world.Plan(Forward);
        Assert.Equal((0, 1), outcome.Counts());
        Assert.Equal(0, outcome.Diagnostics().GroundSteps);
    }

    [Fact]
    public void ABoundedCounterExhaustsAnImpossibleGoal()
    {
        var up = NumOp("Up", "c(?n) ?n<5", "c(?n+1)", "c(?n)");
        var down = NumOp("Down", "c(?n) ?n>0", "c(?n-1)", "c(?n)");

        AssertExhausted(NumWorld("c(2)", [up, down], "c(?n) ?n>5"));
    }

    [Fact]
    public void AGoalFurtherThanTheEstimateLooksIsStillReachedAtLeastCost()
    {
        var bundle = NumOp("Bundle", "coins(?n)", "coins(?n+100)", "coins(?n)", 99);
        var world = NumWorld("coins(0)", [Collect(), bundle], "coins(?n) ?n>=30");

        foreach (var cutOff in new[] { 1, 5, 20 })
        {
            var outcome = world.PlanTuned(Forward, Estimate.Max, Tuning.Default with { CutOff = cutOff });
            Assert.Equal(30, outcome.Success().Plan.TotalCost.Value);
        }

        var far = NumWorld("coins(0)", [Collect()], "coins(?n) ?n>=1100");
        Assert.Equal(1_100, far.Plan(Forward).Steps().Length);
    }

    [Fact]
    public void DamageAndAmmunitionAreCountedTogether()
    {
        var world = NumWorld("hp(goblin,7) hp(troll,3) ammo(4)", [Shoot()], "hp(goblin,?h) ?h<=0");

        var outcome = world.Plan(Forward);
        Assert.Equal(Repeat("Shoot goblin", 3), outcome.Steps());
        var plan = outcome.Success().Plan;
        Assert.True(plan.Validate(world.Start).IsValid);
        var trace = plan.Simulate(world.Start);
        Assert.True(trace.IsSuccess);
        foreach (var fact in PlainFacts("hp(goblin,-2) hp(troll,3) ammo(1)"))
        {
            Assert.Contains(Ground(fact), trace.Value.Final.Facts);
        }

        AssertExhausted(NumWorld("hp(goblin,7) ammo(2)", [Shoot()], "hp(goblin,?h) ?h<=0"));
    }

    [Fact]
    public void AGoalNeedsOneBindingForItsFactsAndComparisons()
    {
        var world = NumWorld(
            "hp(crate,0) hp(goblin,3) enemy(goblin) ammo(1)", [Shoot()], "hp(?e,?h) ?h<=0 enemy(?e)");

        Assert.Equal(["Shoot goblin"], world.Plan(Forward).Steps());
    }

    [Fact]
    public void AStepWhoseSumGivesNoNumberDoesNotExist()
    {
        var add = NumOp("Add", "count(?n)", "count(?n+1)", "count(?n)");
        var world = NumWorld("count(9223372036854775806)", [add], "count(?n) ?n<0");
        AssertExhausted(world);

        // Only the step to the largest integer.
        Assert.Equal(1, world.Plan(Forward).Diagnostics().GroundSteps);

        var statue = NumWorld("hp(statue,none) ammo(9)", [Shoot()], "hp(statue,?h) ?h<=0");
        AssertExhausted(statue);
        Assert.Equal(0, statue.Plan(Forward).Diagnostics().GroundSteps);
    }

    [Fact]
    public void AnIntegerAndADoubleMakeDifferentFacts()
    {
        var chip = NumOp("Chip", "hp(?h)", "hp(?h-1.0)", "hp(?h)");

        Assert.Equal(["Chip"], NumWorld("hp(4)", [chip], "hp(3.0)").Plan(Forward).Steps());
        var outcome = NumWorld("hp(4)", [chip], "hp(3)").Plan(Forward with { MaxIterations = 20 });
        Assert.Equal(PlanningFailureKind.IterationLimitReached, outcome.Failure().Kind);
    }

    [Fact]
    public void AddingNothingKeepsTheFact()
    {
        var touch = NumOp("Touch", "ammo(?a)", "ammo(?a-0) touched", "ammo(?a)");

        Assert.Equal(["Touch"], NumWorld("ammo(3)", [touch], "touched ammo(3)").Plan(Forward).Steps());
    }

    [Fact]
    public void AnUnboundParameterIsRefusedInAModelThatComputes()
    {
        var send = NumOp("Send ?to", "coins(?n)", "coins(?n+1) sent(?to)", "");

        var outcome = NumWorld("coins(0)", [send], "sent(a)").Plan(Forward);

        Assert.Equal("Send", outcome.Failure().Refusal!.Operator);
    }

    [Fact]
    public void CancellationEndsASearchWithoutAnEnd()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var world = NumWorld("coins(0)", [Collect()], "coins(?n) ?n<0");

        Assert.Equal(PlanningFailureKind.Cancelled, world.Plan(Forward, source.Token).Failure().Kind);
    }

    // --- Models that only compare ---------------------------------------------------------------

    [Fact]
    public void AModelThatOnlyComparesListsItsStepsFirst()
    {
        static OperatorSchema Fill() => NumOp("Fill ?s", "slot(?s) ?s>=4", "filled(?s)", "");
        const string Start = "slot(1) slot(2) slot(3) slot(4) slot(5)";

        var outcome = NumWorld(Start, [Fill()], "filled(?s) ?s>4").Plan(Forward);
        Assert.Equal(["Fill 5"], outcome.Steps());

        // A step that a comparison rules out does not count.
        Assert.Equal(2, outcome.Diagnostics().GroundSteps);

        outcome = NumWorld(Start, [Fill()], "filled(5)").Plan(Forward with { MaxGroundSteps = 1 });
        Assert.Equal(PlanningFailureKind.GroundStepLimitReached, outcome.Failure().Kind);
        Assert.Equal((0, 0), outcome.Counts());

        // No reached fact meets the goal, so no node is created.
        outcome = NumWorld(Start, [Fill()], "filled(?s) ?s<4").Plan(Forward);
        Assert.Equal(PlanningFailureKind.SearchExhausted, outcome.Failure().Kind);
        Assert.Equal((0, 0), outcome.Counts());
    }

    // --- Interchangeable objects ----------------------------------------------------------------

    [Fact]
    public void NumbersAreNotInterchangeableOnceSomethingCompares()
    {
        // Each slot can be freed and squeezed into; only one of them is large enough to enter.
        var free = NumOp("Free ?s", "slot(?s) full(?s)", "open(?s)", "full(?s)");
        var enter = NumOp("Enter", "open(?s) ?s>=4", "inside", "");
        var squeeze = NumOp("Squeeze", "open(?s)", "inside", "", 9);
        var world = NumWorld("slot(3) slot(5) full(3) full(5)", [free, enter, squeeze], "inside");

        Assert.Equal(["Free 5", "Enter"], world.Plan(Forward).Steps());
    }

    [Fact]
    public void AStepDeletesAFactThatWasNotMetWhenTheStepWasMade()
    {
        var raise = NumOp("Raise", "c(?n) ?n<3", "c(?n+1)", "c(?n) flag");
        var mark = NumOp("Mark", "c(0)", "flag", "");

        AssertExhausted(NumWorld("c(0)", [raise, mark], "c(2) flag"));
    }

    private static ForwardWorld PayForTrees(bool byName)
    {
        var fell = NumOp("Fell ?t", "tree(?t) wood(?w)", "wood(?w+1)", "tree(?t) wood(?w)");
        if (byName)
        {
            fell = Priced(fell, static (arguments, _) => arguments.At(0).KnownValue!.ToString() == "t9" ? 1 : 2);
        }

        return NumWorld($"{Many("tree", 10)} wood(0)", [fell], "wood(?w) ?w>=2");
    }

    [Fact]
    public void ACostFunctionWithAParameterTurnsGroupsOffInAModelThatComputes()
    {
        var grouped = PayForTrees(byName: false);
        var outcome = grouped.Plan(Forward);
        var without = grouped.PlanWithoutAlike(Forward, Estimate.Max);
        Assert.True(outcome.Counts().Created < without.Counts().Created);

        var priced = PayForTrees(byName: true);
        outcome = priced.Plan(Forward);
        Assert.Equal(3, outcome.Success().Plan.TotalCost.Value);
        Assert.Equal(priced.PlanWithoutAlike(Forward, Estimate.Max).Counts(), outcome.Counts());
    }

    // --- Generated worlds against an exhaustive search ------------------------------------------

    // xorshift64*, seeded by the world's number, so that a failure names a world to run again.
    private sealed class Draw(int seed)
    {
        private ulong _state = unchecked((ulong)seed * 0x9E37_79B9_7F4A_7C15) | 1;

        public int Below(int limit)
        {
            _state ^= _state >> 12;
            _state ^= _state << 25;
            _state ^= _state >> 27;
            return (int)((unchecked(_state * 0x2545_F491_4F6C_DD1D) >> 33) % (ulong)limit);
        }

        public bool Percent(int chance) => Below(100) < chance;

        public T Pick<T>(IReadOnlyList<T> from) => from[Below(from.Count)];
    }

    private static readonly (string Fact, string Variable)[] Numbered =
        [("c(?a)", "?a"), ("d(?b)", "?b"), ("hp(?m,?h)", "?h")];

    // A small world in which constant limits hold every number that changes, so its states are
    // finite. m0 and m1 hold the same facts in most worlds, and nothing names them.
    private static ForwardWorld RandomNumbers(int seed)
    {
        var random = new Draw(seed);
        var isDouble = random.Percent(15);
        string Step(int n) => $"{n}{(isDouble ? ".5" : "")}";
        var start = new List<string>
        {
            $"c({random.Below(4)})",
            $"d({random.Below(3)})",
            $"hp(m0,{1 + random.Below(3)})",
        };
        start.Add(start[2].Replace("m0", "m1", StringComparison.Ordinal));
        if (random.Percent(30))
        {
            start.Add($"hp(m1,{random.Below(4)})");
        }

        if (random.Percent(40))
        {
            start.Add("on");
        }

        if (random.Percent(10))
        {
            start.Add("c(none)");
        }

        var operators = new List<OperatorSchema>();
        var operatorCount = 2 + random.Below(3);
        for (var number = 0; number < operatorCount; number++)
        {
            List<string> needs = [];
            List<string> adds = [];
            List<string> deletes = [];
            var head = $"Op{number}";
            foreach (var (fact, variable) in Numbered)
            {
                if (!random.Percent(45))
                {
                    continue;
                }

                needs.Add(fact);
                if (random.Percent(70))
                {
                    var by = Step(random.Below(3));

                    // Limits in the direction it moves.
                    var (sign, limit) = random.Percent(50)
                        ? ('+', $"{variable}<{1 + random.Below(5)}")
                        : ('-', $"{variable}>{random.Below(3)}");
                    adds.Add(fact.Replace(variable, $"{variable}{sign}{by}", StringComparison.Ordinal));
                    needs.Add(limit);
                }

                if (random.Percent(80))
                {
                    deletes.Add(fact);
                }

                if (variable == "?h" && random.Percent(50))
                {
                    head += " ?m";
                    if (random.Percent(50))
                    {
                        adds.Add("tag(?m)");
                    }
                }
            }

            if (needs.Contains("c(?a)") && needs.Contains("d(?b)"))
            {
                if (random.Percent(40))
                {
                    needs.Add("?a+?b<=5");
                    needs.Add("?a+?b>=-5");
                    adds.Add("d(?a+?b)");
                }

                if (random.Percent(30))
                {
                    needs.Add("?a>=?b");
                }
            }

            if (random.Percent(30))
            {
                needs.Add("on");
            }

            switch (random.Below(10))
            {
                case <= 2:
                    adds.Add("on");
                    break;
                case <= 4:
                    deletes.Add("on");
                    break;
            }

            if (random.Percent(10))
            {
                adds.Add("d(1)");
            }

            var price = new double[] { 0, 1, 1, 2, 3 }[random.Below(5)];
            var schema = NumOp(
                head, string.Join(' ', needs), string.Join(' ', adds), string.Join(' ', deletes), price);
            operators.Add(random.Percent(10)
                ? Priced(schema, static (arguments, _) =>
                    Enumerable.Range(0, arguments.Count)
                        .Sum(i => arguments.At(i).KnownValue!.ToString()!.Sum(static c => (int)c)) % 4)
                : schema);
        }

        return NumWorld(string.Join(' ', start), operators, RandomGoal(random));
    }

    private static string RandomGoal(Draw random)
    {
        List<string> goal = [];
        foreach (var (fact, variable) in new[] { ("c(?x)", "?x"), ("d(?y)", "?y"), ("hp(?z,?g)", "?g") })
        {
            if (random.Percent(45))
            {
                goal.Add(fact);
                var relation = random.Pick<string>(["<", "<=", ">", ">="]);
                goal.Add($"{variable}{relation}{random.Below(6)}");
            }
        }

        if (goal.Count == 0 || random.Percent(25))
        {
            goal.Add(random.Pick<string>(["on", "tag(?z)", "tag(m1)"]));
        }

        if (goal.Contains("c(?x)") && goal.Contains("d(?y)"))
        {
            goal.Add(random.Pick<string>(["?x>?y", "?x+?y>=6", "?x<=?y-1"]));
        }

        return string.Join(' ', goal);
    }

    // Every step that exists in the state, with the state after it and its cost.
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
                Constant? ValueOf(Variable variable) => binding.Walk(variable) as Constant;

                GroundFact? Added(Effect effect)
                {
                    if (effect is FactEffect plain)
                    {
                        return Ground(binding.Apply(plain.Fact));
                    }

                    var arguments = ((ComputedFact)effect).Arguments.Select(argument => argument is TermArgument term
                        ? binding.Apply(term.Term) as Constant
                        : ((SumArgument)argument).Sum.Evaluate(ValueOf)?.Constant).ToArray();
                    return arguments.Contains(null) ? null : new GroundFact(effect.Functor, [.. arguments!]);
                }

                var adds = schema.AddList.Select(Added).ToArray();
                if (adds.Contains(null) || !schema.Comparisons.All(comparison => comparison.Holds(ValueOf)))
                {
                    continue;
                }

                var parameters = new StepArguments(schema.Parameters.Select(p => (p, ValueOf(p))));
                moves.Add((
                    from.Apply(schema.DeleteList.Select(fact => Ground(binding.Apply(fact))).ToArray(), adds!),
                    schema.Cost.Evaluate(parameters, world.Start).Value));
            }
        }

        return moves;
    }

    // The least cost of reaching the goal within maxLength steps, or null when it cannot be reached.
    // False when the world has more states than this search lists.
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
    public void GeneratedWorldsWithNumbersAgreeWithAnExhaustiveSearch()
    {
        int solved = 0, impossible = 0, computing = 0, cut = 0;
        for (var seed = 0; seed < 4_000; seed++)
        {
            var world = RandomNumbers(seed);
            if (world.Goal.IsSatisfiedBy(world.Start, out _))
            {
                continue;
            }

            var maxLength = new int?[] { null, null, 2, 4 }[seed % 4];
            if (!TryExhaustive(world, maxLength, out var least))
            {
                continue;
            }

            computing += world.Schemas.Schemas.Any(static schema => schema.Computes) ? 1 : 0;
            foreach (var (strategyOptions, estimate) in new[] { (Forward, Estimate.Max), (ForwardFast, Estimate.Sum) })
            {
                var options = strategyOptions with { MaxPlanLength = maxLength };
                var full = world.Plan(options);
                var outcomes = new List<Result<PlanningSuccess, PlanningFailure>>
                {
                    world.PlanWithoutAlike(options, estimate),
                };
                foreach (var cutOff in new[] { 1, 5, 50 })
                {
                    outcomes.Add(world.PlanTuned(options, estimate, Tuning.Default with { CutOff = cutOff }));
                }

                cut += outcomes[1].Counts() != full.Counts() ? 1 : 0;
                outcomes.Add(full);
                foreach (var found in outcomes)
                {
                    var label = $"world {seed}, {estimate}, least {least?.ToString(CultureInfo.InvariantCulture) ?? "none"}";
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
                    if (estimate == Estimate.Max)
                    {
                        Assert.True(plan.TotalCost.Value == least, $"{label}, and the plan costs {plan.TotalCost.Value}");
                    }

                    solved++;
                }
            }
        }

        // The generator still makes worlds that try each rule.
        Assert.True(solved > 1_000, $"{solved} solved");
        Assert.True(impossible > 1_000, $"{impossible} impossible");
        Assert.True(computing > 1_000, $"{computing} that compute");
        Assert.True(cut > 100, $"{cut} where the cut-off mattered");
    }

    [Fact]
    public void TheOrderOfTheStartFactsChangesNothingWithNumbers()
    {
        for (var seed = 0; seed < 1_000; seed++)
        {
            var world = RandomNumbers(seed);
            var first = world.Plan(Forward);
            var second = (world with { Start = State.From(world.Start.Facts.Reverse()) }).Plan(Forward);

            Assert.True(first.Counts() == second.Counts(), $"world {seed}");
            Assert.True(first.Diagnostics().GroundSteps == second.Diagnostics().GroundSteps, $"world {seed}");
            Assert.True(first.IsSuccess == second.IsSuccess, $"world {seed}");
            if (first.IsSuccess)
            {
                Assert.Equal(first.Steps(), second.Steps());
            }
        }
    }
}
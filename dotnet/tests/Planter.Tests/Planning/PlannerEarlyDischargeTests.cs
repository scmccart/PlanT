using System.Collections.Immutable;
using System.Linq;
using System.Threading;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// A partial discharge branch that no completion can save is abandoned (planner design,
/// "Abandoning a branch early"): the three reasons, the reason reported, the branch's place among
/// the created nodes, and a comparison of the walk with a plain one that completes every branch and
/// checks it afterwards.
/// </summary>
public class PlannerEarlyDischargeTests
{
    private static readonly Variable U = new("u");
    private static readonly Variable X = new("x");
    private static readonly Variable Y = new("y");
    private static readonly Constant A = Constant.Of("a");

    // --- each reason, alone ---

    [Fact]
    public void ADeleteIdenticalToAConditionKeptEarlierAbandonsTheBranchThatBindsIt()
    {
        // d(a) is walked before h(a) and nothing supplies it, so it is kept. The delete d(?x) only
        // becomes identical to it once supplying h(a) binds ?x to a.
        var log = Regress(
            Schema("Op", adds: [new Fact("g"), new Fact("h", X)], deletes: [new Fact("d", X)], X),
            open: [new Fact("d", A), new Fact("h", A)]);

        Assert.Equal(["no DeletesNeeded d(a)", "child open=[d(a), h(a)]"], log);
    }

    [Fact]
    public void ADeleteIdenticalToAnUnvisitedConditionNothingSuppliesAbandonsTheWholeRegress()
    {
        var log = Regress(
            Schema("Op", adds: [new Fact("g"), new Fact("a"), new Fact("b")], deletes: [new Fact("z")]),
            open: [new Fact("a"), new Fact("b"), new Fact("z")]);

        Assert.Equal(["no DeletesNeeded z"], log);
    }

    [Fact]
    public void AViolatedConstraintOfTheParentAbandonsTheBranchThatBindsIt()
    {
        var log = Regress(
            Schema("Op", adds: [new Fact("g", X), new Fact("h", X)], deletes: [], X),
            open: [new Fact("h", A)],
            selected: new Fact("g", U),
            nogoods: [new Nogood(new Fact("n", U), new Fact("n", A))]);

        Assert.Equal(["no ViolatesConstraint n(a)", "child open=[h(a)]"], log);
    }

    // --- a condition that can still be supplied, and the place of a rejection ---

    [Fact]
    public void ADeletedConditionThatCanStillBeSuppliedDoesNotStopTheWalk()
    {
        // p(a) is deleted and added back. Only the choices that keep it are abandoned, and each
        // rejection stands between the children around it in walk order.
        var log = Regress(
            Schema("Op", adds: [new Fact("g"), new Fact("a"), new Fact("p", A)], deletes: [new Fact("p", A)]),
            open: [new Fact("a"), new Fact("p", A)]);

        Assert.Equal(
            [
                "child open=[]",
                "no DeletesNeeded p(a)",
                "child open=[a]",
                "no DeletesNeeded p(a)",
            ],
            log);
    }

    // --- which reason ---

    [Fact]
    public void AnIdenticalDeleteIsReportedBeforeAViolatedConstraint()
    {
        var log = Regress(
            Schema("Op", adds: [new Fact("g", X)], deletes: [new Fact("z")], X),
            open: [new Fact("z")],
            selected: new Fact("g", A),
            nogoods: [new Nogood(new Fact("n"), new Fact("n"))]);

        Assert.Equal(["no DeletesNeeded z"], log);
    }

    [Theory]
    [InlineData("z1", "z2")]
    [InlineData("z2", "z1")]
    public void TheReasonTakesTheDeletesInDeleteListOrder(string first, string second)
    {
        // z1 is open and z2 protected, so the node's own order would always give z1.
        var log = Regress(
            Schema("Op", adds: [new Fact("g")], deletes: [new Fact(first), new Fact(second)]),
            open: [new Fact("z1")],
            protectedConditions: [new Fact("z2")]);

        Assert.Equal([$"no DeletesNeeded {first}"], log);
    }

    // --- through Planner.Plan ---

    [Fact]
    public void TwoPartsThatShareADeletedFactGiveOneRejection()
    {
        var schemas = Schemas(Schema(
            "Build",
            adds: [new Fact("part", Constant.Of("p01")), new Fact("part", Constant.Of("p02"))],
            deletes: [new Fact("site")]));
        var goal = Goal.Of(
            new Fact("site"), new Fact("part", Constant.Of("p01")), new Fact("part", Constant.Of("p02")));
        var events = new List<SearchEvent>();

        var result = Planner.Plan(
            State.From([new GroundFact("site")]),
            schemas,
            goal,
            TestOptions.Backward with
            {
                Strategy = PlanningStrategy.Backward with { MaxSelectionRevisits = 0 },
                Observer = events.Add,
            },
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
        var rejection = Assert.Single(events.OfType<CandidateRejected>());
        Assert.Equal(new OperatorCandidate("Build"), rejection.Candidate);
        Assert.Equal(new DeletesNeeded(new Fact("site")), rejection.Reason);
    }

    [Fact]
    public void CancellingOnAnAbandonedBranchStopsBeforeTheNextEventOrNode()
    {
        var schemas = Schemas(Schema(
            "Op", adds: [new Fact("g"), new Fact("a"), new Fact("p", A)], deletes: [new Fact("p", A)]));
        var goal = Goal.Of(new Fact("g"), new Fact("a"), new Fact("p", A));

        var full = new List<SearchEvent>();
        Planner.Plan(
            State.Empty, schemas, goal, TestOptions.Backward with { Observer = full.Add }, TestContext.Current.CancellationToken);
        var first = full.FindIndex(static searchEvent => searchEvent is CandidateRejected);
        Assert.True(first >= 0);
        Assert.Contains(full.Skip(first + 1), static searchEvent => searchEvent is NodeCreated);

        using var source = new CancellationTokenSource();
        var events = new List<SearchEvent>();
        var options = TestOptions.Backward with
        {
            Observer = searchEvent =>
            {
                events.Add(searchEvent);
                if (searchEvent is CandidateRejected)
                {
                    source.Cancel();
                }
            },
        };

        var result = Planner.Plan(State.Empty, schemas, goal, options, source.Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.Cancelled, result.Error.Kind);
        Assert.Equal(first + 1, events.Count);
        Assert.IsType<CandidateRejected>(events[^1]);
        Assert.Equal(events.OfType<NodeCreated>().Count(), result.Error.Diagnostics.NodesCreated);
    }

    // --- the walk against a plain one ---

    /// <summary>
    /// On random small regresses, the complete branches the walk yields are, in order, those of a
    /// plain walk that completes every branch and only then applies the identical-delete check and
    /// the check of the parent's nogoods. The seed is fixed.
    /// </summary>
    [Fact]
    public void TheWalkYieldsTheSameCompleteBranchesAsAPlainWalkCheckedAfterwards()
    {
        var random = new Random(20261227);
        var tally = new Tally();

        for (var trial = 0; trial < 20_000; trial++)
        {
            var schema = Schema(
                "Op",
                adds: RandomFacts(random, [X, Y], 1, 4),
                deletes: RandomFacts(random, [X, Y], 0, 2),
                X,
                Y);
            var open = ImmutableList.CreateRange(RandomFacts(random, [U, X], 0, 4));
            var protectedConditions = ImmutableList.CreateRange(RandomFacts(random, [U, X], 0, 2));
            var nogoods = ImmutableList.CreateRange(Enumerable.Range(0, random.Next(3)).Select(_ => new Nogood(
                RandomFact(random, [U, Y]), RandomFact(random, [U, Y]))));
            var theta = random.Next(3) == 0
                ? Unifier.Unify(Pick(random, [U, X, Y]), Pick(random, [A, U, X]), Substitution.Empty)!
                : Substitution.Empty;

            var conditions = open.AddRange(protectedConditions);
            var order = Enumerable.Range(0, conditions.Count).ToList();
            order.Sort((left, right) =>
            {
                // Open conditions first, then protected ones, each in canonical order.
                var group = (left >= open.Count).CompareTo(right >= open.Count);
                return group != 0 ? group : ConditionOrder.CompareConditions(conditions[left], conditions[right]);
            });

            var expected = PlainWalk(order, 0, schema, conditions, theta, [], tally)
                .Where(branch => !IsRuledOut(branch, schema, conditions, nogoods))
                .ToList();

            var walked = Planner.EnumerateDischarges(order, schema, theta, open, protectedConditions, nogoods).ToList();
            var actual = walked.OfType<Planner.DischargeBranch>().ToList();
            tally.DeletesNeeded += walked.OfType<Planner.DeletesNeededBranch>().Count();
            tally.ViolatesConstraint += walked.OfType<Planner.ViolatesConstraintBranch>().Count();

            Assert.True(expected.Count == actual.Count, $"trial {trial}: {expected.Count} branches, got {actual.Count}");
            for (var i = 0; i < expected.Count; i++)
            {
                Assert.True(expected[i].Theta.Equals(actual[i].Theta), $"trial {trial}, branch {i}: substitution");
                Assert.True(
                    expected[i].Discharged.SequenceEqual(actual[i].Discharged),
                    $"trial {trial}, branch {i}: discharged");
            }

            tally.Survivors += actual.Count;
        }

        // The generator must reach each case often, or the comparison shows nothing.
        Assert.True(tally.Free > 1000, $"free discharges: {tally.Free}");
        Assert.True(tally.Binding > 1000, $"binding discharges: {tally.Binding}");
        Assert.True(tally.DeletesNeeded > 1000, $"abandoned for a delete: {tally.DeletesNeeded}");
        Assert.True(tally.ViolatesConstraint > 1000, $"abandoned for a constraint: {tally.ViolatesConstraint}");
        Assert.True(tally.Survivors > 1000, $"complete branches: {tally.Survivors}");
    }

    private sealed class Tally
    {
        public int Free { get; set; }

        public int Binding { get; set; }

        public int DeletesNeeded { get; set; }

        public int ViolatesConstraint { get; set; }

        public int Survivors { get; set; }
    }

    private static IEnumerable<(Substitution Theta, ImmutableList<int> Discharged)> PlainWalk(
        List<int> order,
        int walked,
        OperatorSchema schema,
        ImmutableList<Fact> conditions,
        Substitution theta,
        ImmutableList<int> discharged,
        Tally tally)
    {
        if (walked == order.Count)
        {
            return [(theta, discharged)];
        }

        var index = order[walked];
        var matches = schema.PlainAdds
            .Select(effect => Unifier.Unify(conditions[index], effect, theta))
            .OfType<Substitution>()
            .ToList();
        var choices = new List<(Substitution, ImmutableList<int>)>();
        if (matches.Any(theta.Equals))
        {
            tally.Free++;
            choices.Add((theta, discharged.Add(index)));
        }

        foreach (var binding in matches.Where(match => !match.Equals(theta)).Distinct())
        {
            tally.Binding++;
            choices.Add((binding, discharged.Add(index)));
        }

        choices.Add((theta, discharged));

        return choices.SelectMany(choice =>
            PlainWalk(order, walked + 1, schema, conditions, choice.Item1, choice.Item2, tally));
    }

    private static bool IsRuledOut(
        (Substitution Theta, ImmutableList<int> Discharged) branch,
        OperatorSchema schema,
        ImmutableList<Fact> conditions,
        ImmutableList<Nogood> nogoods)
    {
        bool Identical(Fact left, Fact right) => branch.Theta.Apply(left).Equals(branch.Theta.Apply(right));

        return schema.DeleteList.Any(deleted => Enumerable.Range(0, conditions.Count)
                .Any(index => !branch.Discharged.Contains(index) && Identical(deleted, conditions[index])))
            || nogoods.Any(nogood => Identical(nogood.Deleted, nogood.Needed));
    }

    private static Term Pick(Random random, Term[] terms) => terms[random.Next(terms.Length)];

    private static Fact RandomFact(Random random, Variable[] variables)
    {
        Term[] terms = [A, Constant.Of("b"), .. variables];
        return random.Next(5) switch
        {
            0 => new Fact("z"),
            1 or 2 => new Fact("p", Pick(random, terms)),
            _ => new Fact("q", Pick(random, terms)),
        };
    }

    private static Fact[] RandomFacts(Random random, Variable[] variables, int min, int max) =>
        [.. Enumerable.Range(0, random.Next(min, max + 1)).Select(_ => RandomFact(random, variables))];

    // --- helpers ---

    private static OperatorSchema Schema(string name, Fact[] adds, Fact[] deletes, params Variable[] parameters) =>
        new(name, [.. parameters], preconditions: [], [.. adds], [.. deletes], new StaticCost(new Cost(1)));

    private static SchemaSet Schemas(params OperatorSchema[] schemas)
    {
        var result = SchemaSet.Create(schemas);
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    // One regress of `selected` through `schema`, as the children and rejections in the order the
    // move gave them.
    private static List<string> Regress(
        OperatorSchema schema,
        Fact[] open,
        Fact[]? protectedConditions = null,
        Fact? selected = null,
        Nogood[]? nogoods = null)
    {
        var condition = selected ?? new Fact("g");
        var node = new SearchNode(
            Open: [.. open.Prepend(condition)],
            Protected: [.. protectedConditions ?? []],
            Theta: Substitution.Empty,
            Plan: ImmutableList<OperatorSchema>.Empty,
            Nogoods: [.. nogoods ?? []],
            G: 0,
            Sequence: 0);
        var log = new List<string>();
        var options = TestOptions.Backward with
        {
            Observer = searchEvent =>
            {
                var reason = Assert.IsType<CandidateRejected>(searchEvent).Reason;
                log.Add(reason switch
                {
                    DeletesNeeded needed => $"no DeletesNeeded {needed.Fact}",
                    ViolatesConstraint violated => $"no ViolatesConstraint {violated.Fact}",
                    _ => reason.ToString()!,
                });
            },
        };

        Planner.RegressMove(
            node,
            condition,
            [.. open],
            State.Empty,
            Schemas(schema),
            options,
            reportPlanLengthBoundPruned: static () => { },
            child => log.Add($"child open=[{string.Join(", ", child.Open)}]"));

        return log;
    }
}
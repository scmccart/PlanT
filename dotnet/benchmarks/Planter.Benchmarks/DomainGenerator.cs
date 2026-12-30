using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

namespace Planter.Benchmarks;

/// <summary>
/// One synthetic domain from <see cref="DomainGenerator"/>: the ingredients a caller passes
/// straight to <c>SchemaSet.Create</c> and <see cref="Planner.Plan"/>, plus a per-domain
/// <see cref="SuggestedOptions"/> whose <see cref="PlannerOptions.MaxIterations"/> is set from an
/// actual measured solve of this exact domain (see <see cref="DomainGenerator"/>'s remarks) —
/// tight enough to be meaningful, generous enough (3x measured) to absorb ordinary machine noise.
/// </summary>
/// <param name="InitialState">The state the generated problem starts from.</param>
/// <param name="Schemas">The generated operator schemas; pass to <c>SchemaSet.Create</c> to validate.</param>
/// <param name="Goal">The goal the generated problem asks the planner to achieve.</param>
/// <param name="SuggestedOptions">A per-domain planner budget, sized from an actual solve of this domain.</param>
public sealed record GeneratedDomain(
    State InitialState,
    IReadOnlyList<OperatorSchema> Schemas,
    Goal Goal,
    PlannerOptions SuggestedOptions);

/// <summary>
/// <see cref="DomainGenerator.CandidateFanout"/>'s result: a <see cref="GeneratedDomain"/> plus the
/// declared per-candidate quality gradient a later ordering benchmark builds an
/// <see cref="IComparer{T}"/> from (see the method's remarks for why the gradient is exposed as
/// metadata here rather than threaded through the schema's own <see cref="ActionCost"/>).
/// </summary>
/// <param name="InitialState">The state the generated problem starts from.</param>
/// <param name="Schemas">The generated operator schemas; pass to <c>SchemaSet.Create</c> to validate.</param>
/// <param name="Goal">The goal the generated problem asks the planner to achieve.</param>
/// <param name="SuggestedOptions">A per-domain planner budget, sized from an actual solve of this domain.</param>
/// <param name="CandidatesInGradientOrder">
/// The <c>fanoutCandidate/1</c> ground facts, ordered from cheapest/best to priciest/worst per
/// <see cref="CandidateCosts"/> — build a nearest-first <see cref="PlannerOptions.CandidateOrdering"/>
/// comparer directly from this order.
/// </param>
/// <param name="CandidateCosts">
/// The declared cost of each entry in <see cref="CandidatesInGradientOrder"/>, index-aligned and
/// strictly increasing.
/// </param>
public sealed record CandidateFanoutDomain(
    State InitialState,
    IReadOnlyList<OperatorSchema> Schemas,
    Goal Goal,
    PlannerOptions SuggestedOptions,
    IReadOnlyList<GroundFact> CandidatesInGradientOrder,
    IReadOnlyList<double> CandidateCosts);

/// <summary>
/// Seeded, deterministic synthetic domain generators, one per Epic 09 scaling axis (fact count,
/// schema count, candidates per precondition, plan length). Every method takes an explicit
/// <see cref="System.Random"/> seed — never <see cref="System.Random.Shared"/>, never a
/// time-based default — so the exact same call always produces the exact same
/// <see cref="State"/>/schema/goal content, which the generator smoke tests
/// (<c>tests/Planter.Tests/DomainGeneratorTests.cs</c>) depend on directly. Generators live in this
/// benchmarks project only; the Epic 06 scenario corpus stays literal, hand-authored data and does
/// not depend on them (design decision 5, openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md).
/// </summary>
/// <remarks>
/// <para>
/// <b>Self-validating construction.</b> Every generator method builds its domain, then calls
/// <c>SchemaSet.Create</c> and <see cref="Planner.Plan"/> on it once, internally, before
/// returning — a generator that ever produced an invalid <c>SchemaSet</c> or an unsolvable domain
/// throws immediately (a generator bug is not something a caller should have to detect via a
/// vacuous benchmark timing), and the measured solve's <c>NodesExpanded</c> is what sizes
/// <see cref="GeneratedDomain.SuggestedOptions"/>. This mirrors the design's error-handling stance
/// that a benchmark erroring on a generated domain should fail loudly rather than report a
/// meaningless time.
/// </para>
/// <para>
/// <b>Why the candidate-fanout cost gradient is metadata, not an <see cref="ActionCost"/>.</b>
/// <see cref="PlannerOptions.CandidateOrdering"/> only ever reorders the ground-fact candidates
/// <see cref="State.Match(Planter.Terms.Fact, Planter.Unification.Substitution, System.Collections.Generic.IComparer{Planter.Terms.GroundFact})"/>
/// enumerates during a RESOLVE move (Planner.cs's Move 1) — resolving never touches the search's
/// accumulated cost, and a REGRESS move (Move 2) evaluates the chosen schema's
/// <see cref="ActionCost"/> against <c>thetaPrime</c> *before* any later resolve binds the
/// schema's own parameter to a specific candidate. So no single schema's cost can differ by which
/// ground fact eventually gets resolved to satisfy it — the fan-out axis's candidates really are
/// interchangeable in reported plan cost, by construction of this planner's regress-then-resolve,
/// cost-frozen-at-regress-time architecture. The "cost gradient" design decision 5 calls for is
/// therefore exposed as declared, seed-shuffled metadata (<see cref="CandidateFanoutDomain.CandidateCosts"/>)
/// for a later ordering benchmark to build a comparer from and measure against search effort
/// (nodes expanded / wall-clock) — not against reported cost, which stays uniform across
/// candidates on purpose.
/// </para>
/// </remarks>
public static class DomainGenerator
{
    private const int ProbeMaxIterations = 200_000;

    /// <summary>
    /// A domain isolating the fact-count axis: a fixed, tiny two-step solvable chain, buried in
    /// <paramref name="factCount"/> total facts of capacity-bounded "noise" spread across many
    /// distinct functors. Per-functor bucket size never grows with <paramref name="factCount"/> —
    /// only the number of distinct noise functors does — so a resolve against the real chain's own
    /// small bucket should cost the same whether the whole store holds 50 facts or 5,000; if
    /// resolve cost ever regressed to scan the whole store instead of one bucket, this axis's
    /// timing would surface it immediately (the axis's whole purpose, per the design's scaling
    /// matrix).
    /// </summary>
    /// <param name="seed">Deterministic seed for the noise facts' generated values.</param>
    /// <param name="factCount">The total fact count, including the fixed two-fact solvable chain; must be at least 3.</param>
    public static GeneratedDomain FactCount(int seed, int factCount)
    {
        if (factCount < 3)
        {
            throw new ArgumentOutOfRangeException(
                nameof(factCount), factCount, "Fact count must be at least 3 - room for the fixed two-step solvable chain.");
        }

        var random = new Random(seed);

        var stage0 = new GroundFact("factCountStage0");
        var stage1 = new GroundFact("factCountStage1");
        var goalFact = new GroundFact("factCountGoalAchieved");

        var advance = new OperatorSchema(
            "FactCountAdvance",
            parameters: [],
            preconditions: [stage0],
            addList: [stage1],
            deleteList: []);

        var finish = new OperatorSchema(
            "FactCountFinish",
            parameters: [],
            preconditions: [stage1],
            addList: [goalFact],
            deleteList: []);

        const int bucketCapacity = 8;
        var noiseCount = factCount - 1; // stage0 is the other fact present up front; stage1/goalFact are not.
        var noiseFacts = new List<GroundFact>(noiseCount);
        for (var i = 0; i < noiseCount; i++)
        {
            var functor = $"noise{i / bucketCapacity}";
            var value = $"n{random.Next(int.MaxValue)}";
            noiseFacts.Add(new GroundFact(functor, Constant.Of(value)));
        }

        var initialState = State.From([stage0, .. noiseFacts]);
        var goal = Goal.Of(goalFact);
        IReadOnlyList<OperatorSchema> schemas = [advance, finish];

        return BuildDomain(initialState, schemas, goal, $"FactCount({factCount})");
    }

    /// <summary>
    /// A domain isolating the schema-count axis: one real schema achieving the goal from a single
    /// precondition, buried among <paramref name="schemaCount"/> - 1 decoy schemas whose add
    /// effects never unify with anything the search ever asks for. Plan length stays fixed at 1,
    /// so this axis's cost is regress-move fanout — probing every schema's add list per condition
    /// (Planner.cs's <c>foreach (var schema in schemas.Schemas)</c>) — rather than search depth.
    /// </summary>
    /// <param name="seed">Deterministic seed for the decoy schemas' generated names.</param>
    /// <param name="schemaCount">The total schema count, including the one real schema; must be at least 1.</param>
    public static GeneratedDomain SchemaCount(int seed, int schemaCount)
    {
        if (schemaCount < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(schemaCount), schemaCount, "Schema count must be at least 1 - room for the one real schema.");
        }

        var random = new Random(seed);

        var ready = new GroundFact("schemaCountReady");
        var goalFact = new GroundFact("schemaCountGoalAchieved");

        var achieve = new OperatorSchema(
            "SchemaCountAchieve",
            parameters: [],
            preconditions: [ready],
            addList: [goalFact],
            deleteList: []);

        var schemas = new List<OperatorSchema> { achieve };
        for (var i = 0; i < schemaCount - 1; i++)
        {
            var suffix = random.Next(int.MaxValue);
            schemas.Add(new OperatorSchema(
                $"SchemaCountDecoy{i}_{suffix}",
                parameters: [],
                preconditions: [],
                addList: [new GroundFact($"schemaCountDecoyEffect{i}_{suffix}")],
                deleteList: []));
        }

        var initialState = State.From([ready]);
        var goal = Goal.Of(goalFact);

        return BuildDomain(initialState, schemas, goal, $"SchemaCount({schemaCount})");
    }

    /// <summary>
    /// A domain isolating the candidate-fanout axis: <paramref name="candidateCount"/>
    /// interchangeable <c>fanoutCandidate/1</c> ground facts in the initial state, all matched by
    /// one schema's one precondition — a genuine RESOLVE-time fanout bucket, which is what makes
    /// <see cref="PlannerOptions.CandidateOrdering"/> (a resolve-only enumeration hint) capable of
    /// affecting this domain at all. See the type remarks for why the "cost gradient" design
    /// decision 5 calls for is exposed as declared metadata (<see cref="CandidateFanoutDomain.CandidateCosts"/>)
    /// rather than threaded through the schema's own cost.
    /// </summary>
    /// <param name="seed">Deterministic seed for the gradient's shuffled cost assignment.</param>
    /// <param name="candidateCount">The number of interchangeable candidate objects; must be at least 2.</param>
    public static CandidateFanoutDomain CandidateFanout(int seed, int candidateCount)
    {
        if (candidateCount < 2)
        {
            throw new ArgumentOutOfRangeException(
                nameof(candidateCount), candidateCount, "Candidate count must be at least 2 - fewer than that is not a fan-out.");
        }

        var random = new Random(seed);
        var obj = new Variable("obj");

        var candidateFacts = new List<GroundFact>(candidateCount);
        for (var i = 0; i < candidateCount; i++)
        {
            candidateFacts.Add(new GroundFact("fanoutCandidate", Constant.Of($"obj{i}")));
        }

        var goalFact = new GroundFact("fanoutGoalAchieved");

        var obtain = new OperatorSchema(
            "FanoutObtain",
            parameters: [obj],
            preconditions: [new Fact("fanoutCandidate", obj)],
            addList: [goalFact],
            deleteList: []);

        var initialState = State.From(candidateFacts);
        var goal = Goal.Of(goalFact);
        IReadOnlyList<OperatorSchema> schemas = [obtain];

        // Seed-shuffled so the gradient is not simply index order - a later benchmark's
        // nearest-first comparer has something non-trivial to sort.
        var shuffledOrder = Enumerable.Range(0, candidateCount).OrderBy(_ => random.Next()).ToList();
        IReadOnlyList<GroundFact> candidatesInGradientOrder = shuffledOrder.Select(i => candidateFacts[i]).ToList();
        IReadOnlyList<double> candidateCosts = Enumerable.Range(1, candidateCount).Select(static i => (double)i).ToList();

        var domain = BuildDomain(initialState, schemas, goal, $"CandidateFanout({candidateCount})");

        return new CandidateFanoutDomain(
            domain.InitialState,
            domain.Schemas,
            domain.Goal,
            domain.SuggestedOptions,
            candidatesInGradientOrder,
            candidateCosts);
    }

    /// <summary>
    /// A domain isolating the plan-length axis: a strict linear chain of exactly
    /// <paramref name="planLength"/> schemas, each achieving the next stage from the previous one,
    /// with no branching and no alternative schemas — where ADR-0001's accepted risk (the lifted
    /// heuristic's weakness as plans lengthen) should start to show up, if it does.
    /// </summary>
    /// <param name="seed">Deterministic seed for the chain's generated stage names.</param>
    /// <param name="planLength">The number of chained schema steps; must be at least 1.</param>
    public static GeneratedDomain PlanLength(int seed, int planLength)
    {
        if (planLength < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(planLength), planLength, "Plan length must be at least 1.");
        }

        var random = new Random(seed);

        var stageNames = new List<string>(planLength + 1);
        for (var i = 0; i <= planLength; i++)
        {
            stageNames.Add($"planLengthStage{i}_{random.Next(int.MaxValue)}");
        }

        var schemas = new List<OperatorSchema>(planLength);
        for (var i = 0; i < planLength; i++)
        {
            schemas.Add(new OperatorSchema(
                $"PlanLengthAdvance{i}",
                parameters: [],
                preconditions: [new GroundFact(stageNames[i])],
                addList: [new GroundFact(stageNames[i + 1])],
                deleteList: []));
        }

        var initialState = State.From([new GroundFact(stageNames[0])]);
        var goal = Goal.Of(new GroundFact(stageNames[planLength]));

        return BuildDomain(initialState, schemas, goal, $"PlanLength({planLength})");
    }

    private static GeneratedDomain BuildDomain(
        State initialState, IReadOnlyList<OperatorSchema> schemas, Goal goal, string domainLabel)
    {
        var schemaSetResult = SchemaSet.Create(schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                $"DomainGenerator produced an invalid SchemaSet for '{domainLabel}': " +
                string.Join("; ", schemaSetResult.Error.Select(static error => error.Message)));
        }

        var probe = Planner.Plan(
            initialState,
            schemaSetResult.Value,
            goal,
            new PlannerOptions { Strategy = PlanningStrategy.Backward, MaxIterations = ProbeMaxIterations });
        if (!probe.IsSuccess)
        {
            throw new InvalidOperationException(
                $"DomainGenerator produced an unsolvable domain for '{domainLabel}' " +
                $"(failure kind: {probe.Error.Kind}, nodes expanded: {probe.Error.Diagnostics.NodesExpanded}).");
        }

        var suggestedOptions = new PlannerOptions
        {
            Strategy = PlanningStrategy.Backward,
            MaxIterations = Math.Max(200, probe.Value.Diagnostics.NodesExpanded * 3),
        };

        return new GeneratedDomain(initialState, schemas, goal, suggestedOptions);
    }
}
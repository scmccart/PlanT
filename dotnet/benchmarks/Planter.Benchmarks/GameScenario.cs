using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

namespace Planter.Benchmarks;

/// <summary>
/// The Epic 09 game scenario (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md): a
/// ~40-schema, ~300-fact survival-agent domain with gather/craft/eat/shelter chains and genuine
/// cost trade-offs (cheap-but-plain vs. expensive-but-better alternatives for shelter, water, and
/// food). Consumable predicates are kept branch-exclusive across the four top-level branches
/// (wood/fiber for shelter, tinder for fire, hide/reed/water for water, berry/mushroom/flint+game
/// for food) so simultaneously-needed branches never collide in the clobber check — see
/// <c>corpus/FORMAT.md</c>'s authoring warning about goal-adjacent predicates
/// sharing a delete list. Most of the ~300 facts are inert <c>worldClutter</c> noise spread across
/// many functors so per-bucket resolve cost — not total store size — governs search effort,
/// mirroring <see cref="DomainGenerator.FactCount"/>'s own finding.
/// </summary>
/// <remarks>
/// This is the twin of <c>corpus/Domains/survival-agent.json</c> — both
/// describe the identical domain (same schema names, parameters, preconditions/effects, costs,
/// same fact set) and must change together, per the design's "behavior and speed are pinned by
/// the same domain." The fact set is built deterministically (fixed real-material counts, then a
/// fixed-seed noise generator using the same algorithm and seed the corpus file's content was
/// generated from) so this class reproduces the corpus file's fact set exactly rather than merely
/// approximately.
/// </remarks>
public static class GameScenario
{
    private const int NoiseSeed = 1;
    private const int NoiseBucketCapacity = 8;
    private const int TotalFactCount = 300;
    private const int RealInstancesPerMaterial = 5;
    private const int ProbeMaxIterations = 200_000;

    public static State InitialState { get; }

    public static IReadOnlyList<OperatorSchema> Schemas { get; }

    public static Goal Goal { get; } = Goals.Goal.Of(new GroundFact("campEstablished"));

    /// <summary>A per-call planner budget sized from an actual solve of this domain, mirroring <see cref="DomainGenerator"/>'s convention.</summary>
    public static PlannerOptions SuggestedOptions { get; }

    static GameScenario()
    {
        var facts = new List<GroundFact>();

        void AddInstances(string functor, int count)
        {
            for (var i = 1; i <= count; i++)
            {
                facts.Add(new GroundFact(functor, Constant.Of($"{functor}{i}")));
            }
        }

        // Real, branch-exclusive materials: shelter (wood, fiber), fire (tinder), water (hide,
        // reed, water), food (flint, game, berry, mushroom). Kept to a small bucket size (5 each)
        // deliberately — the fact-count axis already demonstrates that resolve cost tracks bucket
        // size, not store size, so padding these buckets would only inflate nodes expanded without
        // testing anything new; the ~300-fact target is met via inert noise below instead.
        AddInstances("wood", RealInstancesPerMaterial);
        AddInstances("fiber", RealInstancesPerMaterial);
        AddInstances("tinder", RealInstancesPerMaterial);
        AddInstances("hide", RealInstancesPerMaterial);
        AddInstances("reed", RealInstancesPerMaterial);
        AddInstances("flint", RealInstancesPerMaterial);
        AddInstances("water", RealInstancesPerMaterial);
        AddInstances("berry", RealInstancesPerMaterial);
        AddInstances("mushroom", RealInstancesPerMaterial);
        AddInstances("game", RealInstancesPerMaterial);

        // Inert world clutter, spread across many distinct functors so no single bucket grows -
        // pads the fact count to the design's ~300 without affecting search effort. Same seed and
        // algorithm the corpus file's noise facts were generated from.
        var random = new Random(NoiseSeed);
        var noiseNeeded = TotalFactCount - facts.Count;
        for (var i = 0; i < noiseNeeded; i++)
        {
            var functor = $"worldClutter{i / NoiseBucketCapacity}";
            facts.Add(new GroundFact(functor, Constant.Of($"n{random.Next(int.MaxValue)}")));
        }

        InitialState = State.From(facts);
        Schemas = BuildSchemas();

        var schemaSetResult = SchemaSet.Create(Schemas);
        if (!schemaSetResult.IsSuccess)
        {
            throw new InvalidOperationException(
                "GameScenario produced an invalid SchemaSet: "
                    + string.Join("; ", schemaSetResult.Error.Select(static error => error.Message)));
        }

        var probe = Planner.Plan(
            InitialState,
            schemaSetResult.Value,
            Goal,
            new PlannerOptions { Strategy = PlanningStrategy.Backward, MaxIterations = ProbeMaxIterations });
        if (!probe.IsSuccess)
        {
            throw new InvalidOperationException(
                $"GameScenario produced an unsolvable domain (failure kind: {probe.Error.Kind}, "
                    + $"nodes expanded: {probe.Error.Diagnostics.NodesExpanded}).");
        }

        SuggestedOptions = new PlannerOptions
        {
            Strategy = PlanningStrategy.Backward,
            MaxIterations = Math.Max(200, probe.Value.Diagnostics.NodesExpanded * 3),
        };
    }

    private static List<OperatorSchema> BuildSchemas()
    {
        var w = new Variable("w");
        var f = new Variable("f");
        var t = new Variable("t");
        var h = new Variable("h");
        var r = new Variable("r");
        var fl = new Variable("fl");
        var wtr = new Variable("wtr");
        var wtr2 = new Variable("wtr2");
        var b = new Variable("b");
        var m = new Variable("m");
        var g = new Variable("g");

        var schemas = new List<OperatorSchema>
        {
            // Gather (raw -> held), one per craft-consumed material, branch-exclusive predicates.
            new("GatherWood", [w], [new Fact("wood", w)], [new Fact("heldWood", w)], [new Fact("wood", w)], new StaticCost(new Cost(1))),
            new("GatherFiber", [f], [new Fact("fiber", f)], [new Fact("heldFiber", f)], [new Fact("fiber", f)], new StaticCost(new Cost(1))),
            new("GatherTinder", [t], [new Fact("tinder", t)], [new Fact("heldTinder", t)], [new Fact("tinder", t)], new StaticCost(new Cost(1))),
            new("GatherHide", [h], [new Fact("hide", h)], [new Fact("heldHide", h)], [new Fact("hide", h)], new StaticCost(new Cost(1))),
            new("GatherReed", [r], [new Fact("reed", r)], [new Fact("heldReed", r)], [new Fact("reed", r)], new StaticCost(new Cost(1))),
            new("GatherFlint", [fl], [new Fact("flint", fl)], [new Fact("heldFlint", fl)], [new Fact("flint", fl)], new StaticCost(new Cost(1))),

            // Shelter: two alternatives, a cost trade-off (sturdy vs. cheap-and-plain).
            new("BuildShelter", [w, f], [new Fact("heldWood", w), new Fact("heldFiber", f)], [new Fact("hasShelter")], [new Fact("heldWood", w), new Fact("heldFiber", f)], new StaticCost(new Cost(6))),
            new("BuildLeanto", [w], [new Fact("heldWood", w)], [new Fact("hasShelter")], [new Fact("heldWood", w)], new StaticCost(new Cost(3))),

            // Fire: single path.
            new("BuildFire", [t], [new Fact("heldTinder", t)], [new Fact("hasFire")], [new Fact("heldTinder", t)], new StaticCost(new Cost(2))),

            // Water: two alternatives - fetch raw (cheap) vs. craft-and-purify (expensive).
            new("FetchWater", [wtr], [new Fact("water", wtr)], [new Fact("hasWater")], [new Fact("water", wtr)], new StaticCost(new Cost(1))),
            new("CraftWaterskin", [h, r], [new Fact("heldHide", h), new Fact("heldReed", r)], [new Fact("hasWaterskin")], [new Fact("heldHide", h), new Fact("heldReed", r)], new StaticCost(new Cost(5))),
            new("FillWaterskin", [wtr2], [new Fact("hasWaterskin"), new Fact("water", wtr2)], [new Fact("heldWaterskinFull")], [new Fact("water", wtr2)], new StaticCost(new Cost(1))),
            new("PurifyWater", [], [new Fact("heldWaterskinFull"), new Fact("hasFire")], [new Fact("hasWater")], [new Fact("heldWaterskinFull")], new StaticCost(new Cost(3))),

            // Food: three alternatives - berries (cheap), cooked mushroom (medium), hunted-and-cooked meat (expensive).
            new("EatBerry", [b], [new Fact("berry", b)], [new Fact("hasFood")], [new Fact("berry", b)], new StaticCost(new Cost(1))),
            new("CookMushroom", [m], [new Fact("mushroom", m), new Fact("hasFire")], [new Fact("heldCookedMushroom")], [new Fact("mushroom", m)], new StaticCost(new Cost(2))),
            new("EatCookedMushroom", [], [new Fact("heldCookedMushroom")], [new Fact("hasFood")], [new Fact("heldCookedMushroom")], new StaticCost(new Cost(1))),
            new("CraftSpear", [fl], [new Fact("heldFlint", fl)], [new Fact("hasSpear")], [new Fact("heldFlint", fl)], new StaticCost(new Cost(4))),
            new("HuntGame", [g], [new Fact("hasSpear"), new Fact("game", g)], [new Fact("heldRawMeat")], [new Fact("game", g)], new StaticCost(new Cost(3))),
            new("CookMeat", [], [new Fact("heldRawMeat"), new Fact("hasFire")], [new Fact("heldCookedMeat")], [new Fact("heldRawMeat")], new StaticCost(new Cost(2))),
            new("EatCookedMeat", [], [new Fact("heldCookedMeat")], [new Fact("hasFood")], [new Fact("heldCookedMeat")], new StaticCost(new Cost(1))),

            // Top-level.
            new("EstablishCamp", [], [new Fact("hasShelter"), new Fact("hasFire"), new Fact("hasWater"), new Fact("hasFood")], [new Fact("campEstablished")], [], new StaticCost(new Cost(1))),
        };

        // Decoys: never selected by regress (their unique add fact is never an open condition), so
        // they pad schema count to the design's ~40 without affecting search effort or clobber risk
        // regardless of what they'd otherwise consume - matches DomainGenerator.SchemaCount's decoy
        // pattern (its own remarks explain why this is safe).
        string[] decoyNames =
        [
            "CraftComb", "CraftMat", "CraftCharm", "CraftCairn", "CraftLatrine", "CraftHat", "CraftSandals",
            "CraftNecklace", "CraftFlute", "CraftDrum", "CraftBlanket", "CraftLadder", "CraftLantern", "CraftCanoe",
            "CraftFishingRod", "CraftSnowshoes", "CraftWhistle", "CraftTinderbox", "CraftSundial",
        ];
        foreach (var name in decoyNames)
        {
            schemas.Add(new OperatorSchema(
                name, [], [], [new Fact($"has{name[5..]}")], [], new StaticCost(new Cost(1))));
        }

        return schemas;
    }
}
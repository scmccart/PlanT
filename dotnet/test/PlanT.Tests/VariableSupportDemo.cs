using System.Collections;
using static PlanT.Tests.KettleModel;

namespace PlanT.Tests;

/// <summary>
/// Comprehensive demonstration of the variable support enhancement.
/// Shows the before/after comparison and demonstrates the power of variables.
/// </summary>
public class VariableSupportDemo
{
    [Fact]
    public void Demo_BeforeVariables_RequiredManyConcreteOperators()
    {
        // BEFORE: Had to create concrete operators for every combination
        var fillKettle1 = Fill("kettle1");
        var fillKettle2 = Fill("kettle2");
        var fillKettle3 = Fill("kettle3");
        
        var lightBurner1 = Light("burner1");
        var lightBurner2 = Light("burner2");
        
        var boilKettle1OnBurner1 = Boil("kettle1", "burner1");
        var boilKettle1OnBurner2 = Boil("kettle1", "burner2");
        var boilKettle2OnBurner1 = Boil("kettle2", "burner1");
        var boilKettle2OnBurner2 = Boil("kettle2", "burner2");
        var boilKettle3OnBurner1 = Boil("kettle3", "burner1");
        var boilKettle3OnBurner2 = Boil("kettle3", "burner2");
        // ... many more combinations needed!

        var initialState = new IStructuralEquatable[]
        {
            Kettle(KettleState.Empty, "kettle1"),
            Kettle(KettleState.Empty, "kettle2"),
            Kettle(KettleState.Empty, "kettle3"),
            Burner(BurnerState.Off, "burner1"),
            Burner(BurnerState.Off, "burner2")
        };

        var goals = new IStructuralEquatable[] { Kettle(KettleState.Boiling, "kettle2") };

        var planner = new Planner(initialState, [
            fillKettle1, fillKettle2, fillKettle3,
            lightBurner1, lightBurner2,
            boilKettle1OnBurner1, boilKettle1OnBurner2,
            boilKettle2OnBurner1, boilKettle2OnBurner2,
            boilKettle3OnBurner1, boilKettle3OnBurner2
        ]);

        var plan = planner.Plan(goals);
        
        plan.ShouldNotBeEmpty();
        
        // Shows that the old way works but requires many concrete operators
        var operatorCount = 11; // Had to create 11 operators for just 3 kettles and 2 burners!
        operatorCount.ShouldBeGreaterThan(10);
    }

    [Fact]
    public void Demo_AfterVariables_OnlyThreeOperatorsNeeded()
    {
        // AFTER: With variables, only need 3 operators for any number of kettles/burners!
        var kettleVar = new Variable<string>("KETTLE");
        var burnerVar = new Variable<string>("BURNER");

        var fillAnyKettle = new Operator(
            "FillAny",
            [new KettlePattern(KettleState.Empty, kettleVar)],
            [new KettlePattern(KettleState.Filled, kettleVar)],
            [new KettlePattern(KettleState.Empty, kettleVar)]
        );

        var lightAnyBurner = new Operator(
            "LightAny",
            [new BurnerPattern(BurnerState.Off, burnerVar)],
            [new BurnerPattern(BurnerState.On, burnerVar)],
            [new BurnerPattern(BurnerState.Off, burnerVar)]
        );

        var boilAnyKettleOnAnyBurner = new Operator(
            "BoilAny",
            [new KettlePattern(KettleState.Filled, kettleVar), new BurnerPattern(BurnerState.On, burnerVar)],
            [new KettlePattern(KettleState.Boiling, kettleVar)],
            []
        );

        // Same initial state and goals
        var initialState = new IStructuralEquatable[]
        {
            Kettle(KettleState.Empty, "kettle1"),
            Kettle(KettleState.Empty, "kettle2"),
            Kettle(KettleState.Empty, "kettle3"),
            Burner(BurnerState.Off, "burner1"),
            Burner(BurnerState.Off, "burner2")
        };

        var goals = new IStructuralEquatable[] { Kettle(KettleState.Boiling, "kettle2") };

        // Only 3 operators needed regardless of how many kettles/burners!
        var planner = new Planner(initialState, [fillAnyKettle, lightAnyBurner, boilAnyKettleOnAnyBurner]);

        var plan = planner.Plan(goals);
        
        plan.ShouldNotBeEmpty();
        
        // Verify the variable operators were used
        var operatorNames = plan.SelectMany(step => step.Operators).Select(op => op.Name).ToList();
        operatorNames.ShouldContain("FillAny");
        operatorNames.ShouldContain("LightAny");
        operatorNames.ShouldContain("BoilAny");
        
        // Only 3 operator definitions needed vs 11+ in the concrete approach!
        var operatorDefinitions = 3;
        operatorDefinitions.ShouldBeLessThan(5);
    }

    [Fact]
    public void Demo_ScalabilityComparison_ShowsVariableAdvantage()
    {
        // Demonstrate scalability: Adding more resources
        
        // With concrete operators: Need N*M combinations
        // 5 kettles × 3 burners = 15 boil operators alone!
        // Plus 5 fill operators + 3 light operators = 23 total operators needed
        
        var kettleIds = new[] { "kettle1", "kettle2", "kettle3", "kettle4", "kettle5" };
        var burnerIds = new[] { "burner1", "burner2", "burner3" };
        
        var concreteOperators = new List<Operator>();
        
        // Fill operators (one per kettle)
        foreach (var kettleId in kettleIds)
        {
            concreteOperators.Add(Fill(kettleId));
        }
        
        // Light operators (one per burner)
        foreach (var burnerId in burnerIds)
        {
            concreteOperators.Add(Light(burnerId));
        }
        
        // Boil operators (every kettle × every burner combination)
        foreach (var kettleId in kettleIds)
        {
            foreach (var burnerId in burnerIds)
            {
                concreteOperators.Add(Boil(kettleId, burnerId));
            }
        }
        
        var concreteOperatorCount = concreteOperators.Count;
        concreteOperatorCount.ShouldBe(23); // 5 + 3 + (5×3) = 23 operators!
        
        // With variables: Still only need 3 operators!
        var kettleVar = new Variable<string>("KETTLE");
        var burnerVar = new Variable<string>("BURNER");

        var variableOperators = new[]
        {
            new Operator(
                "FillAny",
                [new KettlePattern(KettleState.Empty, kettleVar)],
                [new KettlePattern(KettleState.Filled, kettleVar)],
                [new KettlePattern(KettleState.Empty, kettleVar)]
            ),
            new Operator(
                "LightAny",
                [new BurnerPattern(BurnerState.Off, burnerVar)],
                [new BurnerPattern(BurnerState.On, burnerVar)],
                [new BurnerPattern(BurnerState.Off, burnerVar)]
            ),
            new Operator(
                "BoilAny",
                [new KettlePattern(KettleState.Filled, kettleVar), new BurnerPattern(BurnerState.On, burnerVar)],
                [new KettlePattern(KettleState.Boiling, kettleVar)],
                []
            )
        };
        
        var variableOperatorCount = variableOperators.Length;
        variableOperatorCount.ShouldBe(3); // Always 3, regardless of scale!
        
        // Variable approach is 7.7x more concise (23 vs 3)
        var efficiency = (double)concreteOperatorCount / variableOperatorCount;
        efficiency.ShouldBeGreaterThan(7.0);
    }

    [Fact]
    public void Demo_MixedApproach_BestOfBothWorlds()
    {
        // Demonstration: Mix concrete and variable operators
        // Use concrete operators for specific cases, variables for general cases
        
        var kettleVar = new Variable<string>("KETTLE");
        
        // Specific concrete operator for a special kettle
        var fillSpecialKettle = Fill("special_kettle");
        
        // General variable operator for regular kettles
        var fillAnyRegularKettle = new Operator(
            "FillRegular",
            [new KettlePattern(KettleState.Empty, kettleVar)],
            [new KettlePattern(KettleState.Filled, kettleVar)],
            [new KettlePattern(KettleState.Empty, kettleVar)]
        );
        
        var initialState = new IStructuralEquatable[]
        {
            Kettle(KettleState.Empty, "special_kettle"),
            Kettle(KettleState.Empty, "regular_kettle")
        };

        var planner = new Planner(initialState, [fillSpecialKettle, fillAnyRegularKettle]);

        // Can achieve either goal
        var specialGoal = new IStructuralEquatable[] { Kettle(KettleState.Filled, "special_kettle") };
        var regularGoal = new IStructuralEquatable[] { Kettle(KettleState.Filled, "regular_kettle") };

        var specialPlan = planner.Plan(specialGoal);
        var regularPlan = planner.Plan(regularGoal);

        specialPlan.ShouldNotBeEmpty();
        regularPlan.ShouldNotBeEmpty();
        
        // Verify correct operators were used
        specialPlan.First().Operators.ShouldContain(op => op.Name == "Fill");
        regularPlan.First().Operators.ShouldContain(op => op.Name == "FillRegular");
    }

    [Fact]
    public void Demo_VariableBinding_ShowsUnificationPower()
    {
        // Demonstrate the unification algorithm finding all valid bindings
        
        var kettleVar = new Variable<string>("KETTLE");
        var burnerVar = new Variable<string>("BURNER");
        
        var state = new State(new IStructuralEquatable[]
        {
            Kettle(KettleState.Filled, "kettle1"),
            Kettle(KettleState.Filled, "kettle2"),
            Kettle(KettleState.Empty, "kettle3"),
            Burner(BurnerState.On, "burner1"),
            Burner(BurnerState.On, "burner2"),
            Burner(BurnerState.Off, "burner3")
        });

        // Find all ways to match "filled kettle" and "on burner"
        var patterns = new IPattern[]
        {
            new KettlePattern(KettleState.Filled, kettleVar),
            new BurnerPattern(BurnerState.On, burnerVar)
        };

        var bindings = state.FindBindings(patterns).ToList();

        // Should find 4 combinations: (kettle1|kettle2) × (burner1|burner2)
        bindings.Count.ShouldBe(4);
        
        // Verify all expected combinations are found
        bindings.ShouldContain(b => b.GetValue(kettleVar) == "kettle1" && b.GetValue(burnerVar) == "burner1");
        bindings.ShouldContain(b => b.GetValue(kettleVar) == "kettle1" && b.GetValue(burnerVar) == "burner2");
        bindings.ShouldContain(b => b.GetValue(kettleVar) == "kettle2" && b.GetValue(burnerVar) == "burner1");
        bindings.ShouldContain(b => b.GetValue(kettleVar) == "kettle2" && b.GetValue(burnerVar) == "burner2");
        
        // This demonstrates the power of the unification algorithm!
        Console.WriteLine($"Found {bindings.Count} valid variable bindings:");
        foreach (var binding in bindings)
        {
            Console.WriteLine($"  {binding}");
        }
    }
}
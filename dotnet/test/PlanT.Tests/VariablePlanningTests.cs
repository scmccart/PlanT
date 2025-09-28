using System.Collections;
using System.Threading;
using System.Threading.Tasks;

using static PlanT.Tests.KettleModel;

namespace PlanT.Tests;

public class VariablePlanningTests
{
    [Fact]
    public void Planner_WithVariableOperators_CanPlanSimpleTask()
    {
        // Setup: Create variable-based operators
        var kettleVar = new Variable<string>("KETTLE");
        var fillAnyKettle = new Operator(
            "FillAny",
            [new KettlePattern(KettleState.Empty, kettleVar)],
            [new KettlePattern(KettleState.Filled, kettleVar)],
            [new KettlePattern(KettleState.Empty, kettleVar)]
        );

        // Initial state: empty kettle
        var initialState = new IStructuralEquatable[] { Kettle(KettleState.Empty, "kettle1") };

        // Goal: filled kettle
        var goals = new IStructuralEquatable[] { Kettle(KettleState.Filled, "kettle1") };

        var planner = new Planner(initialState, [fillAnyKettle]);

        // Act
        var plan = planner.Plan(goals);

        // Assert
        plan.ShouldNotBeEmpty();
        plan.First().Operators.ShouldContain(op => op.Name == "FillAny");
    }

    [Fact]
    public void Planner_WithMixedOperators_UsesAppropriatOperator()
    {
        // Setup: Mix concrete and variable operators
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

        // Initial state: empty kettle and off burner
        var initialState = new IStructuralEquatable[]
        {
            Kettle(KettleState.Empty, "kettle1"),
            Burner(BurnerState.Off, "burner1")
        };

        // Goal: boiling kettle
        var goals = new IStructuralEquatable[] { Kettle(KettleState.Boiling, "kettle1") };

        var planner = new Planner(initialState, [fillAnyKettle, lightAnyBurner, boilAnyKettleOnAnyBurner]);

        // Act
        var plan = planner.Plan(goals);

        // Assert
        plan.ShouldNotBeEmpty();

        // Should use the variable operators
        var operatorNames = plan.SelectMany(step => step.Operators).Select(op => op.Name).ToList();
        operatorNames.ShouldContain("FillAny");
        operatorNames.ShouldContain("LightAny");
        operatorNames.ShouldContain("BoilAny");
    }

    [Fact]
    public void Planner_WithMultipleKettles_ChoosesAnyKettle()
    {
        // Setup: Variable operator that can work with any kettle
        var kettleVar = new Variable<string>("KETTLE");
        var fillAnyKettle = new Operator(
            "FillAny",
            [new KettlePattern(KettleState.Empty, kettleVar)],
            [new KettlePattern(KettleState.Filled, kettleVar)],
            [new KettlePattern(KettleState.Empty, kettleVar)]
        );

        // Initial state: multiple empty kettles
        var initialState = new IStructuralEquatable[]
        {
            Kettle(KettleState.Empty, "kettle1"),
            Kettle(KettleState.Empty, "kettle2"),
            Kettle(KettleState.Empty, "kettle3")
        };

        // Goal: one filled kettle (any kettle)
        var goals = new IStructuralEquatable[] { Kettle(KettleState.Filled, "kettle2") };

        var planner = new Planner(initialState, [fillAnyKettle]);

        // Act
        var plan = planner.Plan(goals);

        // Assert
        plan.ShouldNotBeEmpty();
        plan.First().Operators.ShouldContain(op => op.Name == "FillAny");
    }

    [Fact]
    public void State_FindBindings_FindsAllValidBindings()
    {
        // Setup world state with multiple kettles and burners
        var state = new State(new IStructuralEquatable[]
        {
            Kettle(KettleState.Filled, "kettle1"),
            Kettle(KettleState.Empty, "kettle2"),
            Burner(BurnerState.On, "burner1"),
            Burner(BurnerState.Off, "burner2")
        });

        // Create patterns to match
        var kettleVar = new Variable<string>("KETTLE");
        var burnerVar = new Variable<string>("BURNER");
        var patterns = new IPattern[]
        {
            new KettlePattern(KettleState.Filled, kettleVar),
            new BurnerPattern(BurnerState.On, burnerVar)
        };

        // Act
        var bindings = state.FindBindings(patterns).ToList();

        // Assert
        bindings.ShouldNotBeEmpty();
        bindings.ShouldContain(binding =>
            binding.GetValue(kettleVar) == "kettle1" &&
            binding.GetValue(burnerVar) == "burner1");
    }

    [Fact]
    public void BackwardCompatibility_ConcretAndVariableOperators_WorkTogether()
    {
        // Setup: Mix concrete operators (old style) with variable operators (new style)
        var kettleVar = new Variable<string>("KETTLE");

        // Concrete operators (old style)
        var fillKettle1 = Fill("kettle1");
        var lightBurner1 = Light("burner1");

        // Variable operator (new style) with both variable and concrete patterns
        var boilAnyKettleOnAnyBurner = new Operator(
            "BoilAny",
            [new KettlePattern(KettleState.Filled, kettleVar), new ConcreteFact(Burner(BurnerState.On, "burner1"))],
            [new KettlePattern(KettleState.Boiling, kettleVar)],
            []
        );

        // Initial state
        var initialState = new IStructuralEquatable[]
        {
            Kettle(KettleState.Empty, "kettle1"),
            Burner(BurnerState.Off, "burner1")
        };

        // Goal: boiling kettle
        var goals = new IStructuralEquatable[] { Kettle(KettleState.Boiling, "kettle1") };

        var planner = new Planner(initialState, [fillKettle1, lightBurner1, boilAnyKettleOnAnyBurner]);

        // Act
        var plan = planner.Plan(goals);

        // Assert
        plan.ShouldNotBeEmpty();

        var operatorNames = plan.SelectMany(step => step.Operators).Select(op => op.Name).ToList();
        operatorNames.ShouldContain("Fill");       // Concrete operator
        operatorNames.ShouldContain("Light");      // Concrete operator  
        operatorNames.ShouldContain("BoilAny");    // Variable operator
    }

    [Fact]
    public async Task PlannerAsync_WithVariableOperators_CompletesPlan()
    {
        var kettleVar = new Variable<string>("KETTLE");
        var fillAnyKettle = new Operator(
            "FillAny",
            [new KettlePattern(KettleState.Empty, kettleVar)],
            [new KettlePattern(KettleState.Filled, kettleVar)],
            [new KettlePattern(KettleState.Empty, kettleVar)]
        );

        var initialState = new IStructuralEquatable[] { Kettle(KettleState.Empty, "kettle1") };
        var goals = new IStructuralEquatable[] { Kettle(KettleState.Filled, "kettle1") };

        var planner = new Planner(initialState, [fillAnyKettle]);

        var plan = await planner.PlanAsync(goals, cancellationToken: CancellationToken.None);

        plan.ShouldNotBeEmpty();
        plan.First().Operators.ShouldContain(op => op.Name == "FillAny");
    }

    [Fact]
    public void Planner_WithIterationLimit_ThrowsWhenGoalUnreachable()
    {
        var kettle = Kettle(KettleState.Empty, "kettle1");
        var noOp = new Operator(
            "NoOp",
            [new ConcreteFact(kettle)],
            [],
            []
        );

        var goals = new IStructuralEquatable[] { Kettle(KettleState.Filled, "kettle1") };
        var planner = new Planner([kettle], [noOp]);

        var options = PlannerOptions.Default with { MaxIterations = 1, TrackVisitedStates = false };

        options.TrackVisitedStates.ShouldBeFalse();

        Should.Throw<PlanningIterationLimitException>(() => planner.Plan(goals, options));
    }

    [Fact]
    public void Planner_DetectsLoop_WhenStateRepeats()
    {
        var kettle = Kettle(KettleState.Empty, "kettle1");
        var loopOperator = new Operator(
            "Loop",
            [new ConcreteFact(kettle)],
            [],
            []
        );

        var goals = new IStructuralEquatable[] { Kettle(KettleState.Filled, "kettle1") };
        var planner = new Planner([kettle], [loopOperator]);

        var options = PlannerOptions.Default with { MaxIterations = 5 };

        Should.Throw<PlanningLoopDetectedException>(() => planner.Plan(goals, options));
    }
}
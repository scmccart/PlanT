using System.Collections;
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
}

/// <summary>
/// Test pattern for burners that supports variables
/// </summary>
internal class BurnerPattern : IPattern
{
    private readonly BurnerState _state;
    private readonly object _burnerId; // Can be string or Variable<string>

    public BurnerPattern(BurnerState state, string burnerId)
    {
        _state = state;
        _burnerId = burnerId;
    }

    public BurnerPattern(BurnerState state, Variable<string> burnerId)
    {
        _state = state;
        _burnerId = burnerId;
    }

    public bool IsGround => _burnerId is string;

    public IEnumerable<Variable> GetVariables()
    {
        if (_burnerId is Variable<string> var)
            yield return var;
    }

    public IPattern Substitute(VariableBinding binding)
    {
        if (_burnerId is Variable<string> var && binding.IsBound(var))
        {
            var groundValue = binding.GetValue(var);
            // When the pattern becomes ground, return a ConcreteFact
            return new ConcreteFact(Burner(_state, groundValue));
        }
        return this;
    }

    public bool Matches(IStructuralEquatable fact, out VariableBinding binding)
    {
        binding = new VariableBinding();
        
        // Check if fact is a burner tuple
        if (fact.GetType() == typeof((BurnerState, string)))
        {
            var burner = ((BurnerState, string))fact;
            
            if (burner.Item1 != _state)
                return false;

            if (_burnerId is Variable<string> var)
            {
                return binding.TryBind(var, burner.Item2);
            }
            else if (_burnerId is string id)
            {
                return id == burner.Item2;
            }
        }
        
        return false;
    }

    public bool Equals(object? other, IEqualityComparer comparer)
    {
        return other is BurnerPattern bp && 
               _state == bp._state && 
               comparer.Equals(_burnerId, bp._burnerId);
    }

    public int GetHashCode(IEqualityComparer comparer)
    {
        return HashCode.Combine(_state, comparer.GetHashCode(_burnerId));
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj, EqualityComparer<object>.Default);
    }

    public override int GetHashCode()
    {
        return GetHashCode(EqualityComparer<object>.Default);
    }

    public override string ToString()
    {
        return $"Burner({_state}, {_burnerId})";
    }
}
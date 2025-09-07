using System.Collections;
using static PlanT.Tests.KettleModel;

namespace PlanT.Tests;

public class OperatorTests
{
    [Fact]
    public void Operator_WithConcreteFacts_IsGround()
    {
        var op = Fill("kettle1");
        
        op.IsGround.ShouldBeTrue();
    }

    [Fact]
    public void Operator_WithConcreteFacts_HasNoVariables()
    {
        var op = Fill("kettle1");
        
        op.GetVariables().ShouldBeEmpty();
    }

    [Fact]
    public void Operator_WithConcreteFacts_CanGetConcreteCollections()
    {
        var op = Fill("kettle1");
        
        op.ConcretePreconditions.ShouldContain(Kettle(KettleState.Empty, "kettle1"));
        op.ConcreteAddEffects.ShouldContain(Kettle(KettleState.Filled, "kettle1"));
        op.ConcreteRemoveEffects.ShouldContain(Kettle(KettleState.Empty, "kettle1"));
    }

    [Fact]
    public void Operator_WithPatterns_CanBeCreated()
    {
        var kettleVar = new Variable<string>("KETTLE");
        var emptyKettlePattern = new KettlePattern(KettleState.Empty, kettleVar);
        var filledKettlePattern = new KettlePattern(KettleState.Filled, kettleVar);

        var op = new Operator(
            "FillAny",
            [emptyKettlePattern],
            [filledKettlePattern],
            [emptyKettlePattern]
        );

        op.Name.ShouldBe("FillAny");
        op.IsGround.ShouldBeFalse();
        op.GetVariables().ShouldContain(kettleVar);
    }

    [Fact]
    public void Operator_WithVariables_Instantiate_ProducesGroundOperator()
    {
        var kettleVar = new Variable<string>("KETTLE");
        var emptyKettlePattern = new KettlePattern(KettleState.Empty, kettleVar);
        var filledKettlePattern = new KettlePattern(KettleState.Filled, kettleVar);

        var op = new Operator(
            "FillAny",
            [emptyKettlePattern],
            [filledKettlePattern],
            [emptyKettlePattern]
        );

        var binding = new VariableBinding();
        binding.TryBind(kettleVar, "kettle1");

        var groundOp = op.Instantiate(binding);

        groundOp.IsGround.ShouldBeTrue();
        groundOp.Name.ShouldBe("FillAny");
        groundOp.GetVariables().ShouldBeEmpty();
    }

    [Fact]
    public void Operator_NonGround_CannotGetConcreteCollections()
    {
        var kettleVar = new Variable<string>("KETTLE");
        var emptyKettlePattern = new KettlePattern(KettleState.Empty, kettleVar);

        var op = new Operator(
            "FillAny",
            [emptyKettlePattern],
            [emptyKettlePattern],
            [emptyKettlePattern]
        );

        Should.Throw<InvalidOperationException>(() => op.ConcretePreconditions);
        Should.Throw<InvalidOperationException>(() => op.ConcreteAddEffects);
        Should.Throw<InvalidOperationException>(() => op.ConcreteRemoveEffects);
    }

    [Fact]
    public void Operator_BackwardCompatibilityConstructor_WorksCorrectly()
    {
        var preconditions = new List<IStructuralEquatable> { Kettle(KettleState.Empty, "kettle1") };
        var addEffects = new List<IStructuralEquatable> { Kettle(KettleState.Filled, "kettle1") };
        var removeEffects = new List<IStructuralEquatable> { Kettle(KettleState.Empty, "kettle1") };

        var op = new Operator("Fill", preconditions, addEffects, removeEffects);

        op.IsGround.ShouldBeTrue();
        op.Name.ShouldBe("Fill");
        op.Preconditions.ShouldAllBe(p => p is ConcreteFact);
        op.AddEffects.ShouldAllBe(p => p is ConcreteFact);
        op.RemoveEffects.ShouldAllBe(p => p is ConcreteFact);
    }
}

/// <summary>
/// Test pattern for kettles that supports variables
/// </summary>
internal class KettlePattern : IPattern
{
    private readonly KettleState _state;
    private readonly object _kettleId; // Can be string or Variable<string>

    public KettlePattern(KettleState state, string kettleId)
    {
        _state = state;
        _kettleId = kettleId;
    }

    public KettlePattern(KettleState state, Variable<string> kettleId)
    {
        _state = state;
        _kettleId = kettleId;
    }

    public bool IsGround => _kettleId is string;

    public IEnumerable<Variable> GetVariables()
    {
        if (_kettleId is Variable<string> var)
            yield return var;
    }

    public IPattern Substitute(VariableBinding binding)
    {
        if (_kettleId is Variable<string> var && binding.IsBound(var))
        {
            var groundValue = binding.GetValue(var);
            // When the pattern becomes ground, return a ConcreteFact
            return new ConcreteFact(Kettle(_state, groundValue));
        }
        return this;
    }

    public bool Matches(IStructuralEquatable fact, out VariableBinding binding)
    {
        binding = new VariableBinding();
        
        // Check if fact is a kettle tuple
        if (fact.GetType() == typeof((KettleState, string)))
        {
            var kettle = ((KettleState, string))fact;
            
            if (kettle.Item1 != _state)
                return false;

            if (_kettleId is Variable<string> var)
            {
                return binding.TryBind(var, kettle.Item2);
            }
            else if (_kettleId is string id)
            {
                return id == kettle.Item2;
            }
        }
        
        return false;
    }

    public bool Equals(object? other, IEqualityComparer comparer)
    {
        return other is KettlePattern kp && 
               _state == kp._state && 
               comparer.Equals(_kettleId, kp._kettleId);
    }

    public int GetHashCode(IEqualityComparer comparer)
    {
        return HashCode.Combine(_state, comparer.GetHashCode(_kettleId));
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
        return $"Kettle({_state}, {_kettleId})";
    }
}
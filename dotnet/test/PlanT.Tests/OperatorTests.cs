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
/// Generic test pattern that supports variables for any state-based entity
/// </summary>
internal class Pattern<TState, TFact> : IPattern
    where TState : struct, Enum
    where TFact : IStructuralEquatable
{
    private readonly TState _state;
    private readonly object _entityId; // Can be string or Variable<string>
    private readonly Func<TState, string, TFact> _factConstructor;

    public Pattern(TState state, string entityId, Func<TState, string, TFact> factConstructor)
    {
        _state = state;
        _entityId = entityId;
        _factConstructor = factConstructor;
    }

    public Pattern(TState state, Variable<string> entityId, Func<TState, string, TFact> factConstructor)
    {
        _state = state;
        _entityId = entityId;
        _factConstructor = factConstructor;
    }

    public bool IsGround => _entityId is string;

    public IEnumerable<Variable> GetVariables()
    {
        if (_entityId is Variable<string> var)
            yield return var;
    }

    public IPattern Substitute(VariableBinding binding)
    {
        if (_entityId is Variable<string> var && binding.IsBound(var))
        {
            var groundValue = binding.GetValue(var);
            // When the pattern becomes ground, return a ConcreteFact
            return new ConcreteFact(_factConstructor(_state, groundValue));
        }
        return this;
    }

    public bool Matches(IStructuralEquatable fact, out VariableBinding binding)
    {
        binding = new VariableBinding();
        
        // Check if fact matches our expected type
        if (fact.GetType() == typeof((TState, string)))
        {
            var (factState, factId) = ((TState, string))fact;
            
            if (!factState.Equals(_state))
                return false;

            if (_entityId is Variable<string> var)
            {
                return binding.TryBind(var, factId);
            }
            else if (_entityId is string id)
            {
                return id == factId;
            }
        }
        
        return false;
    }

    public bool Equals(object? other, IEqualityComparer comparer)
    {
        return other is Pattern<TState, TFact> pattern && 
               _state.Equals(pattern._state) && 
               comparer.Equals(_entityId, pattern._entityId);
    }

    public int GetHashCode(IEqualityComparer comparer)
    {
        return HashCode.Combine(_state, comparer.GetHashCode(_entityId));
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
        return $"{typeof(TFact).Name}({_state}, {_entityId})";
    }
}

/// <summary>
/// Convenience type alias for kettle patterns
/// </summary>
internal class KettlePattern : Pattern<KettleState, (KettleState, string)>
{
    public KettlePattern(KettleState state, string kettleId) 
        : base(state, kettleId, Kettle) { }

    public KettlePattern(KettleState state, Variable<string> kettleId) 
        : base(state, kettleId, Kettle) { }
}
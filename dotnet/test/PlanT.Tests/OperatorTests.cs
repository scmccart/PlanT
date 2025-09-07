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
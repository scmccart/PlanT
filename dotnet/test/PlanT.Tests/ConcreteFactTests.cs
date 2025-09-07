using static PlanT.Tests.KettleModel;

namespace PlanT.Tests;

public class ConcreteFactTests
{
    [Fact]
    public void ConcreteFact_IsGround_ReturnsTrue()
    {
        var fact = Kettle(KettleState.Empty, "kettle1");
        var pattern = new ConcreteFact(fact);
        
        pattern.IsGround.ShouldBeTrue();
    }

    [Fact]
    public void ConcreteFact_GetVariables_ReturnsEmpty()
    {
        var fact = Kettle(KettleState.Empty, "kettle1");
        var pattern = new ConcreteFact(fact);
        
        pattern.GetVariables().ShouldBeEmpty();
    }

    [Fact]
    public void ConcreteFact_Substitute_ReturnsSelf()
    {
        var fact = Kettle(KettleState.Empty, "kettle1");
        var pattern = new ConcreteFact(fact);
        var binding = new VariableBinding();
        
        var result = pattern.Substitute(binding);
        
        result.ShouldBeSameAs(pattern);
    }

    [Fact]
    public void ConcreteFact_Matches_SameFact_ReturnsTrue()
    {
        var fact = Kettle(KettleState.Empty, "kettle1");
        var pattern = new ConcreteFact(fact);
        
        var matches = pattern.Matches(fact, out var binding);
        
        matches.ShouldBeTrue();
        binding.Count.ShouldBe(0);
    }

    [Fact]
    public void ConcreteFact_Matches_DifferentFact_ReturnsFalse()
    {
        var fact1 = Kettle(KettleState.Empty, "kettle1");
        var fact2 = Kettle(KettleState.Filled, "kettle1");
        var pattern = new ConcreteFact(fact1);
        
        var matches = pattern.Matches(fact2, out var binding);
        
        matches.ShouldBeFalse();
    }

    [Fact]
    public void ConcreteFact_Equals_SameFact_ReturnsTrue()
    {
        var fact = Kettle(KettleState.Empty, "kettle1");
        var pattern1 = new ConcreteFact(fact);
        var pattern2 = new ConcreteFact(fact);
        
        pattern1.Equals(pattern2).ShouldBeTrue();
        pattern1.GetHashCode().ShouldBe(pattern2.GetHashCode());
    }

    [Fact]
    public void ConcreteFact_Equals_DifferentFact_ReturnsFalse()
    {
        var fact1 = Kettle(KettleState.Empty, "kettle1");
        var fact2 = Kettle(KettleState.Filled, "kettle1");
        var pattern1 = new ConcreteFact(fact1);
        var pattern2 = new ConcreteFact(fact2);
        
        pattern1.Equals(pattern2).ShouldBeFalse();
    }

    [Fact]
    public void ConcreteFact_ToString_ReturnsFactString()
    {
        var fact = Kettle(KettleState.Empty, "kettle1");
        var pattern = new ConcreteFact(fact);
        
        pattern.ToString().ShouldBe(fact.ToString());
    }

    [Fact]
    public void ConcreteFact_Fact_ReturnsUnderlyingFact()
    {
        var fact = Kettle(KettleState.Empty, "kettle1");
        var pattern = new ConcreteFact(fact);
        
        pattern.Fact.ShouldBe(fact);
    }
}
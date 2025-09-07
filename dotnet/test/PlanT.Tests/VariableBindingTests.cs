namespace PlanT.Tests;

public class VariableBindingTests
{
    [Fact]
    public void TryBind_NewVariable_ReturnsTrue()
    {
        var binding = new VariableBinding();
        var variable = new Variable<string>("TEST");
        
        var result = binding.TryBind(variable, "value");
        
        result.ShouldBeTrue();
        binding.IsBound(variable).ShouldBeTrue();
        binding.GetValue(variable).ShouldBe("value");
    }

    [Fact]
    public void TryBind_SameVariableSameValue_ReturnsTrue()
    {
        var binding = new VariableBinding();
        var variable = new Variable<string>("TEST");
        
        binding.TryBind(variable, "value").ShouldBeTrue();
        binding.TryBind(variable, "value").ShouldBeTrue();
    }

    [Fact]
    public void TryBind_SameVariableDifferentValue_ReturnsFalse()
    {
        var binding = new VariableBinding();
        var variable = new Variable<string>("TEST");
        
        binding.TryBind(variable, "value1").ShouldBeTrue();
        binding.TryBind(variable, "value2").ShouldBeFalse();
    }

    [Fact]
    public void GetValue_UnboundVariable_ThrowsException()
    {
        var binding = new VariableBinding();
        var variable = new Variable<string>("TEST");
        
        Should.Throw<InvalidOperationException>(() => binding.GetValue(variable))
            .Message.ShouldContain("Variable 'TEST' is not bound");
    }

    [Fact]
    public void IsBound_BoundVariable_ReturnsTrue()
    {
        var binding = new VariableBinding();
        var variable = new Variable<string>("TEST");
        
        binding.TryBind(variable, "value");
        binding.IsBound(variable).ShouldBeTrue();
    }

    [Fact]
    public void IsBound_UnboundVariable_ReturnsFalse()
    {
        var binding = new VariableBinding();
        var variable = new Variable<string>("TEST");
        
        binding.IsBound(variable).ShouldBeFalse();
    }

    [Fact]
    public void BoundVariables_ReturnsAllBoundVariables()
    {
        var binding = new VariableBinding();
        var var1 = new Variable<string>("VAR1");
        var var2 = new Variable<int>("VAR2");
        
        binding.TryBind(var1, "value");
        binding.TryBind(var2, 42);
        
        binding.BoundVariables.ShouldContain(var1);
        binding.BoundVariables.ShouldContain(var2);
        binding.Count.ShouldBe(2);
    }

    [Fact]
    public void Merge_NoConflicts_ReturnsmergedBinding()
    {
        var binding1 = new VariableBinding();
        var binding2 = new VariableBinding();
        var var1 = new Variable<string>("VAR1");
        var var2 = new Variable<int>("VAR2");
        
        binding1.TryBind(var1, "value1");
        binding2.TryBind(var2, 42);
        
        var merged = binding1.Merge(binding2);
        
        merged.ShouldNotBeNull();
        merged.GetValue(var1).ShouldBe("value1");
        merged.GetValue(var2).ShouldBe(42);
    }

    [Fact]
    public void Merge_SameVariableSameValue_ReturnsmergedBinding()
    {
        var binding1 = new VariableBinding();
        var binding2 = new VariableBinding();
        var variable = new Variable<string>("VAR");
        
        binding1.TryBind(variable, "value");
        binding2.TryBind(variable, "value");
        
        var merged = binding1.Merge(binding2);
        
        merged.ShouldNotBeNull();
        merged.GetValue(variable).ShouldBe("value");
    }

    [Fact]
    public void Merge_ConflictingValues_ReturnsNull()
    {
        var binding1 = new VariableBinding();
        var binding2 = new VariableBinding();
        var variable = new Variable<string>("VAR");
        
        binding1.TryBind(variable, "value1");
        binding2.TryBind(variable, "value2");
        
        var merged = binding1.Merge(binding2);
        
        merged.ShouldBeNull();
    }

    [Fact]
    public void Copy_CreatesIndependentCopy()
    {
        var original = new VariableBinding();
        var variable = new Variable<string>("TEST");
        
        original.TryBind(variable, "value");
        var copy = original.Copy();
        
        copy.GetValue(variable).ShouldBe("value");
        
        // Modify original
        var newVar = new Variable<int>("NEW");
        original.TryBind(newVar, 42);
        
        // Copy should not be affected
        copy.IsBound(newVar).ShouldBeFalse();
    }

    [Fact]
    public void ToString_EmptyBinding_ReturnsEmptyBraces()
    {
        var binding = new VariableBinding();
        binding.ToString().ShouldBe("{}");
    }

    [Fact]
    public void ToString_WithBindings_ReturnsFormattedString()
    {
        var binding = new VariableBinding();
        var variable = new Variable<string>("TEST");
        
        binding.TryBind(variable, "value");
        
        binding.ToString().ShouldContain("TEST -> value");
    }
}
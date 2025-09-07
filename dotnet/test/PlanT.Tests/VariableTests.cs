namespace PlanT.Tests;

public class VariableTests
{
    [Fact]
    public void Variable_HasCorrectNameAndType()
    {
        var variable = new Variable<string>("TEST");
        
        variable.Name.ShouldBe("TEST");
        variable.Type.ShouldBe(typeof(string));
    }

    [Fact]
    public void Variable_Create_ReturnsCorrectInstance()
    {
        var variable = Variable<int>.Create("NUMBER");
        
        variable.Name.ShouldBe("NUMBER");
        variable.Type.ShouldBe(typeof(int));
    }

    [Fact]
    public void Variable_ToString_ReturnsName()
    {
        var variable = new Variable<string>("TEST");
        variable.ToString().ShouldBe("TEST");
    }

    [Fact]
    public void Variables_WithSameNameAndType_AreEqual()
    {
        var var1 = new Variable<string>("TEST");
        var var2 = new Variable<string>("TEST");
        
        var1.ShouldBe(var2);
        var1.GetHashCode().ShouldBe(var2.GetHashCode());
    }

    [Fact]
    public void Variables_WithDifferentNames_AreNotEqual()
    {
        var var1 = new Variable<string>("TEST1");
        var var2 = new Variable<string>("TEST2");
        
        var1.ShouldNotBe(var2);
    }

    [Fact]
    public void Variables_WithDifferentTypes_AreNotEqual()
    {
        Variable var1 = new Variable<string>("TEST");
        Variable var2 = new Variable<int>("TEST");
        
        var1.ShouldNotBe(var2);
    }
}
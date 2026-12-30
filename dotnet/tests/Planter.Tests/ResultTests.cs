using Xunit;

namespace Planter.Tests;

public class ResultTests
{
    [Fact]
    public void Success_IsSuccessTrue_ValueReturnsThePayload()
    {
        var result = Result.Success<int, string>(42);

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public void Success_ErrorAccess_ThrowsInvalidOperationException()
    {
        var result = Result.Success<int, string>(42);

        var exception = Assert.Throws<InvalidOperationException>(() => result.Error);

        Assert.Contains("successful", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Value", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Failure_IsSuccessFalse_ErrorReturnsThePayload()
    {
        var result = Result.Failure<int, string>("bad input");

        Assert.False(result.IsSuccess);
        Assert.Equal("bad input", result.Error);
    }

    [Fact]
    public void Failure_ValueAccess_ThrowsInvalidOperationException()
    {
        var result = Result.Failure<int, string>("bad input");

        var exception = Assert.Throws<InvalidOperationException>(() => result.Value);

        Assert.Contains("failure", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Error", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Match_OnSuccess_DispatchesToOnSuccessWithThePayloadAndReturnsItsResult()
    {
        var result = Result.Success<int, string>(42);

        var dispatched = result.Match(
            onSuccess: value => $"ok:{value}",
            onFailure: error => $"err:{error}");

        Assert.Equal("ok:42", dispatched);
    }

    [Fact]
    public void Match_OnFailure_DispatchesToOnFailureWithThePayloadAndReturnsItsResult()
    {
        var result = Result.Failure<int, string>("bad input");

        var dispatched = result.Match(
            onSuccess: value => $"ok:{value}",
            onFailure: error => $"err:{error}");

        Assert.Equal("err:bad input", dispatched);
    }
}
using System.Collections.Immutable;
using System.Linq;

using Planter.Terms;

namespace Planter.Operators;

/// <summary>What a <see cref="StepArguments"/> lookup finds.</summary>
public abstract record StepArgument
{
    private protected StepArgument()
    {
    }

    /// <summary>The constant, or <see langword="null"/> when there is none, for either reason.</summary>
    public Constant? KnownValue => (this as KnownArgument)?.Value;
}

/// <summary>The argument's constant.</summary>
/// <param name="Value">The constant.</param>
public sealed record KnownArgument(Constant Value) : StepArgument;

/// <summary>
/// The operator has this parameter, and the search has not found its value yet. Only
/// <c>PlanningStrategy.Backward</c> asks for a price this early.
/// </summary>
public sealed record NotYetKnownArgument : StepArgument;

/// <summary>
/// The operator has no such parameter, which is most often a typing mistake in the cost function.
/// </summary>
public sealed record NoSuchParameterArgument : StepArgument;

/// <summary>
/// The arguments of the step a cost function prices, found by the operator's own parameter names or
/// by position.
/// </summary>
public sealed class StepArguments
{
    private static readonly NotYetKnownArgument NotYetKnown = new();
    private static readonly NoSuchParameterArgument NoSuchParameter = new();

    private readonly ImmutableArray<(Variable Parameter, Constant? Value)> _arguments;

    /// <summary>
    /// The arguments of a step, in parameter order, each with its value if that is known. The
    /// planner builds these itself. A host needs this only to test a cost function on its own.
    /// </summary>
    /// <param name="arguments">Each parameter with its constant, or <see langword="null"/> when it is not yet known.</param>
    public StepArguments(IEnumerable<(Variable Parameter, Constant? Value)> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        _arguments = arguments.ToImmutableArray();
    }

    /// <summary>How many parameters the operator has.</summary>
    public int Count => _arguments.Length;

    /// <summary>The argument of the parameter with this name, given without the leading <c>?</c>.</summary>
    /// <param name="parameter">The parameter's name.</param>
    public StepArgument Get(string parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);

        for (var position = 0; position < _arguments.Length; position++)
        {
            if (_arguments[position].Parameter.Name == parameter)
            {
                return At(position);
            }
        }

        return NoSuchParameter;
    }

    /// <summary>The argument at this position, counting from zero.</summary>
    /// <param name="position">The parameter's position.</param>
    public StepArgument At(int position)
    {
        if (position < 0 || position >= _arguments.Length)
        {
            return NoSuchParameter;
        }

        return _arguments[position].Value is Constant value ? new KnownArgument(value) : NotYetKnown;
    }

    /// <summary>The parameters with their values, as a list a reader can follow.</summary>
    public override string ToString() =>
        string.Join(", ", _arguments.Select(static a => $"{a.Parameter}={a.Value?.ToString() ?? "not yet known"}"));
}
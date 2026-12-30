using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.States;
using Planter.Terms;

namespace Planter.Planning.Forward;

// What the search asks about the planning problem. A state is the numbers of the changeable facts it
// holds, ascending. ListedModel serves a problem whose steps setup has listed, and ComputingModel
// one in which some operator adds a sum.
internal abstract class StepModel(Operator[] operators, List<Constant> constants, AlikeObjects alike)
{
    public Operator[] Operators { get; } = operators;

    // The constants that the values of a step number.
    public List<Constant> Constants { get; } = constants;

    public AlikeObjects Alike { get; } = alike;

    // The start state.
    public abstract int[] Start { get; }

    // The number that MaxGroundSteps limits.
    public abstract int GroundSteps { get; }

    // The estimate for a state, or null when the goal cannot be reached from it.
    public abstract PlanningFailureKind? Estimate(int[] state, out double? estimate);

    // Makes the steps that a state needs, before it is expanded.
    public virtual PlanningFailureKind? Open(int[] state) => null;

    // The steps whose preconditions all hold in an opened state, in step order.
    public abstract List<Step> Applicable(int[] state);

    // The positions of the goal conditions that no fact of the state meets, each on its own.
    public abstract List<int> MissingConditions(int[] state);

    // Whether the state satisfies the whole goal.
    public abstract Result<bool, PlanningFailureKind> IsGoal(int[] state);

    // Whether an operator or the goal compares or computes numbers, so that two numbers are not
    // alike.
    public static bool ComparesOrComputes(SchemaSet schemas, Goal goal) =>
        !goal.Comparisons.IsEmpty
        || schemas.Schemas.Any(static schema => schema.Computes || !schema.Comparisons.IsEmpty);

    // Works out the cost of one step.
    public static PlanningFailureKind? Price(
        OperatorSchema schema,
        Operator op,
        ReadOnlySpan<int> values,
        List<Constant> constants,
        State initialState,
        Planner.SearchBounds bounds,
        out double price)
    {
        if (schema.Cost is StaticCost fixedCost)
        {
            price = fixedCost.Value.Value;
            return null;
        }

        price = 0;
        if (bounds.CheckCandidate() is PlanningFailureKind stop)
        {
            return stop;
        }

        var arguments = new (Variable, Constant?)[op.Parameters.Length];
        for (var position = 0; position < arguments.Length; position++)
        {
            arguments[position] = (schema.Parameters[position], constants[values[op.Parameters[position]]]);
        }

        price = schema.Cost.Evaluate(new StepArguments(arguments), initialState).Value;
        return null;
    }
}
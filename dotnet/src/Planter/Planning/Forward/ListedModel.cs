namespace Planter.Planning.Forward;

// The model of a planning call whose steps setup has listed: one in which no operator adds a sum.
internal sealed class ListedModel(Problem problem, Estimate estimate, Planner.SearchBounds bounds)
    : StepModel(problem.Operators, problem.Constants, problem.Alike)
{
    private readonly Estimator _estimator = new(problem, estimate);

    // The facts of the state being looked at.
    private readonly bool[] _holds = new bool[problem.FactCount];

    public override int[] Start => problem.Start;

    public override int GroundSteps => problem.GroundSteps;

    public override PlanningFailureKind? Estimate(int[] state, out double? estimate)
    {
        estimate = _estimator.Of(state);
        return null;
    }

    public override List<Step> Applicable(int[] state)
    {
        Mark(state, true);
        var applicable = new List<Step>();
        foreach (var step in problem.Steps)
        {
            var applies = true;
            foreach (var fact in step.Needs)
            {
                if (!_holds[fact])
                {
                    applies = false;
                    break;
                }
            }

            if (applies)
            {
                applicable.Add(step);
            }
        }

        Mark(state, false);
        return applicable;
    }

    public override List<int> MissingConditions(int[] state)
    {
        var met = new bool[problem.Conditions.Length];
        for (var condition = 0; condition < met.Length; condition++)
        {
            met[condition] = problem.Conditions[condition].Always;
        }

        foreach (var fact in state)
        {
            foreach (var condition in problem.ConditionsOf[fact])
            {
                met[condition] = true;
            }
        }

        var missing = new List<int>();
        for (var condition = 0; condition < met.Length; condition++)
        {
            if (!met[condition])
            {
                missing.Add(condition);
            }
        }

        return missing;
    }

    public override Result<bool, PlanningFailureKind> IsGoal(int[] state)
    {
        Mark(state, true);
        var satisfied = problem.Goal.IsSatisfied(problem.Constants, problem.Conditions, _holds, bounds);
        Mark(state, false);
        return satisfied;
    }

    private void Mark(int[] state, bool value)
    {
        foreach (var fact in state)
        {
            _holds[fact] = value;
        }
    }
}
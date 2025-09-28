using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics;

namespace PlanT;

/// <summary>
/// Provides a forward-search planner that incrementally builds a solution by applying applicable operators to the current state.
/// </summary>
public partial class Planner
{
    private readonly ImmutableArray<IStructuralEquatable> _initialState;
    private readonly IApplicableOperatorSelector _operatorSelector;
    private readonly IGoalEvaluator _goalEvaluator;
    private readonly IPlanStepExtractor _planStepExtractor;

    /// <summary>
    /// Initializes a new instance of the <see cref="Planner"/> class.
    /// </summary>
    /// <param name="initialState">The collection of facts that describe the starting world state for the planner.</param>
    /// <param name="operators">The available operators, including both ground and variable definitions, that the planner can apply.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="initialState"/> or <paramref name="operators"/> is <see langword="null"/>.</exception>
    public Planner(
        IEnumerable<IStructuralEquatable> initialState,
        IEnumerable<Operator> operators)
        : this(initialState, operators, null, null, null)
    {
    }

    internal Planner(
        IEnumerable<IStructuralEquatable> initialState,
        IEnumerable<Operator> operators,
        IApplicableOperatorSelector? applicableOperatorSelector,
        IGoalEvaluator? goalEvaluator,
        IPlanStepExtractor? planStepExtractor)
    {
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(operators);

        _initialState = initialState.ToImmutableArray();
        var operatorArray = operators.ToImmutableArray();
        _operatorSelector = applicableOperatorSelector ?? new DefaultApplicableOperatorSelector(operatorArray);
        _goalEvaluator = goalEvaluator ?? new DefaultGoalEvaluator();
        _planStepExtractor = planStepExtractor ?? new DefaultPlanStepExtractor();
    }

    /// <summary>
    /// Plans a sequence of actions to achieve the specified goals.
    /// </summary>
    /// <param name="goals">The goal facts to achieve.</param>
    /// <param name="options">Optional planning configuration.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the planning operation.</param>
    /// <returns>A sequence of plan steps in execution order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="goals"/> is <see langword="null"/>.</exception>
    /// <exception cref="PlanningTimeoutException">Thrown when the configured timeout elapses before the goals are satisfied.</exception>
    /// <exception cref="PlanningIterationLimitException">Thrown when the planner exceeds the configured iteration budget.</exception>
    /// <exception cref="NoApplicableOperatorException">Thrown when no applicable operators can be located for the current state.</exception>
    /// <exception cref="PlanningLoopDetectedException">Thrown when the planner detects a repeated state while loop detection is enabled.</exception>
    public IReadOnlyList<PlanStep> Plan(
        IEnumerable<IStructuralEquatable> goals,
        PlannerOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(goals);
        var goalSet = goals.ToImmutableArray();

        var activeOptions = options ?? PlannerOptions.Default;
        activeOptions.Validate();

        var currentState = new State(_initialState);
        var steps = new List<PlanningStep>();

        var visitedStates = activeOptions.TrackVisitedStates
            ? new HashSet<State>(State.EqualityComparer) { currentState }
            : null;

        var stopwatch = activeOptions.Timeout != System.Threading.Timeout.InfiniteTimeSpan
            ? Stopwatch.StartNew()
            : null;
        var iterations = 0;

        while (!_goalEvaluator.AreGoalsSatisfied(currentState, goalSet))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (stopwatch is not null && stopwatch.Elapsed > activeOptions.Timeout)
            {
                throw new PlanningTimeoutException(activeOptions.Timeout);
            }

            if (iterations >= activeOptions.MaxIterations)
            {
                throw new PlanningIterationLimitException(activeOptions.MaxIterations);
            }

            var applicableOperators = _operatorSelector
                .GetApplicableOperators(currentState, cancellationToken)
                .ToImmutableArray();

            if (applicableOperators.IsDefaultOrEmpty)
            {
                throw new NoApplicableOperatorException();
            }

            var nextState = currentState.Apply(applicableOperators);

            if (visitedStates is not null && !visitedStates.Add(nextState))
            {
                throw new PlanningLoopDetectedException();
            }

            steps.Add(new PlanningStep(iterations, nextState, applicableOperators));
            currentState = nextState;
            iterations++;
        }

        return _planStepExtractor.ExtractSteps(steps);
    }

    /// <summary>
    /// Plans a sequence of actions asynchronously.
    /// </summary>
    /// <param name="goals">The goal facts to achieve.</param>
    /// <param name="options">Optional planning configuration.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the planning operation.</param>
    /// <returns>A task that represents the planning operation.</returns>
    public Task<IReadOnlyList<PlanStep>> PlanAsync(
        IEnumerable<IStructuralEquatable> goals,
        PlannerOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Plan(goals, options, cancellationToken), cancellationToken);
    }
}
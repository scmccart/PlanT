using System.Diagnostics.CodeAnalysis;

namespace PlanT;

/// <summary>
/// Provides configuration settings that influence the planning algorithm's execution semantics.
/// </summary>
public sealed record PlannerOptions
{
    /// <summary>
    /// Gets the default planner options that favor safety over raw throughput.
    /// </summary>
    public static PlannerOptions Default { get; } = new();

    /// <summary>
    /// Gets or initializes the maximum amount of wall-clock time the planner may spend before aborting.
    /// Defaults to <see cref="Timeout.InfiniteTimeSpan"/>, indicating no timeout.
    /// </summary>
    public TimeSpan Timeout { get; init; } = System.Threading.Timeout.InfiniteTimeSpan;

    /// <summary>
    /// Gets or initializes the maximum number of iterations the planner may perform.
    /// </summary>
    public int MaxIterations { get; init; } = 10_000;

    /// <summary>
    /// Gets or initializes a value indicating whether the planner should track visited states to detect loops.
    /// </summary>
    public bool TrackVisitedStates { get; init; } = true;

    /// <summary>
    /// Validates the current options instance.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when configuration values are invalid.</exception>
    internal void Validate()
    {
        if (MaxIterations <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxIterations), MaxIterations, "MaxIterations must be greater than zero.");
        }

        if (Timeout < System.Threading.Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(Timeout), Timeout, "Timeout must be a positive duration or Timeout.InfiniteTimeSpan.");
        }
    }

    /// <summary>
    /// Creates a new options instance with the specified timeout.
    /// </summary>
    /// <param name="timeout">The timeout to apply.</param>
    /// <returns>A configured <see cref="PlannerOptions"/> instance.</returns>
    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Factory method for consumer ergonomics.")]
    public static PlannerOptions WithTimeout(TimeSpan timeout) => Default with { Timeout = timeout };
}
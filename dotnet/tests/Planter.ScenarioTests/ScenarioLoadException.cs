namespace Planter.ScenarioTests;

/// <summary>
/// Thrown by <see cref="ScenarioLoader"/> when a scenario file fails to parse or validate.
/// Carries the offending path (or, from unit tests, a synthetic identifier) so a failing corpus
/// test names exactly which file diverged — a malformed scenario is a failing test, never a
/// skipped one (openspec/changes/archive/2026-07-07-scenario-test-corpus/design.md design decision 4).
/// </summary>
internal sealed class ScenarioLoadException : Exception
{
    /// <summary>The path of the offending scenario file.</summary>
    public string Path { get; }

    public ScenarioLoadException(string path, string detail)
        : base($"Scenario '{path}': {detail}")
    {
        Path = path;
    }

    public ScenarioLoadException(string path, string detail, Exception innerException)
        : base($"Scenario '{path}': {detail}", innerException)
    {
        Path = path;
    }
}
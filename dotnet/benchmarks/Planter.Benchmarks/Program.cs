// Planter.Benchmarks entry point (Epic 09 Task 3): a BenchmarkSwitcher over every benchmark class in
// the suite, run joined (see BenchmarkConfig) so one invocation produces the one JSON artifact the
// design's Done criterion calls for.

using BenchmarkDotNet.Running;

using Planter.Benchmarks;

BenchmarkSwitcher
    .FromTypes(
    [
        typeof(FactCountBenchmarks),
        typeof(SchemaCountBenchmarks),
        typeof(CandidateFanoutBenchmarks),
        typeof(PlanLengthBenchmarks),
        typeof(GameScenarioBenchmarks),
        typeof(MultiConditionBenchmarks),
        typeof(CandidateOrderingBenchmarks),
        typeof(CostFunctionBenchmarks),
        typeof(FailureLatencyBenchmarks),
        typeof(SubstitutionEqualityBenchmarks),
    ])
    .RunAllJoined(BenchmarkConfig.Create(), args);
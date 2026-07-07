// PlanT.Benchmarks entry point (Epic 09 Task 3): a BenchmarkSwitcher over every benchmark class in
// the suite, run joined (see BenchmarkConfig) so one invocation produces the one JSON artifact the
// design's Done criterion calls for.

using BenchmarkDotNet.Running;

using PlanT.Benchmarks;

BenchmarkSwitcher
    .FromTypes(
    [
        typeof(FactCountBenchmarks),
        typeof(SchemaCountBenchmarks),
        typeof(CandidateFanoutBenchmarks),
        typeof(PlanLengthBenchmarks),
        typeof(GameScenarioBenchmarks),
    ])
    .RunAllJoined(BenchmarkConfig.Create(), args);
// The tier-2 comparison logic, run both by `.github/workflows/dotnet-benchmarks.yml` and locally
// for drills (a deliberate run against a doctored report proves breach detection fires before we
// rely on it). The workflow benchmarks a pinned reference commit
// (`benchmarks/baselines/reference-commit`) and the commit under test on the same runner in the
// same job, then compares the two reports here - never against numbers recorded on another
// machine (openspec/changes/archive/2026-12-21-benchmark-same-runner-comparison/design.md). This is a .NET 10
// file-based app (`dotnet run compare-baselines.cs -- <args>`) so the workflow and a local run
// execute the exact same code - no comparison logic lives inline in the workflow YAML.
//
// Usage:
//   dotnet run benchmarks/compare-baselines.cs -- <current-report.json> <reference-report.json> [offenders-output.txt]
//
// Contract (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md, design decision 3):
//   regression = current mean time > 1.5x reference mean time, OR
//                current allocated bytes > 1.3x reference allocated bytes.
// Benchmarks present on only one side are reported informationally and never count as a breach.
// Both reports' processor names are printed, with the REFERENCE_SHA and CURRENT_SHA environment
// values when set; differing processors (possible only in a local drill with downloaded reports)
// print a warning but never change the verdict. A missing reference file is not an error: it
// prints a "no reference report" message and exits 0.
//
// Exit codes: 0 = no breach (including "no reference report"); 1 = breach detected; 2 = usage/parse error.

using System.Text.Json;
using System.Text.Json.Serialization;

if (args.Length < 2)
{
    Console.Error.WriteLine(
        "Usage: dotnet run compare-baselines.cs -- <current-report.json> <reference-report.json> [offenders-output.txt]");
    return 2;
}

var currentPath = args[0];
var baselinePath = args[1];
var offendersPath = args.Length > 2 ? args[2] : null;

if (!File.Exists(currentPath))
{
    Console.Error.WriteLine($"Current results file not found: {currentPath}");
    return 2;
}

if (!File.Exists(baselinePath))
{
    var message = $"No reference report ({baselinePath} not found) - comparison skipped.";
    Console.WriteLine(message);
    AppendToStepSummary(message);
    return 0;
}

BenchmarkReport current;
BenchmarkReport baseline;
try
{
    current = JsonSerializer.Deserialize(File.ReadAllText(currentPath), ReportJsonContext.Default.BenchmarkReport)
        ?? throw new InvalidOperationException($"'{currentPath}' deserialized to null.");
    baseline = JsonSerializer.Deserialize(File.ReadAllText(baselinePath), ReportJsonContext.Default.BenchmarkReport)
        ?? throw new InvalidOperationException($"'{baselinePath}' deserialized to null.");
}
catch (Exception ex) when (ex is JsonException or InvalidOperationException)
{
    Console.Error.WriteLine($"Failed to parse benchmark report JSON: {ex.Message}");
    return 2;
}

var referenceProcessor = baseline.HostEnvironmentInfo?.ProcessorName ?? "unknown";
var currentProcessor = current.HostEnvironmentInfo?.ProcessorName ?? "unknown";
var headerLines = new List<string>
{
    $"Reference: {DescribeSide(Environment.GetEnvironmentVariable("REFERENCE_SHA"), referenceProcessor)}",
    $"Current:   {DescribeSide(Environment.GetEnvironmentVariable("CURRENT_SHA"), currentProcessor)}",
};
if (!string.Equals(referenceProcessor, currentProcessor, StringComparison.Ordinal))
{
    headerLines.Add(
        "WARNING: the two reports ran on different processors, so time ratios mix machine speed with code speed.");
}

var header = string.Join(Environment.NewLine, headerLines);
Console.WriteLine(header);
Console.WriteLine();

var currentByName = current.Benchmarks.ToDictionary(b => b.FullName);
var baselineByName = baseline.Benchmarks.ToDictionary(b => b.FullName);
var allNames = currentByName.Keys.Union(baselineByName.Keys, StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal);

const double TimeRegressionFactor = 1.5;
const double AllocRegressionFactor = 1.3;

var rows = new List<string>();
var offenders = new List<string>();

foreach (var name in allNames)
{
    var hasCurrent = currentByName.TryGetValue(name, out var c);
    var hasBaseline = baselineByName.TryGetValue(name, out var b);

    if (!hasCurrent || !hasBaseline)
    {
        var onlySideStatus = hasCurrent ? "current only" : "baseline only";
        rows.Add(FormatRow(
            name,
            hasBaseline ? FormatTime(b!.Statistics.Mean) : "n/a",
            hasCurrent ? FormatTime(c!.Statistics.Mean) : "n/a",
            "n/a",
            hasBaseline ? FormatBytes(b!.Memory.BytesAllocatedPerOperation) : "n/a",
            hasCurrent ? FormatBytes(c!.Memory.BytesAllocatedPerOperation) : "n/a",
            "n/a",
            onlySideStatus));
        continue;
    }

    var baselineMean = b!.Statistics.Mean;
    var currentMean = c!.Statistics.Mean;
    var baselineAlloc = b.Memory.BytesAllocatedPerOperation;
    var currentAlloc = c.Memory.BytesAllocatedPerOperation;

    var timeDeltaPct = baselineMean == 0 ? double.PositiveInfinity : (currentMean - baselineMean) / baselineMean * 100.0;
    var allocDeltaPct = baselineAlloc == 0 ? double.PositiveInfinity : (currentAlloc - baselineAlloc) / (double)baselineAlloc * 100.0;

    var timeBreach = currentMean > baselineMean * TimeRegressionFactor;
    var allocBreach = currentAlloc > baselineAlloc * AllocRegressionFactor;

    string status;
    if (timeBreach && allocBreach)
    {
        status = "REGRESSION (time, alloc)";
    }
    else if (timeBreach)
    {
        status = "REGRESSION (time)";
    }
    else if (allocBreach)
    {
        status = "REGRESSION (alloc)";
    }
    else
    {
        status = "ok";
    }

    if (timeBreach || allocBreach)
    {
        offenders.Add(name);
    }

    rows.Add(FormatRow(
        name,
        FormatTime(baselineMean),
        FormatTime(currentMean),
        FormatPercent(timeDeltaPct),
        FormatBytes(baselineAlloc),
        FormatBytes(currentAlloc),
        FormatPercent(allocDeltaPct),
        status));
}

var table = BuildTable(rows);
Console.WriteLine(table);

var comparedCount = currentByName.Keys.Intersect(baselineByName.Keys, StringComparer.Ordinal).Count();
var summaryLine = offenders.Count > 0
    ? $"Tier-2 benchmark comparison: {offenders.Count} regression(s) out of {comparedCount} compared benchmark(s)."
    : $"Tier-2 benchmark comparison: no regressions out of {comparedCount} compared benchmark(s).";
Console.WriteLine();
Console.WriteLine(summaryLine);

AppendToStepSummary(
    string.Join(Environment.NewLine + Environment.NewLine, headerLines)
        + Environment.NewLine + Environment.NewLine + table
        + Environment.NewLine + Environment.NewLine + summaryLine);

if (offenders.Count > 0)
{
    if (offendersPath is not null)
    {
        File.WriteAllLines(offendersPath, offenders);
    }

    var githubOutput = Environment.GetEnvironmentVariable("GITHUB_OUTPUT");
    if (!string.IsNullOrEmpty(githubOutput))
    {
        using var writer = new StreamWriter(githubOutput, append: true);
        writer.WriteLine("offenders<<PLANTER_OFFENDERS_EOF");
        foreach (var name in offenders)
        {
            writer.WriteLine(name);
        }

        writer.WriteLine("PLANTER_OFFENDERS_EOF");
    }

    return 1;
}

return 0;

static string FormatRow(
    string name,
    string baselineTime,
    string currentTime,
    string timeDelta,
    string baselineAlloc,
    string currentAlloc,
    string allocDelta,
    string status) =>
    $"| {name} | {baselineTime} | {currentTime} | {timeDelta} | {baselineAlloc} | {currentAlloc} | {allocDelta} | {status} |";

static string BuildTable(List<string> rows)
{
    var header = "| Benchmark | Reference Time | Current Time | Time Δ | Reference Alloc | Current Alloc | Alloc Δ | Status |";
    var separator = "|---|---|---|---|---|---|---|---|";
    return string.Join(Environment.NewLine, [header, separator, .. rows]);
}

static string DescribeSide(string? sha, string processor) =>
    string.IsNullOrEmpty(sha) ? $"processor {processor}" : $"commit {sha}, processor {processor}";

static string FormatTime(double nanoseconds) => nanoseconds switch
{
    < 1_000 => $"{nanoseconds:F2} ns",
    < 1_000_000 => $"{nanoseconds / 1_000:F2} µs",
    < 1_000_000_000 => $"{nanoseconds / 1_000_000:F2} ms",
    _ => $"{nanoseconds / 1_000_000_000:F2} s",
};

static string FormatBytes(long bytes) => bytes switch
{
    < 1024 => $"{bytes} B",
    < 1024 * 1024 => $"{bytes / 1024.0:F2} KB",
    _ => $"{bytes / (1024.0 * 1024.0):F2} MB",
};

static string FormatPercent(double percent) =>
    double.IsPositiveInfinity(percent) ? "n/a" : $"{percent:+0.0;-0.0}%";

static void AppendToStepSummary(string content)
{
    var summaryPath = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
    if (string.IsNullOrEmpty(summaryPath))
    {
        return;
    }

    File.AppendAllText(summaryPath, content + Environment.NewLine + Environment.NewLine);
}

/// <summary>Minimal shape of a BenchmarkDotNet full-JSON export - only the fields this comparison reads.</summary>
internal sealed record BenchmarkReport(List<BenchmarkEntry> Benchmarks, HostInfo? HostEnvironmentInfo);

/// <summary>The machine a report ran on, as exported by BenchmarkDotNet.</summary>
internal sealed record HostInfo(string? ProcessorName);

/// <summary>One benchmark case: BDN's <c>FullName</c> (type + method + params) is a stable, unique key across a run.</summary>
internal sealed record BenchmarkEntry(string FullName, StatisticsInfo Statistics, MemoryInfo Memory);

/// <summary>Mean is in nanoseconds, as exported by BenchmarkDotNet's JSON exporter.</summary>
internal sealed record StatisticsInfo(double Mean);

/// <summary>Bytes allocated per operation, as exported by <c>MemoryDiagnoser</c>.</summary>
internal sealed record MemoryInfo(long BytesAllocatedPerOperation);

/// <summary>
/// Source-generated serialization context: avoids the reflection-based
/// <see cref="JsonSerializer"/> overloads that trip trim/AOT analysis warnings (the repo builds
/// with warnings as errors), and is the field-name match BenchmarkDotNet's JSON exporter uses
/// (PascalCase, matched case-insensitively).
/// </summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(BenchmarkReport))]
internal sealed partial class ReportJsonContext : JsonSerializerContext;

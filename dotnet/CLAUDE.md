# .NET build, test, format

Run from `dotnet/`. C# 14 on .NET 10 (`global.json` pins SDK 10.0.114; CI installs exactly that, and it carries no `rollForward` because `setup-dotnet` would turn one into a floating range — bump the pin deliberately), `TreatWarningsAsErrors`, `latest-recommended` analyzers, artifacts output layout (`artifacts/` not per-project `bin/obj`), central package versions in `Directory.Packages.props` (add `<PackageVersion>` there, version-less `<PackageReference>` in the csproj).

```bash
dotnet build Planter.slnx
dotnet test Planter.slnx
dotnet test Planter.slnx --filter "FullyQualifiedName~UnificationTests"   # single test/class
dotnet format Planter.slnx --verify-no-changes                            # CI fails on formatting drift
```

`Planter.Tests` holds the solve-rate runner (ADR-0018, `tests/Planter.Tests/Language/SolveRate/`, format in `fixtures/solve-rate/README.md`). `dotnet test` plans every measured goal of the fixture, compares what was solved with the recorded baselines, and writes `artifacts/solve-rate/summary.json`, also when the comparison fails. No summary is written when the bounds, the configurations, a world, or a reference is broken. It plans up to four worlds at once and takes about half a minute; `--filter "FullyQualifiedName~SolveRate"` runs it alone with its unit tests.

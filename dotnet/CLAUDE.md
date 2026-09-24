# .NET build, test, format

Run from `dotnet/`. C# 14 on .NET 10 (`global.json` pins SDK 10.0.301), `TreatWarningsAsErrors`, `latest-recommended` analyzers, artifacts output layout (`artifacts/` not per-project `bin/obj`), central package versions in `Directory.Packages.props` (add `<PackageVersion>` there, version-less `<PackageReference>` in the csproj).

```bash
dotnet build PlanT.slnx
dotnet test PlanT.slnx
dotnet test PlanT.slnx --filter "FullyQualifiedName~UnificationTests"   # single test/class
dotnet format PlanT.slnx --verify-no-changes                            # CI fails on formatting drift
```

# Proposal

## Why

The tier-2 benchmark gate reports regressions that are not there. It compares each week's wall-clock times against `dotnet/benchmarks/baselines/benchmark-baseline.json`, recorded once in July 2026 on an AMD EPYC 7763. Hosted `ubuntu-latest` runners come with different processors, and the gate cannot tell a slower machine from slower code. Every scheduled run from 2026-11-16 to 2026-12-21 measured the same commit (`e9f2ef9`). Three of those six runs failed and opened issues #29, #30 and #31. All three failures, and no passing run, landed on an Intel Xeon Platinum 8573C. There, `FactCountBenchmarks` and `CandidateFanoutBenchmarks.Plan(CandidateCount: 50)` ran about 2× the baseline. The same commit on AMD runners measured 0.85×–1.06×. A gate that fails or passes depending on which machine it gets teaches its readers to ignore it, which defeats the purpose of having one.

## What Changes

- The tier-2 run measures two builds on the same runner in the same job: the commit under test, and a **reference commit** pinned in the repository. It compares the commit under test against the reference. The comparison never uses numbers recorded on another machine.
- The reference commit is recorded as a full commit SHA in a committed file under `dotnet/benchmarks/baselines/`. To accept a legitimate performance change, a PR moves the pin and explains the change. This is the same review point the baseline refresh had before. The reference starts at `e9f2ef9`, the commit every run since 2026-11-16 measured.
- A manual dispatch can name a different reference commit. This supports one-off comparisons, such as measuring a suspected regression against an older commit on the same machine, without editing the pin.
- The thresholds do not change: a regression is a mean time more than 50% slower, or more than 30% more allocation, on any benchmark.
- The comparison output names the processor each side ran on, and warns if the two differ.
- `benchmark-baseline.json` is no longer an input to the gate. It stays in the repository because `docs/guide/performance.md` cites it as the hosted run behind its published figures. The guide's regression-policy section and refresh procedure are rewritten for the reference-commit model.
- Issues #29, #30 and #31 are closed as false positives, with a link to this change.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `benchmarking`: the "Regressions are detected" requirement changes from "comparable across runs" against a recorded baseline to a comparison against a pinned reference commit measured on the same machine in the same run. It gains scenarios for heterogeneous runners and for moving the pin.

## Impact

- **CI:** `.github/workflows/dotnet-benchmarks.yml` checks out and builds the reference commit next to the commit under test, and runs the suite twice. The job takes about twice as long (roughly 8–10 minutes instead of 4–5). It still runs only on its weekly schedule and on manual dispatch, never on pull requests.
- **Tooling:** `dotnet/benchmarks/compare-baselines.cs` keeps its two-report contract and its thresholds. It reads and reports each side's processor name.
- **Files:** adds the reference-commit pin under `dotnet/benchmarks/baselines/`. `benchmark-baseline.json` stays as a historical record and is no longer read by CI.
- **Docs:** `docs/guide/performance.md` (regression policy and refresh procedure). The tier-1 budgets (`budgets.json`, `SearchEffortTests`) do not change.
- **Library code:** none. No change to `dotnet/src/`, `rust/`, `typescript/`, `corpus/` or `fixtures/`.
- **ADRs:** relies on ADR-0004 (each language owns its own tooling under its folder; this change stays inside `dotnet/` and the .NET workflow). It does not extend or supersede any ADR. The tier-2 thresholds come from the archived `benchmarking-and-performance` change's design decision 3, which this change keeps.

## Out of Scope

- Finding out why the 8573C runs the fact-store-heavy benchmarks proportionally slower than other machines. The same-runner comparison is the tool for that question (dispatch with an older reference). Any finding goes in a follow-up change.
- Changing the thresholds, the benchmark suite, or the short-run job settings.
- Tier-2 benchmarking for the Rust or TypeScript ports.
- Merging repeat regression reports into one issue instead of opening one issue per failing run.

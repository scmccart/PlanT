# Tasks

No corpus cases: this change touches no planner behavior. The behavior it pins is checked by running the comparison script against real reports and by one hosted run of the workflow.

## 1. Comparison script names both sides

- [x] 1.1 In `dotnet/benchmarks/compare-baselines.cs`, rename the second argument from baseline to reference in usage text, comments and messages, keeping argument order and exit codes. Read `HostEnvironmentInfo.ProcessorName` from both reports. Print both processor names, plus the `REFERENCE_SHA` and `CURRENT_SHA` environment values when set, above the table and in the step summary. Warn when the processor names differ, without changing the verdict. Verify: `dotnet run benchmarks/compare-baselines.cs -- <12-21 report> <12-21 report>` exits 0 with no regressions. Comparing the 12-21 Intel 8573C report against the 12-07 AMD 9V74 report exits 1 and prints the cross-processor warning. *(Result: it flags 9 benchmarks, not the 5 that issue #31 lists. #31 compared against the slower July AMD 7763 baseline, while the 9V74 is faster still, so more cases cross 1.5×. Same commit on both sides, so this is a pure machine effect.)*
- [x] 1.2 Verify `dotnet format --verify-no-changes` (or the folder's documented format check) is clean for the script, and that the solution still builds (`dotnet build PlanT.slnx -c Release`).

## 2. Workflow measures a pinned reference on the same runner

- [x] 2.1 Add `dotnet/benchmarks/baselines/reference-commit` holding `e9f2ef9a6ab7711ea5053005e25610f7d92714f8`. Verify: `git cat-file -e "$(cat dotnet/benchmarks/baselines/reference-commit)^{commit}"` succeeds.
- [x] 2.2 Rewrite `.github/workflows/dotnet-benchmarks.yml`:
  - Check out with full history.
  - Add an optional `reference` input on `workflow_dispatch`.
  - Resolve the reference: the input if given, otherwise the pinned file, which must be a 40-hex SHA. Resolve it to a SHA and fail loudly if it doesn't resolve.
  - Run `git worktree add` for the reference under `$RUNNER_TEMP`.
  - Run `setup-dotnet` for both trees' `global.json`.
  - Build and benchmark the reference, then the current tree.
  - Upload both result folders.
  - Compare with `compare-baselines.cs <current> <reference>`, passing both SHAs in the step environment.
  - Keep the issue-on-breach and fail-on-breach steps, with the issue body naming both SHAs. Remove `BASELINE_PATH`.

  Verify: `actionlint` is clean if available locally, otherwise a YAML parse check passes. A trial of the resolve step's shell logic accepts the pinned SHA, accepts a tag or branch through the input, and rejects a malformed pin.
- [x] 2.3 Update `docs/guide/performance.md`:
  - "How to read these numbers": `benchmark-baseline.json` is the historical hosted run behind the published figures and is no longer a gate input.
  - "Two-tier regression policy": tier 2 compares against the pinned reference commit on the same runner, with the thresholds unchanged.
  - Replace the baseline refresh procedure with moving the pin, plus the manual-dispatch `reference` input for one-off comparisons.

  Verify: every repo-relative link the edited sections use resolves to an existing file.

## 3. Integration on a hosted runner

- [x] 3.1 Push the branch and dispatch the workflow on it (`gh workflow run dotnet-benchmarks.yml --ref ci/benchmark-same-runner-comparison`). Verify the run succeeds:
  - Both trees build and run.
  - The step summary shows both SHAs and one processor name.
  - It reports no regressions, since both sides hold the same planner code.
  - The uploaded artifact holds both result folders.

  *(Result: run 50956162622 landed on an Intel Xeon Platinum 8573C, the processor behind all three false alarms. It reported no regressions out of 25 benchmarks. Same-runner time ratios were 0.82–1.04×. Allocation matched to the byte everywhere except the game scenario, +0.9%, and the two `SubstitutionEqualityBenchmarks` chain-2000 cases, 1.20× and 0.83×. Their allocation figures vary even with identical code, which predates this change and is left for a follow-up.)*

## Workflow follow-up

- Open the PR (title `ci(dotnet): …`). After merge, close issues #29, #30 and #31 as false positives, with a link to the PR.
- Verify and archive the change.

# Design

## Context

See proposal.md (Why) for the failure data. The parts of the current tier-2 pipeline this design relies on:

- `.github/workflows/dotnet-benchmarks.yml` runs on a weekly schedule and on `workflow_dispatch`, never on pull requests. It builds `dotnet/PlanT.slnx`, runs `dotnet/benchmarks/PlanT.Benchmarks` (one joined BenchmarkDotNet report, `ShortRun` job), and then runs `dotnet/benchmarks/compare-baselines.cs <current-report.json> <baseline.json> [offenders.txt]`. A breach opens an issue and fails the job.
- `compare-baselines.cs` already compares **two BenchmarkDotNet full-JSON reports**. It applies the thresholds from design decision 3 of the archived `benchmarking-and-performance` change: more than 1.5× mean time, or more than 1.3× allocated bytes. A benchmark present on only one side is reported for information and is not a breach. Nothing in it assumes the second report was committed. It can just as well be a report produced minutes earlier on the same runner.
- The benchmark harness finds its own root by walking up from its output directory to `PlanT.slnx` (`RepoLocator`). It writes everything under `<root>/artifacts/`. Two checkouts in different directories therefore never share output or the nodes-expanded hand-off files.
- `dotnet/global.json` pins the SDK. A reference commit may pin a different one. `actions/setup-dotnet` installs SDKs additively, and the `dotnet` host picks the SDK each checkout's `global.json` names.

## Goals / Non-Goals

**Goals:**

- A time or allocation verdict that depends only on the code difference between two commits, not on which processor the runner got.
- Keep the tier-2 contract: same thresholds, same "one side only" handling, same issue-on-breach behavior, same schedule.
- One review point for accepting a slowdown: a diff that moves a pin.

**Non-Goals:**

- Cutting same-machine noise further, for example by interleaving runs or raising iteration counts. The thresholds stay deliberately generous.
- Rewriting the comparison in a different tool, or putting comparison logic in the workflow YAML. The existing rule that no comparison logic lives inline in the YAML still holds.

## Decisions

### 1. Compare against a pinned reference commit built on the same runner

The job runs the suite twice on one runner: once for the reference commit, once for the commit under test. It then compares the two reports.

- *Alternative: keep a recorded baseline, keyed by processor model.* Rejected. Hosted runners rotated through at least five processor models in ten weeks (AMD EPYC 7763, 9V74, 9V45; Intel Xeon 8370C, 8573C). Each new model would have no baseline, so the time gate would go quiet exactly when the machine changes.
- *Alternative: normalize by a calibration benchmark.* Rejected. The data shows the slowdown is not uniform. On the 8573C, the fact-store-heavy benchmarks ran about 2.5× as long as on the 9V74, and the rest about 1.3×. One scale factor cannot correct for that.
- *Alternative: compare against the previous scheduled run's artifact.* Rejected. Successive runs land on different machines, which is the same flaw as today. A slow drift could also pass every week and never be flagged.

### 2. The reference is a full SHA in a committed file

`dotnet/benchmarks/baselines/reference-commit` holds one line: a full 40-character commit SHA, starting at `e9f2ef9a6ab7711ea5053005e25610f7d92714f8`. The workflow rejects anything else, so a typo or a branch name cannot silently change what is measured. Moving the pin is how a legitimate slowdown is accepted, in the PR that explains it. This replaces committing a new `benchmark-baseline.json`.

- *Alternative: the latest release tag.* Rejected. A regression would become the new reference as soon as it shipped, with no review of the performance change itself. It also ties a .NET-only gate to the shared release cadence.

### 3. The reference builds from its own tree, in its own worktree

The reference is checked out with `git worktree add` into `$RUNNER_TEMP`, outside the workspace. Its own benchmark project then runs against its own library code. Because the directory is outside the workspace, MSBuild's upward search for `Directory.*.props` cannot pick up the current checkout's files, and `RepoLocator` resolves each tree to its own root. Each tree's `global.json` selects its SDK: the workflow runs `setup-dotnet` once per `global.json`.

A benchmark that exists only in the newer tree is reported for information, as it is today. A change to the domain generator makes the two sides measure different problems. The remedy is the same as before: move the pin in the PR that changes the generator.

### 4. Manual dispatch may name a different reference

`workflow_dispatch` takes an optional `reference` input: any ref git can resolve (SHA, tag or branch). The workflow resolves it to a SHA and prints the result. The resolved commit, like the pin, must be reachable from `origin/main`. Building the reference runs its MSBuild code in a job that holds an `issues: write` token and saves the shared NuGet cache, so only landed, reviewed code may run there. For the same reason the checkout sets `persist-credentials: false`. Scheduled runs always use the pinned file. This is the way to answer questions like "was the 8573C skew there before #26?" without editing the pin.

### 5. The comparison names both processors

`compare-baselines.cs` also reads `HostEnvironmentInfo.ProcessorName` from both reports. It prints them above the table and in the step summary, along with both commit SHAs, which the workflow passes in through the step environment. If the two processor names differ, it prints a warning. That cannot happen within one job, but the script is also used for local drills with downloaded reports, where it can. The warning does not change the verdict. The script's arguments and exit codes stay the same, so local drills against a doctored report still work.

### 6. `benchmark-baseline.json` stays, out of the gate

`docs/guide/performance.md` cites this file as the hosted run (AMD EPYC 7763, run 28894999606) behind its published figures. Deleting it would break those citations. It stays, and the guide describes it as a historical record, not a gate input. The workflow's `BASELINE_PATH` is removed.

## Risks / Trade-offs

- [The job takes twice as long, about 8–10 minutes] → It runs weekly and on manual dispatch only, never on PRs. That cost is acceptable.
- [Noisy neighbours can still skew one of the two runs] → The generous thresholds stay. A breach issue now names both processors and both SHAs, so a one-off flake is easier to spot than before.
- [The reference commit stops building, for example because an SDK leaves support or a package is removed from the feed] → The job fails before the comparison, with the build error. The fix is to move the pin forward. The failure is loud, never a silent pass.
- [The pin goes stale and the gate measures against an old commit] → That is the intended behavior: the gate measures drift from the last accepted point. The guide says to move the pin whenever a performance change is accepted.

## Migration Plan

1. Land the workflow, script and docs changes with the pin at `e9f2ef9`.
2. Run the workflow once on the branch before merging (`gh workflow run dotnet-benchmarks.yml --ref <branch>`). Confirm that both builds run and that the step summary shows both SHAs and the processor. The commit under test and the reference hold the same planner code, so the expected verdict is no regressions.
3. After merging, close #29, #30 and #31 as false positives, with a link to the change.

Rollback is reverting the merge commit: the old workflow and the untouched `benchmark-baseline.json` come back together.

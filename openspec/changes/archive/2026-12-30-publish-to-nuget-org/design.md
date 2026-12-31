# Design

## Context

`release.yml` runs on each push to `main`, or by hand for a version that is already tagged. Its `release-dotnet` job builds, tests, packs, smoke-tests, tags, creates the GitHub Release and pushes to GitHub Packages. The owner's Looah repository already has a `nuget-org` job for trusted publishing, and its open pull request #82 names the environment `release`. Planter follows that form.

## Goals / Non-Goals

**Goals:**

- The files on nuget.org are the files that passed the gates.
- The right to publish to nuget.org is held by one small job that runs none of the repository's code.
- A publish that failed can be repeated without a new version.

**Non-Goals:**

- Changing how versions are decided or how the release pull request works.
- Publishing the other languages to public registries.

## Decisions

**1. A separate job, `nuget-org`, that needs `release-dotnet`.** `release-dotnet` uploads its `.nupkg` and `.snupkg` files as an artifact, and `nuget-org` downloads and pushes them. It has only `id-token: write`, and `release-dotnet` does not get that permission. The alternative, steps in `release-dotnet`, would let the build and its dependencies ask for a key, and would hold the tag back until the approval.

**2. nuget.org goes last.** The artifact is uploaded after the smoke test, and `nuget-org` starts only when the whole of `release-dotnet` has succeeded. nuget.org is the one step that cannot be undone.

**3. `NuGet/login` is pinned to a commit**, the one Looah uses (`8d196754b4036150537f80ac539e15c2f1028841`, v1.2.0), because it handles the credential and a tag can be moved. Actions from GitHub itself keep the version style of the rest of the file.

**4. The job is skipped when `NUGET_USER` is empty**, as in Looah. A fork, or a repository whose setup was removed, then still releases to GitHub.

**5. `--skip-duplicate` on the push.** A repeat after a partial failure publishes what is missing and changes nothing else. `dotnet nuget push` of a `.nupkg` also sends the `.snupkg` beside it, so both kinds must be in the artifact.

**6. Two ways to repeat.** If only `nuget-org` failed or was rejected, *Re-run failed jobs* uses the packages of the same run. When the artifact has expired, the manual entry point rebuilds from the tag and goes through both jobs. The existing advice not to press re-run is for a failure inside `release-dotnet` after the tag, and the guide must keep the two apart.

**7. The `Planter` package gets `dotnet/src/Planter/README.md`**, as the two storage packages already have. The alternative, absolute links in the root README, would send a reader of a branch to `main`. All links in the three package READMEs are absolute, and a test keeps them so.

## Risks / Trade-offs

- **The trusted publishing policy cannot be tested without publishing** → the job is last, so if it fails the rest of the release stands, and it can be repeated once the policy is corrected.
- **A waiting approval holds later release runs**, since they go one at a time → the guide says to approve or reject soon. Looah has the same behaviour.
- **A wrong version is permanent on nuget.org** → the approval comes after the GitHub Release exists, so the owner can look at the packages before approving.
- **The documentation names nuget.org before the first version is there** → it says from which release the packages are on nuget.org.
- **The package names must be free on nuget.org until the first publish** → `PlanT` was taken, which led to the rename in ADR-0023. `Planter`, `Planter.Storage` and `Planter.Storage.Files` had no packages on 2026-12-30.

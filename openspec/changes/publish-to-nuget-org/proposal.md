# Proposal

## Why

A .NET user must create a GitHub token before they can install Planter, because GitHub Packages asks for one even for a public repository. The repository is public, and the owner has set up trusted publishing on nuget.org, so the release workflow can now publish there without a stored key.

## What Changes

- A .NET release also publishes `Planter`, `Planter.Storage` and `Planter.Storage.Files`, with symbols, to nuget.org. GitHub Packages stays as it is.
- `release.yml` gains a job, `nuget-org`, after the .NET release job. It pushes the packages that job built, from the environment `release`, which allows only `main` and waits for approval. It has the same form as the job in the owner's Looah repository, with the environment name from its open pull request #82.
- The job is skipped while the repository variable `NUGET_USER` is unset.
- A failed or rejected publish can be repeated for the same version, by re-running the failed job or by the manual entry point.
- The `Planter` package gets a README of its own. It now ships the repository's README, whose relative links do not work on nuget.org.
- The install instructions name nuget.org first for .NET.

Not breaking: no API, version rule or existing feed changes.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `release-automation`: .NET releases also publish to nuget.org, behind an approval and without a stored key; the release guidance covers it.
- `dotnet-distribution`: the packages install from nuget.org without a token, and their READMEs read correctly there.

## Impact

- **ADRs**: relies on ADR-0007 and amends its decision 7 for .NET, in the new ADR-0022.
- **Code**: `.github/workflows/release.yml`; `dotnet/src/Planter/Planter.csproj` and the package READMEs.
- **Documentation**: `README.md`, `docs/guide/quick-start.md`, `docs/guide/versioning.md`, `docs/guide/releasing.md`, and the `planter-embedding` skill of the agent plugin.
- **Settings outside the repository**, all done by the owner on 2026-12-30: the environment `release` (only `main`, one required reviewer), the repository variable `NUGET_USER`, and the trusted publishing policy on nuget.org. The first two were read back through the GitHub API. The policy cannot be read from here, so the first publish is what checks it.

## Out of Scope

- crates.io, npmjs.com and JSR.
- Prerelease packages on nuget.org, and Looah's previews on each push to `main`.
- Replacing `tools/release/` with release-please, which Looah uses. ADR-0007's shared minor versions stay as they are.
- Publishing versions released before this change. Their packages have the old name, `PlanT`, which belongs to someone else on nuget.org.

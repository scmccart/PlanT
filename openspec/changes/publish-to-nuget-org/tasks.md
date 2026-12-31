# Tasks

No planner behaviour changes, so no corpus case is added.

## 1. Package READMEs

- [x] 1.1 Give `Planter` its own `dotnet/src/Planter/README.md` (what it is, install, a first plan, links) and pack it in place of the repository's README. Verify: `dotnet pack` puts it in the package, and its code is the quick-start's.
- [x] 1.2 Make every link in the three package READMEs absolute, and add a test that fails on a relative one. Verify: the test fails with a relative link put in on purpose, and passes without it.

## 2. Workflow

- [x] 2.1 In `release-dotnet`, upload the `.nupkg` and `.snupkg` files as an artifact after the smoke test.
- [x] 2.2 Add the `nuget-org` job of the design: needs `release-dotnet`, skipped without `NUGET_USER`, environment `release`, only `id-token: write`, pinned `NuGet/login`, push with `--skip-duplicate`. Verify: the workflow passes `actionlint`, and no other job has `id-token: write`.
- [x] 2.3 Compare the job with Looah's as merged from its pull request #82, and note each difference in the pull request.

## 3. Documentation

- [x] 3.1 `docs/guide/releasing.md`: the table, the approval, what a waiting approval holds up, the two ways to repeat a publish, and the settings (environment, `NUGET_USER`, nuget.org policy) with how to verify each.
- [x] 3.2 `README.md`, `docs/guide/quick-start.md` and `docs/guide/versioning.md`: nuget.org first for .NET, from which release, and GitHub Packages as the other feed.
- [x] 3.3 The `planter-embedding` skill and its `references/dotnet.md`: install from nuget.org. Raise the plugin version and rebuild. Verify: the build check and `check_examples.ts` pass.
- [x] 3.4 Accept ADR-0022, note the amendment in ADR-0007, and add it to the documentation map in `CLAUDE.md`.

## 4. After the merge

- [ ] 4.1 At the next .NET release, approve the `nuget-org` job (the owner), then check that the three packages and their symbols are on nuget.org and that `dotnet add package Planter` gives a plan in a new project without a token. Until then the trusted publishing policy is untested.

# 22. .NET packages are also published to nuget.org

Date: 2026-12-30

## Status

Accepted

Amends [ADR-0007](0007-shared-minor-versions-with-per-language-patch-releases.md), decision 7, for the
.NET packages only.

## Context

ADR-0007 kept every package on GitHub Packages while the project was not ready to claim names on a
public registry, and asked for a new ADR before that changed. GitHub Packages wants a token even to
install from a public repository, so a .NET user must create one before they can try Planter.

The repository is public since 2026-12-22, and the owner has set up trusted publishing for it on
nuget.org. With trusted publishing the workflow proves to nuget.org which repository, workflow file and
environment it runs in, and gets a key that lives for a short time. No key is stored.

A version on nuget.org is permanent: it can be unlisted, and not deleted or replaced.

## Decision

1. **A .NET release also goes to nuget.org**: `Planter`, `Planter.Storage` and `Planter.Storage.Files`, with
   their symbols, at the release version. It is the channel the documentation names first.
2. **GitHub Packages stays**, for releases and for the prerelease packages of pull requests.
   Prereleases do not go to nuget.org.
3. **nuget.org comes last, in a job of its own.** The job publishes the very files that the release job
   built, tested and attached to the GitHub Release. It checks out and builds nothing, and it is the only
   job that can ask for a nuget.org key.
4. **The job runs in the environment `release`**, which allows only `main` and waits for the owner's
   approval. No nuget.org key is stored anywhere.
5. **Rust and TypeScript do not change.** crates.io, npmjs.com and JSR each still need an ADR.

## Alternatives considered

- **Move to nuget.org and leave GitHub Packages.** It would break those who install from it now, and pull
  request packages still need a feed.
- **Push from the release job.** That job builds and runs the repository's code and its dependencies, and
  would hold the right to ask for a key while it does. Its approval would also hold back the tag and the
  GitHub Release.
- **Store an API key as a secret.** It is long-lived, must be renewed, and works from anywhere if it leaks.

## Consequences

- .NET users install with `dotnet add package Planter`, without a token.
- A .NET release has two approvals: merging the release pull request, and the environment. Between them
  the version is tagged and on GitHub Packages, and not on nuget.org.
- A release run that waits for approval is not finished. Release runs go one at a time, so later pushes to
  `main` do not update the release pull request until it is approved or rejected.
- A bad version can only be unlisted and followed by a new patch.
- The trust rests on settings outside the repository: the nuget.org policy, the environment's rules, and
  the variable `NUGET_USER`. Renaming the repository, `release.yml` or the environment breaks publishing
  until the policy is changed too.

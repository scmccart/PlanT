# Proposal: Automated Releases

> Formerly Epic 15. Archived as Implemented (2026-09-18).
> **Superseded in part by**: `node-toolchain-migration` (formerly Epic 18) — feature TypeScript Package Publishing
> **Supersedes**: `dotnet-packaging-and-docs` (formerly Epic 07) — feature NuGet Distribution

## Why

Replaces PlanT's manual, .NET-only release with the policy in
[ADR-0007](../../../../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md). The .NET, Rust,
and TypeScript implementations each carry their own version, but all share MAJOR.MINOR. Feature and
breaking releases include every language. Fixes and dependency updates release only the languages
they affect. Versions come from the Conventional Commit PR titles merged since each language's last
release. A release happens only when someone merges a release pull request, and it publishes to the
repository's GitHub Packages. Depends on `dotnet-packaging-and-docs` (the .NET packages and their
release pipeline), `multi-language-repo-layout` (the per-language repository layout and CI), and the
Rust and TypeScript implementations being packageable.

## What Changes

### Feature: Conventional Commit PR Titles

Each PR title states what kind of change the PR is, and that title becomes the PR's commit on
`main`.

- As a contributor, when I open or edit a PR whose title does not follow Conventional Commits, a
  check on the PR fails and tells me which format it expects
- As a contributor, a PR whose title follows Conventional Commits, with or without a scope such as
  `fix(rust): …`, passes the title check
- As a maintainer, a squash-merged PR lands on `main` as exactly one commit whose message is the PR
  title
- As a maintainer, the repository settings needed for this (squash-only merging with the PR title
  as the commit message, and the title check as a required status) are documented, so I can apply
  them and verify them outside the repository

### Feature: Per-Language Versions on a Shared Minor

Each language carries one version for all its packages, and all languages stay on the same
MAJOR.MINOR.

- As a user, all of a language's packages in a release report the same version
- As a user, the latest releases of the .NET, Rust, and TypeScript implementations always share the
  same MAJOR.MINOR
- As a developer, each language declares its version in exactly one place, and no package in that
  language can override it or drift from it
- As a developer, every language's build, test, and lint gates still pass after its version is
  bumped, including any lockfile that records the workspace's own version
- As a maintainer, the first automated releases continue from the existing `v0.1.0` as every
  language's baseline and do not restart numbering or re-release history before it

### Feature: Change-Driven Release Scope

Merged titles and the paths each change touches decide which languages release and by how much.

- As a maintainer, a `feat` merge anywhere causes a minor release of every language to the same
  new `X.Y.0`, including languages with no code change
- As a maintainer, a breaking change causes a minor release of every language while below 1.0, and
  a major release of every language from 1.0 on
- As a maintainer, a `fix` or dependency-update merge that touches one language's implementation
  causes a patch release of only that language
- As a maintainer, a `fix` or dependency-update merge that touches the shared scenario corpus or
  shared fixtures causes a patch release of every language
- As a maintainer, merges whose titles are non-releasable types only (such as docs, tests, CI,
  chores), or that touch no language and no shared contract, do not cause a release on their own
- As a maintainer, a pending release that would leave the languages on different MAJOR.MINOR
  versions is refused with a message explaining the mismatch

### Feature: Gated Release Pull Request

One open release PR shows every pending language release and its notes, and merging it is the only
way to release.

- As a maintainer, after a releasable change merges to `main`, one release PR is opened or updated.
  It lists each language that will release, its next version, and bumps that language's version
  declaration
- As a maintainer, the release PR includes a changelog entry for each releasing language, grouped
  by change type and listing each merged PR that contributed to it
- As a maintainer, merging the release PR creates exactly one tag and one GitHub Release per
  releasing language, named for the language and version, with that language's notes. Nothing is
  tagged or published before that merge
- As a maintainer, languages not in a release keep their current version, tag, and published
  packages unchanged
- As a maintainer, a failed publish for an existing language release can be re-run for that version
  without cutting a new release

### Feature: .NET Package Publishing

A .NET release publishes all three .NET packages to the repository's GitHub Packages NuGet feed.

- As a user, I can install `PlanT`, `PlanT.Storage`, and `PlanT.Storage.Files` from the GitHub
  Packages NuGet feed at the .NET release version
- As a user, the .NET release's packages and symbol packages are attached to its GitHub Release
- As a developer, publishing does not start until the release's build and tests pass and a smoke
  test confirms the packed packages install and compile standalone against the documented
  quick-start
- As a developer, re-publishing a version that already exists in the feed does not fail the release

### Feature: Rust Crate Distribution

A Rust release makes the Rust crates available at the release version, even though GitHub Packages
has no Cargo registry.

- As a user, the Rust release's crates are attached to its GitHub Release as packaged crate files
- As a user, I can depend on the Rust crates at a release by pointing Cargo at the repository and
  the Rust release tag, and this is documented
- As a developer, packaging does not start until the release's Rust build, tests, clippy, and
  formatting gates pass, and every crate packages cleanly at the release version

### Feature: TypeScript Package Publishing

A TypeScript release publishes the TypeScript implementation to the repository's GitHub Packages
npm feed.

- As a user, I can install the TypeScript package, scoped to the repository owner, from the GitHub
  Packages npm feed at the TypeScript release version
- As a user, the published package carries type declarations and works from Node-compatible
  tooling without a Deno toolchain
- As a developer, publishing does not start until the release's Deno check, tests, formatting, and
  lint gates pass

### Feature: Contributor and Consumer Guidance

Contributors know how to title PRs, and consumers know how to install each language's packages.

- As a contributor, repository documentation explains the PR title convention, which types cause
  which bumps, how the paths a change touches decide which languages release, and the available
  scopes
- As a maintainer, repository documentation explains how a release is cut, how the shared
  MAJOR.MINOR is kept, and how to recover from a failed publish
- As a user, documentation states that MAJOR.MINOR is comparable across languages and patch
  numbers are not
- As a user, each language's documentation explains how to authenticate to and install from the
  GitHub Packages feed, or depend on the release tag for Rust

### Feature: Decision Record

The release policy is recorded as an accepted architecture decision.

- As a developer, ADR-0007 is Accepted and describes the delivered policy, including per-language
  versions on a shared MAJOR.MINOR, path-scoped patch releases, the release-PR gate, and GitHub
  Packages as the only publishing target
- As a developer, the previous tag-push-triggered .NET release path is removed, so a release has
  exactly one route

## Capabilities

### New Capabilities

- `release-automation`: Conventional Commit PR titles, per-language versions on a shared MAJOR.MINOR, change-driven release scope, the gated release pull request, per-language publishing to GitHub Packages (NuGet) and release assets (Cargo crates), and contributor/consumer release guidance

### Modified Capabilities

- `dotnet-distribution`: the NuGet distribution requirement is superseded: the package is installed from the repository's GitHub Packages feed at a version declared once, released through the gated release pull request rather than a tag push

## Impact

`tools/release/` (new release tool), `.github/workflows/` (`pr-title.yml`, `release.yml`, `release-tool-validation.yml`; `dotnet-release.yml` removed), each language's version declaration and packaging metadata (`dotnet/Directory.Build.props`, `rust/Cargo.toml`, `typescript/deno.json`), `CONTRIBUTING.md`, and `docs/guide/` release and versioning guides. No planner, fact-store, or unification code changes.

# release-automation Specification

## Purpose
Automated, policy-driven releases: Conventional Commit PR titles drive per-language versions that share a MAJOR.MINOR, a gated release pull request is the only way to release, and each language's packages are published to GitHub Packages or attached to its GitHub Release.

## Requirements

### Requirement: PR titles follow Conventional Commits
The system SHALL check every pull request title against the Conventional Commits format, with or without a scope, SHALL fail the check with a message stating the expected format, allowed types, and allowed scopes when it does not conform, and squash-merging SHALL land the PR on `main` as exactly one commit whose message is the PR title.

#### Scenario: Invalid title
- **WHEN** a PR is opened or edited with a title that does not follow Conventional Commits
- **THEN** the title check fails and states the expected format

#### Scenario: Scoped title
- **WHEN** a PR title such as `fix(rust): ...` follows Conventional Commits with a scope
- **THEN** the title check passes

#### Scenario: Repository settings documented
- **WHEN** a maintainer reads the releasing guide
- **THEN** it lists the owner-applied settings (squash-only merging with the PR title as commit message, the title check as a required status) and how to verify each

### Requirement: Each language has one version on a shared MAJOR.MINOR
Each language SHALL declare its version in exactly one file (`dotnet/Directory.Build.props`, `rust/Cargo.toml`, and `typescript/package.json`), all of that language's packages SHALL report that version, no package SHALL override or drift from it, and the latest releases of all languages SHALL share the same MAJOR.MINOR. The first automated releases SHALL continue from the existing `v0.1.0` baseline.

#### Scenario: Packages share a version
- **WHEN** a language is released
- **THEN** every package of that language carries the same version

#### Scenario: TypeScript declaration
- **WHEN** typescript 0.3.1 is released
- **THEN** `typescript/package.json`'s version at the release tag is `0.3.1`, and the published package is 0.3.1

#### Scenario: Gates survive a bump
- **WHEN** a language's version declaration is bumped
- **THEN** its build, test, and lint gates still pass, including any lockfile recording the workspace's own version

#### Scenario: Baseline continues
- **WHEN** the first automated release is computed
- **THEN** every language's baseline is `v0.1.0` and history before it is not re-released

### Requirement: Release level follows change type
The system SHALL decide the release level from the merged PR titles: a feature SHALL cause a minor release of every language; a breaking change SHALL cause a minor release of every language below 1.0 and a major release from 1.0; non-releasable types (such as docs, tests, CI, chores) SHALL NOT cause a release.

#### Scenario: Feature in one language
- **WHEN** a `feat` change merges
- **THEN** every language is released at the same new `X.Y.0`, including languages with no code change

#### Scenario: Breaking change below 1.0
- **WHEN** a breaking change merges while versions are below 1.0
- **THEN** every language receives a minor release

#### Scenario: Non-releasable change
- **WHEN** only docs, tests, CI, or chore changes merge
- **THEN** no release is caused

### Requirement: Fix scope follows touched paths
A fix or dependency update touching one language's implementation SHALL cause a patch release of only that language; one touching the shared scenario corpus or shared fixtures SHALL cause a patch release of every language; a change touching no language and no shared contract SHALL NOT cause a release.

#### Scenario: Single-language fix
- **WHEN** a `fix` touches only one language's implementation
- **THEN** only that language receives a patch release

#### Scenario: Corpus fix
- **WHEN** a `fix` touches the shared scenario corpus or fixtures
- **THEN** every language receives a patch release

#### Scenario: Releasable type, no language touched
- **WHEN** a releasable-type change touches no language and no shared contract
- **THEN** no release is caused

### Requirement: Mismatched minors are refused
A pending release that would leave the languages on different MAJOR.MINOR versions SHALL be refused with a message explaining the mismatch.

#### Scenario: Mismatched minors refused
- **WHEN** a pending release would leave languages on different MAJOR.MINOR versions
- **THEN** it is refused with a message naming each language's version

### Requirement: A release pull request shows every pending release
After a releasable change merges, the system SHALL open or update exactly one release pull request listing each releasing language and its next version, bumping that language's version declaration, with a changelog entry per language grouped by change type and listing each contributing PR.

#### Scenario: Second merge updates the same PR
- **WHEN** a second releasable change merges while a release pull request is open
- **THEN** the same pull request is updated rather than another opened

#### Scenario: Changelog per language
- **WHEN** the release pull request is open
- **THEN** it contains a changelog entry for each releasing language, grouped by change type

### Requirement: Merging the release pull request is the only release
Merging the release pull request SHALL create exactly one tag and one GitHub Release per releasing language, named for the language and version, with that language's notes; nothing SHALL be tagged or published before the merge; languages not releasing SHALL be unchanged; and a failed publish for an existing release SHALL be re-runnable for that version without cutting a new release.

#### Scenario: Merge creates tags and releases
- **WHEN** the release pull request is merged
- **THEN** one tag and one GitHub Release exist per releasing language with its notes, and unreleased languages are unchanged

#### Scenario: Re-run a failed publish
- **WHEN** a publish failed for an existing language release
- **THEN** it can be re-run for that version without a new release, and re-publishing an existing feed version does not fail

#### Scenario: Old tag-push path is gone
- **WHEN** a tag matching the former `v*` pattern is pushed
- **THEN** no workflow runs

### Requirement: .NET release publishes three NuGet packages
A .NET release SHALL publish `Planter`, `Planter.Storage`, and `Planter.Storage.Files` and their symbol packages to the repository's GitHub Packages NuGet feed and to nuget.org, and attach them to its GitHub Release, and publishing SHALL NOT start until the release's build and tests pass and a smoke test confirms the packed packages install and compile standalone against the documented quick-start. Prerelease packages of pull requests SHALL NOT be published to nuget.org.

#### Scenario: Install from feed
- **WHEN** a user installs any of the three packages from GitHub Packages, or from nuget.org once the publish there is approved
- **THEN** it is available at the .NET release version

#### Scenario: Gates precede publishing
- **WHEN** the build, tests, or smoke test fail
- **THEN** nothing is published

#### Scenario: Pull request packages stay off nuget.org
- **WHEN** a pull request publishes its prerelease packages
- **THEN** they are on GitHub Packages only

### Requirement: Rust release distributes crates without a registry
A Rust release SHALL attach the crates to its GitHub Release as packaged crate files, SHALL document depending on them by pointing Cargo at the repository and the Rust release tag, and SHALL NOT start packaging until the Rust build, test, lint, and formatting gates pass and every crate packages cleanly at the release version.

#### Scenario: Crates attached
- **WHEN** a Rust release is created
- **THEN** its crates are attached to the GitHub Release as packaged crate files

#### Scenario: Depend by tag
- **WHEN** a user follows the documentation
- **THEN** they can depend on the crates at the release via the repository and the Rust release tag

### Requirement: TypeScript release publishes an npm package
A TypeScript release SHALL publish the TypeScript package, scoped to the repository owner, to the repository's GitHub Packages npm feed at the TypeScript release version, built on Node with no Deno toolchain and carrying type declarations, and SHALL NOT start publishing until the release's type-check, test, format, lint, and doc-lint gates and its package smoke check pass in the same run.

#### Scenario: Install from npm feed
- **WHEN** a user installs the scoped package from the feed
- **THEN** it is available at the TypeScript release version with type declarations

#### Scenario: Gates precede publishing
- **WHEN** a TypeScript gate (type-check, test, format, lint, doc-lint, or package smoke check) fails
- **THEN** nothing is published

#### Scenario: Node consumer
- **WHEN** a consumer with the registry configured installs the package at a released version
- **THEN** importing it type-checks under `nodenext` and loads under Node

#### Scenario: Failing doc lint blocks release
- **WHEN** a TypeScript release run finds an export without a doc comment
- **THEN** no tag or release exists for that version and nothing is published to the npm feed

### Requirement: Release guidance is documented
Repository documentation SHALL explain the PR title convention, which types cause which bumps, how touched paths decide which languages release, the available scopes, how a release is cut, how the shared MAJOR.MINOR is kept, and how to recover from a failed publish; SHALL state that MAJOR.MINOR is comparable across languages and patch numbers are not; and SHALL explain per-language authentication to and installation from GitHub Packages, or the tag dependency for Rust.

#### Scenario: Contributor finds title rules
- **WHEN** a contributor reads the contributing guide
- **THEN** it states the title format, types and bumps, path rules, and scopes

#### Scenario: Consumer finds install steps
- **WHEN** a user reads a language's documentation
- **THEN** it explains how to authenticate to and install from the feed, or depend on the release tag for Rust

### Requirement: The TypeScript lockfile mirrors the declaration
The root version of `typescript/package-lock.json` SHALL equal the version in `typescript/package.json` on every commit to `main`, and the release pull request SHALL bump both whenever TypeScript is releasing.

#### Scenario: Hand-bumped manifest
- **WHEN** a pull request changes only `typescript/package.json`'s version
- **THEN** the release-tool validation workflow fails, naming `typescript/package-lock.json`

#### Scenario: TypeScript patch release pull request
- **WHEN** a TypeScript-only fix is merged and the release pull request is opened
- **THEN** it changes `typescript/package.json`, `typescript/package-lock.json`, and `typescript/CHANGELOG.md`, and no other language's files

### Requirement: The release tool runs on Node with unchanged behavior
The release tool SHALL run on a pinned Node.js release and SHALL take the same inputs and produce the same outputs and exit codes as before for its PR-title check, release planning, changelog and notes generation, and version-declaration edits, preserving the declaration files' formatting; its core SHALL stay pure with only the shell touching processes, files, and the environment; and every workflow that ran it SHALL install the pinned Node instead of Deno.

#### Scenario: Title check parity
- **WHEN** the PR-title check runs on Node
- **THEN** it accepts and rejects the same titles as before, with the same message

#### Scenario: Local title check
- **WHEN** a contributor runs the documented Node command with a PR title set in the environment
- **THEN** a valid title exits 0 and an invalid title exits non-zero with the message the PR check shows

#### Scenario: No Deno in workflows
- **WHEN** the repository's workflows, scripts, and configuration are searched after the migration
- **THEN** none references Deno except history

### Requirement: Rust release ships the language server as binaries
A Rust release SHALL attach to its GitHub Release the language-server binary for Linux x86-64, Linux ARM64, and Windows x86-64, a `SHA256SUMS` file covering them, and the Linux and Windows install scripts. Each binary SHALL report the release version. The binaries SHALL NOT be built until the Rust build, test, lint, and formatting gates pass, and the server crate SHALL NOT be packaged as a crate file.

#### Scenario: Assets of a Rust release
- **WHEN** the release pull request that bumps Rust to `0.3.0` merges
- **THEN** the `rust-v0.3.0` GitHub Release holds the library crate files, the three server binaries, `SHA256SUMS`, `install.sh`, and `install.ps1`, and holds no crate file for the server

#### Scenario: A failed binary build blocks the release
- **WHEN** the server fails to build for one of the three targets
- **THEN** no tag or GitHub Release is created for that Rust version

#### Scenario: Re-uploading after a failed publish
- **WHEN** the release workflow is re-run by hand for an existing Rust release
- **THEN** the binaries, checksums, and install scripts are rebuilt from the release commit and replace the existing assets

### Requirement: nuget.org publishing is a separate last step
Publishing to nuget.org SHALL run in a job of its own that starts only after the .NET release's tag, GitHub Release and GitHub Packages publish have succeeded. The job SHALL publish the packages that the release built and tested, without building or checking out anything. When the publishing account is not configured, the job SHALL be skipped and the rest of the release SHALL be unaffected.

#### Scenario: The tested packages are published
- **WHEN** the publish is approved
- **THEN** nuget.org receives the same package files that are attached to the GitHub Release of that run

#### Scenario: Publishing account not configured
- **WHEN** a .NET release runs in a repository without the publishing account's name
- **THEN** the nuget.org job is skipped and the release succeeds

#### Scenario: Publish is repeated
- **WHEN** the nuget.org job failed or was rejected, and is run again for the same version
- **THEN** the packages missing on nuget.org are published, those already there cause no failure, and no tag or version is created

### Requirement: nuget.org publishing is approved and stores no key
The nuget.org job SHALL run in a deployment environment that allows only the main branch and requires the owner's approval. It SHALL obtain a short-lived key through trusted publishing and SHALL be the only job able to do so. No nuget.org key SHALL be stored in the repository or its settings.

#### Scenario: Release waits for approval
- **WHEN** the .NET release job has succeeded and the approval has not been given
- **THEN** the version is tagged and on GitHub Packages, and nothing of it is on nuget.org

#### Scenario: Another branch cannot publish
- **WHEN** the release workflow is started from a branch other than main
- **THEN** the environment refuses the job, and nothing is published to nuget.org

### Requirement: nuget.org publishing is documented
The releasing guide SHALL explain how a nuget.org publish is approved, which settings outside the repository it depends on, and how to repeat one that failed. The .NET documentation SHALL explain how to install the packages from nuget.org.

#### Scenario: Maintainer recovers a nuget.org publish
- **WHEN** a maintainer reads the releasing guide after the nuget.org job failed
- **THEN** it says when to re-run the failed job and when to use the manual entry point

#### Scenario: Consumer installs without a token
- **WHEN** a .NET user reads the install steps
- **THEN** they give nuget.org first, with no feed or token to set up

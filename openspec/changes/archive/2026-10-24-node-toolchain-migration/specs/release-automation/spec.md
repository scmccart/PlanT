# Spec Delta

## MODIFIED Requirements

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

## ADDED Requirements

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

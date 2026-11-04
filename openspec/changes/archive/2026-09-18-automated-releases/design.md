# Design: Automated Releases

> Formerly `automated-releases`'s technical design. Archived as Implemented (2026-09-18). Written 2026-09-17.
> **Superseded in part by**: `node-toolchain-migration` — the TypeScript package shape, the `typescript/deno.json` version declaration, the release tool's Deno runtime, and the `release-typescript` gates only; the release policy is untouched
> **Supersedes**: `dotnet-packaging-and-docs` (formerly Epic 07) — the NuGet Distribution scope only: per-project `VersionPrefix`, the `v*` tag-push `release.yml` flow in "Release flow" and "Use Case: Release 0.2.0", the manual `PublicAPI` move, and the "What triggers 1.0.0" policy. Package metadata, SourceLink, the PublicAPI analyzers, the smoke test's content, the examples, and the guides are untouched.

---

## Context

See [proposal.md](proposal.md) for motivation and [ADR-0007](../../../../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md) for the release policy.

## Goals

- Every PR title is a checked Conventional Commit, and that title is the PR's single commit on
  `main`.
- Each language declares its version in exactly one file; every package in that language takes its
  version from there.
- A release tool computes, from the merged titles and the paths they touched, which languages
  release and at what version, exactly as [ADR-0007](../../../../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md)
  prescribes, and refuses any state that would split MAJOR.MINOR across languages.
- One release PR shows every pending release (version bumps, changelogs, the .NET API diff).
  Merging it is the only way a stable release is tagged or published.
- A merged release publishes: three NuGet packages to GitHub Packages; three `.crate` files on the
  Rust GitHub Release; one npm package `@scmccart/plant` to GitHub Packages.
- A failed publish can be re-run for the same version.
- The old `v*` tag-push release path is gone.
- Contributors, maintainers, and consumers each have the documentation the epic lists.

## Non-Goals

- Pre-release versions (`-alpha.1`, release candidates). Would need an epic feature and an ADR
  amending ADR-0007.
- Publishing to nuget.org, crates.io, npmjs.com, or JSR (ADR-0007 §7: needs a new ADR).
- Changing repository settings from inside the repository. Squash-only merging, the required
  title check, up-to-date branches, and the `RELEASE_PR_TOKEN` secret are documented for the owner
  to apply.
- Validating that a title's *type* matches the change (ADR-0007 accepts this as a review duty).
- Porting any planner functionality to TypeScript. The skeleton is published as it stands.
- Changing how PR-validation prerelease packages behave, beyond reading the relocated version.

---

## Architecture Overview

This epic adds no planner, fact-store, or unification code. It adds one repository-level tool, three
workflows' worth of automation, and version/packaging configuration in each language folder.

| Project / Module | Role in this epic |
|------------------|-------------------|
| `tools/release/` (new, Deno) | The release tool. A pure core computes release plans, changelog text, and file edits; a thin shell runs `git` and `gh`. Lives at the repo root because it reads all three language folders, which no language folder may do (CLAUDE.md layering rule). |
| `.github/workflows/pr-title.yml` (new) | Runs `check-title` on every PR. |
| `.github/workflows/release.yml` (new) | Detects merged-but-untagged releases, runs each released language's gates → pack → tag/GitHub Release → publish, then refreshes the release PR. Also the manual re-publish entry point. |
| `.github/workflows/release-tool-validation.yml` (new) | `deno check/test/fmt/lint` for the tool, path-filtered on `tools/release/**` and the three version-declaration files. |
| `.github/workflows/dotnet-release.yml` | **Deleted.** |
| `.github/workflows/dotnet-validation.yml` | Prerelease job reads the version from MSBuild instead of hardcoding `0.1.0`; new step fails if any project under `dotnet/src` declares its own version. |
| `.github/workflows/rust-validation.yml` | Cargo commands gain `--locked`; new step runs `cargo package --workspace`. |
| `.github/workflows/typescript-validation.yml` | New step runs the dnt build. |
| `dotnet/Directory.Build.props` | Gains the single `<VersionPrefix>`; the three csproj files lose theirs. |
| `rust/Cargo.toml` | Drops `publish = false`; gains crate metadata and versioned internal dependencies. |
| `typescript/deno.json`, `typescript/src/mod.ts`, `typescript/build_npm.ts` | Package name, version, entry point, and the dnt build script. |
| `dotnet/CHANGELOG.md`, `rust/CHANGELOG.md`, `typescript/CHANGELOG.md` (new) | One changelog per language, written only by the tool. |
| `CONTRIBUTING.md`, `docs/guide/releasing.md` (new); `docs/guide/versioning.md`, root and per-language READMEs, `CLAUDE.md` | Guidance (see Spec Deltas). |

**Cross-cutting concerns**

- The tool follows the repo's patterns: functional core / imperative shell, failures as values
  (a tagged `Result`), no exceptions for expected failures.
- The tool has zero runtime dependencies beyond the Deno standard library (`@std/semver` is not
  needed: versions here are plain `X.Y.Z` triples and the tool rejects anything else).
- New dev-time dependency: `jsr:@deno/dnt` in `typescript/build_npm.ts` (spiked: builds the current
  skeleton to ESM + `.d.ts` + `package.json` with type-check).
- New secret: `RELEASE_PR_TOKEN` (fine-grained PAT or GitHub App token; contents + pull-requests
  write on this repository). Used **only** to push the release branch and open/edit the release PR,
  so that ordinary PR workflows run on it. Tagging, GitHub Releases, and package publishing use the
  default `GITHUB_TOKEN`.
- Spiked Rust facts this design relies on: `cargo package --workspace` fails today because
  internal path dependencies carry no version requirement; with a requirement added it still fails
  while `publish = false` (cargo resolves the sibling crates against crates.io); with
  `publish = false` removed it packages and verifies all three crates against each other.

### Version declarations — one per language

| Language | The one declaration | How packages inherit it | Files that mirror it (tool-written, CI-checked) |
|----------|--------------------|--------------------------|-------------------------------------------------|
| .NET | `dotnet/Directory.Build.props` → `<VersionPrefix>` | MSBuild import; csproj files declare no `Version*` property | none |
| Rust | `rust/Cargo.toml` → `[workspace.package] version` | `version.workspace = true` in every crate | same file: `[workspace.dependencies] plant-unification` / `plant-fact-store` `version = "=X.Y.Z"`; `rust/Cargo.lock` entries for the three crates |
| TypeScript | `typescript/deno.json` → `"version"` | `build_npm.ts` reads it into the generated `package.json` | none |

"Exactly one place" is read as: one declaration a human would ever look at or the tool reads as
truth. The Rust mirrors exist because Cargo requires a version requirement on packaged path
dependencies and records member versions in the lockfile; the tool rewrites them in the same edit,
and `cargo … --locked` plus `cargo package` in CI fail if they drift. The requirement is exact
(`=X.Y.Z`) because crates of one release are only ever tested together.

Rust `Cargo.toml` after this epic (relevant parts):

```toml
[workspace.package]
version = "0.1.0"
edition = "2024"
rust-version = "1.85"
license = "MIT"
repository = "https://github.com/scmccart/PlanT"

[workspace.dependencies]
plant-unification = { path = "crates/plant-unification", version = "=0.1.0" }
plant-fact-store = { path = "crates/plant-fact-store", version = "=0.1.0" }
```

Crates reference siblings as `plant-unification.workspace = true`, inherit `license` and
`repository`, and each gains a one-line `description`.

---

## Key Types and Interfaces

All new types live in `tools/release/`. TypeScript, `readonly` fields, tagged unions.

### New Types

| Type | Kind | Module | Purpose |
|------|------|--------|---------|
| `Language` | union `"dotnet" \| "rust" \| "typescript"` | `core/language.ts` | The release components. Also fixes each one's folder, tag prefix (`<language>-v`), declaration file, and changelog path. |
| `Version` | record `{major, minor, patch}` | `core/version.ts` | Parsed `X.Y.Z`. `parse` rejects prerelease/build suffixes. `bumpPatch`, `bumpMinor`, `bumpMajor`, `sameMinor`. |
| `CommitType` | union of the allowed types | `core/title.ts` | `feat fix perf deps docs test ci chore refactor build style`. There is no `revert` type (see `levelOf`). |
| `Title` | record `{type, scope?, breaking, subject, pr?}` | `core/title.ts` | A parsed PR title / squash subject. `pr` is the trailing `(#123)` if present. |
| `Level` | union `"none" \| "patch" \| "minor" \| "breaking"` | `core/policy.ts` | What one commit asks for, before the pre-1.0 rule is applied. |
| `Commit` | record `{sha, title: Title \| null, breakingFooter, files}` | `core/policy.ts` | One first-parent commit on `main`. `title` is `null` when the subject is not a valid title; such commits never release anything. |
| `Released` | `Record<Language, {version, ref}>` | `core/policy.ts` | Each language's last release: its newest `<language>-vX.Y.Z` tag, or `0.1.0` at `v0.1.0` when it has none. |
| `LanguageRelease` | record `{language, from, to, entries, alignmentOnly}` | `core/policy.ts` | One language's pending release. `alignmentOnly` is true when it releases solely to keep MAJOR.MINOR shared. |
| `ReleasePlan` | record `{releases: LanguageRelease[]}` | `core/policy.ts` | Empty `releases` means nothing to release. |
| `PendingTag` | record `{language, version, tag, sha}` | `core/detect.ts` | A declared version with no tag yet; `sha` is the commit that changed that language's declared version. |
| `ReleaseError` | tagged union | `core/errors.ts` | See Error Handling. |
| `Result<T>` | `{ok: true, value} \| {ok: false, error: ReleaseError}` | `core/result.ts` | Railway type for every fallible core function. |
| `Git`, `GitHub` | interfaces | `shell/ports.ts` | The shell's two effect ports (`git` CLI, `gh` CLI), faked in tests. |

Core functions (all pure):

| Function | Signature | Notes |
|----------|-----------|-------|
| `parseTitle` | `(text) → Result<Title>` | Grammar: `type(scope)!: subject`, scope and `!` optional. Type must be a `CommitType`; scope, if present, must be in the scope list; subject non-empty. GitHub's default `Revert "…"` title is `InvalidTitle` like any other non-conforming title. |
| `levelOf` | `(commit) → Level` | `breaking` if `!` or a `BREAKING CHANGE:` / `BREAKING-CHANGE:` footer; else `minor` for `feat`; `patch` for `fix`, `perf`, `deps`; else `none`. Reverts get no rule of their own — what a revert means for consumers is too situational — so the author titles a revert PR by its effect: `fix: revert …` to ship a patch, `feat!: …` if it removes released surface, `chore: revert …` if the reverted change was never released. |
| `affected` | `(files) → Set<Language>` | A language is affected if any file is under its folder. Any file under `corpus/` or `fixtures/` affects all three. Nothing else affects any. |
| `plan` | `(released, commitsByLanguage) → Result<ReleasePlan>` | The policy. Below. |
| `detect` | `(released, declared, declSha) → Result<PendingTag[]>` | Below. |
| `renderChangelogSection` | `(release, date) → string` | Groups entries: Breaking Changes, Features, Fixes, Performance, Dependencies. Each entry is `subject (#pr)`, linked. An `alignmentOnly` release gets one fixed sentence instead. |
| `prependChangelog`, `extractSection` | text → text | Insert a new section under the file header; pull one version's section back out for the GitHub Release notes. |
| `setDotnetVersion`, `setRustVersion`, `setRustLockVersion`, `setDenoVersion`, `read…Version` | text → `Result<text>` / `Result<Version>` | Targeted text edits that preserve formatting and comments. Fail with `DeclarationMissing` when the expected element is absent. |
| `shipPublicApi` | `(shipped, unshipped) → {shipped, unshipped}` | Appends Unshipped entries to Shipped (ordinal sort, `#nullable enable` header kept), removes entries named by `*REMOVED*` lines, resets Unshipped to the header. |
| `renderPrBody` | `(plan) → string` | Table of language / from → to, then each changelog section. |

**The `plan` algorithm**

Input per language: the commits on `main` after that language's last release ref, first-parent,
oldest first. A commit *counts for* language L if `affected(files)` contains L and
`levelOf(commit) ≠ none`.

1. If the three `released` versions do not share MAJOR.MINOR → `Err(MinorMismatch)`.
2. Let `top` be the highest level among commits that count for any language.
3. `top = none` → empty plan.
4. `top = patch` → each language with at least one counting commit releases `patch + 1`. Others are
   absent from the plan.
5. `top = minor`, or `top = breaking` while `major = 0` → every language releases
   `major.(minor+1).0`.
6. `top = breaking` and `major ≥ 1` → every language releases `(major+1).0.0`.
7. In steps 5–6 a language with no counting commits is `alignmentOnly`.
8. Each release's `entries` are that language's counting commits.

**The `detect` algorithm**

1. Read each language's declared version.
2. If the three declared versions do not share MAJOR.MINOR → `Err(MinorMismatch)`.
3. A language is pending when `declared ≠ released.version`. If `declared` is not exactly
   `bumpPatch`, `bumpMinor`, or `bumpMajor` of `released.version` → `Err(DeclarationDrift)`.
4. Return one `PendingTag` per pending language. `sha` is the newest first-parent commit on `main`
   whose parsed declared version differs from its parent's — not merely the last commit touching
   the file, since `rust/Cargo.toml`, `deno.json`, and `Directory.Build.props` also hold
   dependencies and build settings.

`detect` is what makes "merged the release PR" observable: no labels, no PR lookups, no stored
state. It is also why a failed run heals itself — the version is still declared and still untagged
on the next run.

### CLI (`tools/release/main.ts`)

| Command | Used by | Does |
|---------|---------|------|
| `check-title` | `pr-title.yml` | Reads the title from env `PR_TITLE`. Exit 0, or exit 1 printing the expected format, allowed types, and allowed scopes. |
| `detect` | `release.yml` | Prints `PendingTag[]` as JSON to `$GITHUB_OUTPUT`. |
| `release-pr` | `release.yml` | Computes the plan; writes bumps, changelogs, PublicAPI move; force-pushes branch `release/next`; creates or edits the PR; closes it if the plan is empty. |
| `notes <language> <version>` | `release.yml` | Prints that version's changelog section. |
| `plan` | humans | Dry run: prints the plan; touches nothing. |

Allowed scopes: `dotnet`, `rust`, `typescript`, `corpus`, `fixtures`, `docs`, `ci`, `release`,
`deps`. Scope is descriptive only; paths decide what releases.

### Modified Types

None in any library. Configuration changes are listed in the Architecture Overview.

### TypeScript package shape

- `deno.json` gains `"name": "@scmccart/plant"`, `"version": "0.1.0"`, `"exports": "./src/mod.ts"`.
- `src/mod.ts` (new) re-exports the three layers as namespaces: `unification`, `factStore`,
  `planner`. The TypeScript port epic may revise this shape while the version is below 1.0.
- `build_npm.ts` runs dnt: entry point `./src/mod.ts`, ESM only, no shims, type-check on, output
  `typescript/npm/` (git-ignored). Generated `package.json` carries name, version, `license: MIT`,
  `repository` (required for GitHub Packages to attach the package to this repo), and
  `publishConfig.registry = https://npm.pkg.github.com`.

---

## Data Flow / Sequence

### Use Case: A PR title is checked

1. `pr-title.yml` fires on `pull_request_target` (`opened`, `edited`, `reopened`, `synchronize`).
   It checks out `main` (never PR code) and passes the title through env `PR_TITLE`.
2. `deno run tools/release/main.ts check-title` → pass, or fail with the expected format.
3. Because the workflow is read from `main`, it first runs on PRs opened after this epic merges.

### Use Case: A releasable change merges

1. Push to `main` starts `release.yml` (concurrency group `release`, never cancelled).
2. Job `detect` finds nothing pending.
3. Job `release-pr` (needs every earlier job; runs when none failed):
   1. Resolve `Released` from tags; read commits per language with their file lists.
   2. `plan(...)`. On `Err`, fail the job with the message. On an empty plan, close any open
      release PR and stop.
   3. From a fresh checkout of `main`, apply: version edits (and Rust mirrors), a new section in
      each releasing language's `CHANGELOG.md`, and — if .NET is releasing — `shipPublicApi` on all
      three packages.
   4. Commit as `chore: release dotnet 0.2.0, rust 0.2.0, typescript 0.2.0` (listing only the
      releasing languages), force-push `release/next` with `RELEASE_PR_TOKEN`, create or edit the PR
      with the same title, body from `renderPrBody`, label `release`.
4. The normal validation workflows and the title check run on the release PR.

The branch is rebuilt from `main` every time, so the PR never conflicts and never carries manual
commits. Editing it by hand is unsupported; `detect` rejects hand-edits that break the policy.

### Use Case: The release PR merges

1. Push to `main` starts `release.yml`. `detect` returns e.g. three `PendingTag`s.
2. For each pending language its job runs at `PendingTag.sha`:
   - **`release-dotnet`**: restore → build (Release, `ContinuousIntegrationBuild`) → test → pack
     all three projects → smoke test (temp project, local feed, installs `PlanT`, `PlanT.Storage`,
     `PlanT.Storage.Files` at the version, compiles the quick-start snippet) →
     `gh release create dotnet-vX.Y.Z --target <sha>` with notes and the `.nupkg` + `.snupkg`
     files → `dotnet nuget push --skip-duplicate`.
   - **`release-rust`**: `cargo build`, `test`, `clippy -D warnings`, `fmt --check` (all
     `--locked`) → `cargo package --workspace --locked` (verifies each crate against its packaged
     siblings) → `gh release create rust-vX.Y.Z` with notes and the three `.crate` files.
   - **`release-typescript`**: `deno check`, `test`, `fmt --check`, `lint` → `deno run -A
     build_npm.ts` → `npm pack`; install the tarball into a temp project, `import` it under Node,
     and type-check a one-line consumer with `tsc` → `gh release create typescript-vX.Y.Z` with notes → `npm publish` unless
     `npm view @scmccart/plant@X.Y.Z` already finds it.
3. Order inside every job is fixed: **notes → gates → package → smoke → tag + GitHub Release →
   registry publish.** `notes` comes first so a version with no changelog section
   (`NotesMissing`) stops before any work. A gate failure leaves no tag. The tag exists before anything reaches a feed.
4. `release-pr` runs last. With every tag now present it finds an empty plan (or only changes that
   merged after the release PR) and closes or refreshes the PR accordingly.

Release titles: `PlanT for .NET X.Y.Z`, `PlanT for Rust X.Y.Z`, `PlanT for TypeScript X.Y.Z`.

### Use Case: A `fix` that touches only `rust/`

`plan` step 4: only Rust is in the plan. The release PR changes only `rust/Cargo.toml`,
`rust/Cargo.lock`, `rust/CHANGELOG.md`. On merge only `release-rust` runs; .NET and TypeScript keep
their versions, tags, and packages.

### Use Case: Recovering a failed release

Automatic runs always release at `PendingTag.sha` (the release PR's commit), never at the run's own
commit. Otherwise an unrelated PR merged moments after the release PR could be swept, unlisted,
into the tagged version when GitHub collapses queued runs.

- **Transient failure before the tag** (flaky gate, runner fault): nothing was tagged or
  published. Re-run the failed job; any later push also retries, because `detect` still reports the
  version.
- **Real failure before the tag** (the release commit itself cannot pass its gates — unlikely,
  since the release PR passed the same gates). Which repair is correct depends on whether any
  language tagged, because the per-language jobs are independent and a multi-language release
  fails in part far more often than as a whole:
  - *No language tagged*: revert the release commit with a `chore: …` title (which releases
    nothing and returns every declaration to its released version), merge the fix, and let a fresh
    release PR appear that lists the fix.
  - *Some language tagged*: roll forward — set every declaration to the highest already-tagged
    version and merge that, so the language that did not tag releases and catches up. Do **not**
    revert: the revert would put every declaration below a published tag, which is exactly the
    `DeclarationDrift` state, and since every release job needs `detect`, no automated run would
    succeed again — including the merge of the fix.
  - *Already reverted after a language tagged*: revert the revert. The revert removed the
    changelog sections as well as the version bumps, so nudging declarations forward from here
    does not recover: moving one gives `MinorMismatch`, moving all three gives `NotesMissing` at
    the notes gate. Restoring the release commit's content — declarations and changelog sections
    together — lets the untagged language release and catch up.

  Either way the tag is never placed on a commit other than a reviewed release commit, so the
  tagged code and its changelog always agree.

  *(Amended after implementation, following the branch-level review. The original text prescribed
  the revert unconditionally, on the premise that a release fails as a unit. It does not: the
  three release jobs run independently. Verified — after the unconditional revert, `detect`
  reports `DeclarationDrift` on every subsequent push and the repository cannot release again;
  after rolling forward, it reports exactly the untagged language as pending and the release
  completes.)*
- **Failed after the tag** (registry push failed): run `release.yml` manually
  (`workflow_dispatch`, inputs `language` and `version`). It checks out the existing tag, repeats
  gates → package → smoke, uploads assets with `gh release upload --clobber`, and publishes with
  the same duplicate-tolerant commands. A version that was never tagged fails with `TagNotFound`.

### Use Case: First run after this epic merges

No `<language>-v*` tags exist, so every language's last release is `0.1.0` at `v0.1.0`. Commits
between `v0.1.0` and this epic have non-conventional subjects (`Epic 13: …`), so they parse to
`title = null` and release nothing. The first release PR appears when the first counting commit
merges. Whether that is this epic's own PR is the maintainer's choice of title at merge time: it
touches all three language folders, so `feat: …` yields a `0.2.0` release PR for every language,
while `chore: …` yields none. `v0.1.0` is never moved, re-tagged, or re-released.

---

## Error Handling Strategy

Failures are values in the core; the shell turns an `Err` into a non-zero exit plus a GitHub
`::error::` annotation. The core never throws for these.

- **New error cases** (`ReleaseError`):
  - `InvalidTitle {text, reason}` — `check-title` only. In commit history an invalid subject is not
    an error; it is a non-releasable commit.
  - `MinorMismatch {versions}` — released or declared versions disagree on MAJOR.MINOR. Message
    names each language's version and says which to correct. This is the epic's "refused with a
    message explaining the mismatch".
  - `DeclarationDrift {language, released, declared}` — declared version is not a legal next
    version (went backwards, skipped, or was hand-edited).
  - `DeclarationMissing {language, file}` — the version element is absent from the declaration
    file.
  - `TagNotFound {tag}` — a manual run asked for a version that was never tagged.
  - `NoReleaseCommit {language, tag, tagged, declared}` — a language's declared version differs
    from its released one, but no first-parent commit between the release ref and `HEAD` changed
    that declaration, so there is no commit to release at. The release ref and the branch disagree
    about history: a tag cut against a commit whose declaration already held another version, or a
    branch reset behind its own release tag. *(Added during implementation. `detect` step 4 assumes
    a pending language has a commit that made it pending; that assumption is reachable-false from
    an operator action, and without this case the core threw instead of returning a value.)*
  - `NotesMissing {language, version}` — the language's `CHANGELOG.md` has no section for the
    version about to be tagged (a version bumped by hand rather than by the release PR). Raised by
    `notes`, which the release job runs before its gates, so nothing is tagged.
  - `InvalidVersion {text}` — a tag or declaration is not plain `X.Y.Z`.
- **Error production boundaries**: all of the above are created in the core. The shell adds process
  failures (`git`/`gh` exiting non-zero, or a binary that cannot be spawned at all), surfaced
  verbatim and fatal, and its own operational failures — a missing `RELEASE_PR_TOKEN`, a
  `$GITHUB_OUTPUT` path it cannot write, a command line it cannot parse. Every one of them is
  reported the same way a core `Err` is: a non-zero exit with a `::error::` annotation, never an
  uncaught exception.
- **User-visible failures**: the failed check on a PR (`InvalidTitle`), or a failed `release.yml`
  run whose annotation carries the message. A refused release changes nothing: no branch push, no
  tag, no publish.

---

## Testing Approach

- **Unit tests** (`tools/release/tests/`, `deno test`), table-driven:
  - `parseTitle`: valid forms (with/without scope, `!`), each rejection reason, `(#123)` capture, GitHub's default
    `Revert "…"` title rejected.
  - `levelOf`: every type and both breaking markers.
  - `affected`: single language, corpus/fixtures → all, docs/tools/workflows → none, mixed.
  - `plan`: one case per Change-Driven Release Scope story, plus pre-1.0 vs post-1.0 breaking,
    diverged patch numbers going into a minor release, `alignmentOnly` marking, non-releasable-only
    windows, `MinorMismatch`.
  - `detect`: steady state, each legal bump, drift, mismatch, mixed pending/steady.
  - Declaration editors: run against copies of the real files' text; assert only the version
    changed (formatting and comments preserved); `DeclarationMissing`.
  - `shipPublicApi`: append + sort, `*REMOVED*`, empty Unshipped, header preserved.
  - Changelog: render, prepend to empty and non-empty files, `extractSection` round-trip.
- **Repository conformance test** (in the tool's suite): reads the three real declaration files and
  asserts each parses and all share MAJOR.MINOR. This is why the tool's workflow also triggers on
  those files.
- **Integration tests**: the shell against a temporary git repository (real `git`, fake `GitHub`):
  build history with tags, run `release-pr`, assert the commit contents and PR calls; then apply
  it, run `detect`, assert the `PendingTag`s and their shas.
- **Per-language CI additions** double as packaging tests on every PR: the csproj version-override
  check, `cargo package --workspace --locked`, and the dnt build.
- **Not unit-testable, verified at rollout**: the workflow YAML and registry pushes. The plan will
  carry a rollout checklist (first title check, first release PR, first tags/releases, packages
  visible in both feeds, a manual re-publish of an existing version, install from each channel).

---

## Spec Deltas

This repository has no `docs/specs/` (see `rust-port`, `post-port-hardening`, and `cross-language-equality-and-rendering-parity`), so there is no spec baseline to
drift-check. The release process's observable contract lands in three living documents:
`docs/guide/releasing.md` (new), `CONTRIBUTING.md` (new), and `docs/guide/versioning.md`.

### `CONTRIBUTING.md` (new)

#### ADDED Requirements

##### Requirement: PR titles are checked
The repository SHALL fail a check on any pull request whose title is not
`type(scope)!: subject` with an allowed type, an optional allowed scope, and an optional `!`.

###### Scenario: Invalid title
- GIVEN an open PR titled `Epic 16 stuff`
- WHEN the title check runs
- THEN it fails and its output shows the expected format, the allowed types, and the allowed scopes

###### Scenario: Scoped title
- GIVEN a PR titled `fix(rust): handle empty goal`
- WHEN the title check runs
- THEN it passes

###### Scenario: Title edited
- GIVEN a PR whose title check failed
- WHEN the author edits the title to `docs: clarify corpus format`
- THEN the check re-runs and passes

##### Requirement: One commit per PR
A merged PR SHALL appear on `main` as one commit whose subject is the PR title.

###### Scenario: Squash merge
- GIVEN the documented repository settings are applied
- WHEN a PR with five commits titled `feat: add plan repair` is merged
- THEN `main` gains exactly one commit, with subject `feat: add plan repair (#N)`

### `docs/guide/releasing.md` (new)

#### ADDED Requirements

##### Requirement: Features release every language
A merged `feat` that touches any language folder, `corpus/`, or `fixtures/` SHALL put every
language in the release PR at the same new `X.(Y+1).0`.

###### Scenario: Feature in one language
- GIVEN dotnet 0.2.1, rust 0.2.3, typescript 0.2.0 are the latest releases
- WHEN `feat(rust): add plan repair`, touching only `rust/`, merges
- THEN the release PR lists dotnet, rust, and typescript, each at 0.3.0
- AND the dotnet and typescript changelog sections state they contain no changes and were released to keep MAJOR.MINOR aligned

##### Requirement: Breaking changes release every language
A merged breaking change (title `!` or `BREAKING CHANGE:` footer) touching a language or the shared
contract SHALL release every language at the next minor while the version is below 1.0.0, and at
the next major from 1.0.0 on.

###### Scenario: Pre-1.0
- GIVEN all languages at 0.3.x
- WHEN `fix(dotnet)!: rename Planner.Plan` merges
- THEN the release PR lists every language at 0.4.0

###### Scenario: Post-1.0
- GIVEN all languages at 1.2.x
- WHEN the same title merges
- THEN the release PR lists every language at 2.0.0

##### Requirement: Patch-level changes release only affected languages
A merged `fix`, `perf`, or `deps` SHALL release only the languages whose folders it touches, each
at its own next patch.

###### Scenario: Single-language fix
- GIVEN dotnet 0.3.0, rust 0.3.1, typescript 0.3.0
- WHEN `fix(rust): …` touching only `rust/` merges
- THEN the release PR lists only rust, at 0.3.2

##### Requirement: Shared-contract changes affect every language
A merged patch-level change touching `corpus/` or `fixtures/` SHALL release every language at its
own next patch.

###### Scenario: Corpus fix
- GIVEN dotnet 0.3.0, rust 0.3.2, typescript 0.3.0
- WHEN `fix(corpus): correct expected plan cost` touching only `corpus/` merges
- THEN the release PR lists dotnet 0.3.1, rust 0.3.3, typescript 0.3.1

##### Requirement: Non-releasable merges release nothing
A merge SHALL NOT open or change a release PR when its type is not releasable and it is not
breaking, or when it touches no language folder, `corpus/`, or `fixtures/`.

###### Scenario: Docs-only
- GIVEN no open release PR
- WHEN `docs: fix typo` merges
- THEN no release PR is opened

###### Scenario: Releasable type, no language touched
- GIVEN no open release PR
- WHEN `fix(ci): repair cache key`, touching only `.github/`, merges
- THEN no release PR is opened

##### Requirement: One release PR
After a releasable merge there SHALL be exactly one open release PR, showing each releasing
language's old and new version, its version-declaration bump, and its changelog entry grouped by
change type with a link to each contributing PR.

###### Scenario: Second merge updates the same PR
- GIVEN an open release PR listing rust 0.3.2
- WHEN `fix(dotnet): …` merges
- THEN the same PR now lists rust 0.3.2 and dotnet 0.3.1, and no second release PR exists

##### Requirement: The .NET release PR carries the API diff
When .NET is releasing, the release PR SHALL move every `PublicAPI.Unshipped.txt` entry into
`PublicAPI.Shipped.txt` for all three .NET packages.

###### Scenario: Unshipped entries
- GIVEN `PlanT/PublicAPI.Unshipped.txt` lists two new members
- WHEN the release PR including dotnet is generated
- THEN its diff adds those two members to `PublicAPI.Shipped.txt` and leaves `PublicAPI.Unshipped.txt` with only `#nullable enable`

##### Requirement: The release PR passes the releasing languages' gates
Every releasing language's validation workflow SHALL run on the release PR and pass with the bumped
version, including lockfile consistency.

###### Scenario: Rust lockfile
- GIVEN a release PR bumping rust to 0.3.2
- WHEN Rust validation runs on it with `--locked`
- THEN it passes, and `rust/Cargo.lock` in the PR records the three crates at 0.3.2

##### Requirement: Merging is the only release trigger
No stable tag, GitHub Release, or package SHALL be created before the release PR merges.

###### Scenario: Open release PR
- GIVEN a release PR has been open for a week
- THEN no `<language>-v` tag, GitHub Release, or feed package exists for its versions

###### Scenario: Old tag-push path is gone
- GIVEN this epic has landed
- WHEN someone pushes a tag `v0.9.9`
- THEN no workflow runs and nothing is published

##### Requirement: One tag and one GitHub Release per released language
Merging the release PR SHALL create, for each language it lists, the tag `<language>-vX.Y.Z` and a
GitHub Release whose notes are that language's changelog entry.

###### Scenario: Rust-only release
- GIVEN a release PR listing only rust 0.3.2
- WHEN it merges and the release run succeeds
- THEN tag `rust-v0.3.2` and release "PlanT for Rust 0.3.2" exist
- AND no new dotnet or typescript tag, release, or package exists

##### Requirement: Mixed MAJOR.MINOR is refused
The release process SHALL refuse to open a release PR, tag, or publish when the languages' versions
would not share MAJOR.MINOR, with a message naming each language's version.

###### Scenario: Hand-edited declaration
- GIVEN `rust/Cargo.toml` on `main` is hand-edited to 0.4.0 while the others declare 0.3.x
- WHEN the release workflow runs
- THEN it fails with a message listing dotnet 0.3.x, rust 0.4.0, typescript 0.3.x, and nothing is tagged or published

##### Requirement: Gates precede publishing
A language's release SHALL NOT be tagged or published unless its build/test/lint gates and its
package smoke check passed in the same run.

###### Scenario: Failing test at release
- GIVEN a merged release PR listing dotnet 0.3.1
- WHEN a .NET test fails in the release run
- THEN no `dotnet-v0.3.1` tag or release exists and nothing was pushed to the NuGet feed

##### Requirement: .NET packages are published and attached
A .NET release SHALL publish `PlanT`, `PlanT.Storage`, and `PlanT.Storage.Files` at the release
version to the GitHub Packages NuGet feed and attach their `.nupkg` and `.snupkg` files to the
GitHub Release.

###### Scenario: Install
- GIVEN dotnet 0.3.0 was released
- WHEN a consumer with the feed configured runs `dotnet add package PlanT.Storage.Files --version 0.3.0`
- THEN the package and its `PlanT.Storage` and `PlanT` dependencies restore at 0.3.0

##### Requirement: Rust crates are attached and tag-addressable
A Rust release SHALL attach `plant-unification`, `plant-fact-store`, and `plant-planner` `.crate`
files at the release version to the GitHub Release.

###### Scenario: Git dependency
- GIVEN rust 0.3.0 was released
- WHEN a consumer declares `plant-planner = { git = "https://github.com/scmccart/PlanT", tag = "rust-v0.3.0" }`
- THEN `cargo build` resolves `plant-planner 0.3.0`

##### Requirement: The TypeScript package is published
A TypeScript release SHALL publish `@scmccart/plant` at the release version, with type
declarations, to the GitHub Packages npm feed.

###### Scenario: Node consumer
- GIVEN typescript 0.3.0 was released
- WHEN a consumer with the registry configured runs `npm install @scmccart/plant@0.3.0` in a project without Deno
- THEN `import { planner } from "@scmccart/plant"` type-checks with `tsc` and loads under Node

##### Requirement: A failed publish can be re-run
The release workflow SHALL offer a manual run, by language and version, that re-publishes an
existing tag without creating a new version, and that succeeds when some or all artifacts already
exist.

###### Scenario: Feed outage
- GIVEN `dotnet-v0.3.1` was tagged but the NuGet push failed
- WHEN the maintainer runs the release workflow manually with `dotnet` and `0.3.1`
- THEN the three packages appear in the feed at 0.3.1 and no new tag or version exists

###### Scenario: Already published
- GIVEN dotnet 0.3.1 is fully published
- WHEN the same manual run is repeated
- THEN it succeeds and changes nothing

##### Requirement: Repository settings are documented
`docs/guide/releasing.md` SHALL list the settings the owner applies outside the repository —
squash-only merging with the PR title as commit message, the title check as a required status,
"require branches to be up to date before merging" (so a release PR that predates a later merge
cannot be merged until the tool has rebuilt it), and the `RELEASE_PR_TOKEN` secret with its scopes
— and how to verify each.

### `docs/guide/versioning.md`

#### ADDED Requirements

##### Requirement: One version per language
All packages of one language in a release SHALL report the same version.

###### Scenario: .NET packages
- GIVEN dotnet 0.3.1 was released
- THEN `PlanT`, `PlanT.Storage`, and `PlanT.Storage.Files` in the feed are all 0.3.1

##### Requirement: Shared MAJOR.MINOR
The latest releases of all languages SHALL share MAJOR.MINOR; the document SHALL state that
MAJOR.MINOR is comparable across languages and patch numbers are not.

###### Scenario: After any release run
- GIVEN any successful release run
- THEN the newest `dotnet-v`, `rust-v`, and `typescript-v` tags agree on MAJOR.MINOR

##### Requirement: Version overrides fail CI
A .NET project under `dotnet/src` that declares its own `Version`, `VersionPrefix`, or
`PackageVersion` SHALL fail .NET validation.

###### Scenario: Override added
- GIVEN a PR adds `<VersionPrefix>0.9.0</VersionPrefix>` to `PlanT.Storage.csproj`
- THEN the .NET validation workflow fails naming the file

##### Requirement: Numbering continues from v0.1.0
The first automated release of each language SHALL be a successor of 0.1.0, and the `v0.1.0` tag
SHALL remain unchanged.

###### Scenario: First feature release
- GIVEN only tag `v0.1.0` exists
- WHEN the first `feat` touching a language merges and its release PR merges
- THEN tags `dotnet-v0.2.0`, `rust-v0.2.0`, `typescript-v0.2.0` exist and `v0.1.0` still points at its original commit

#### MODIFIED Requirements

##### Requirement: What triggers 1.0.0
Moving to `1.0.0` SHALL be a deliberate maintainer decision recorded in its own ADR; no PR title,
including a breaking one, moves a `0.x` version to `1.0.0`. (Replaces: "PlanT reaches 1.0.0 once
the `scenario-test-corpus` and the `benchmarking-and-performance` baselines both exist.")

###### Scenario: Breaking change below 1.0
- GIVEN all languages at 0.9.x
- WHEN a breaking change merges
- THEN the release PR lists 0.10.0, not 1.0.0

##### Requirement: Distribution channel
Stable releases SHALL be published only by merging the release PR, to GitHub Packages (NuGet and
npm) and, for Rust, as GitHub Release assets. PR-validation prerelease packages
(`X.Y.Z-prNN-<sha>`) remain a try-before-merge channel, are not releases, and take `X.Y.Z` from the
.NET version declaration. (Replaces the paragraph describing `release.yml` on `v*` tags.)

###### Scenario: PR prerelease
- GIVEN the .NET declaration says 0.3.1
- WHEN .NET validation runs on PR 42
- THEN the prerelease packages are versioned `0.3.1-pr42-<sha>` and the PR comment shows that version

##### Requirement: PublicAPI files as the mechanical input
At each .NET release the move of Unshipped entries to `PublicAPI.Shipped.txt` SHALL appear in the
release PR's diff, which is the API diff the maintainer reviews before merging. (Replaces: "what
the maintainer reviews before tagging.")

#### REMOVED Requirements

- `Release checklist` (the section) — removed because its steps are now either automated (version
  bump, PublicAPI move, smoke-compile of the quick-start) or replaced by reviewing the release PR;
  `docs/guide/releasing.md` takes its place.

### Other documentation changes (no behavioral requirement)

- Root `README.md`: per-language install summary, link to `CONTRIBUTING.md` and the guides; drop
  ".NET is the only released distribution".
- `dotnet/` install docs (in the root README today), `rust/README.md` (new), `typescript/README.md`:
  how to authenticate to and install from the feed, or depend on the Rust tag.
- `CLAUDE.md`: add `tools/` to Repository Layout with its build/test commands, note that release
  tooling is the one root-level code folder, and route it to the TypeScript agents.
- ADR-0007: already `Accepted`. At implementation, confirm it matches what was delivered; it is
  committed with this epic. Its phrase "release-please-style bot" covers the tool chosen here.

---

## Alternatives Considered

- **release-please as a Node library with a custom plugin** — rejected. Verified against
  release-please 17.11.2: the stock action cannot load custom plugins; `linked-versions` forces an
  identical X.Y.Z on every member (no divergent patches); `additional-paths` does not exist
  upstream and plugin hooks run only after commits are split by path, so attributing `corpus/` and
  `fixtures/` to every language means wrapping its GitHub commit iterator; its Rust support throws
  on `[workspace.package]` / `version.workspace = true` and so would not maintain `Cargo.lock`.
  That is a Node toolchain plus three workarounds bound to internals, with the policy hard to test
  in isolation.
- **Stock release-please-action plus guard scripts** — rejected. The policy would be spread across
  config, injected `Release-As` commits on `main`, and scripts, and shared-path attribution still
  has no answer.
- **Keep `publish = false` in the Rust workspace** — rejected. Spiked: only
  `cargo package --no-verify --exclude-lockfile` works, so the crates would never be compiled from
  their packaged form. The guard against crates.io is instead the absence of any token plus
  ADR-0007 §7.
- **Plain `tsc` emit for the npm package** — rejected for dnt, which rewrites `.ts` specifiers,
  generates `package.json` from `deno.json`, and type-checks the output, without adding
  `tsconfig.json`/`package.json` sources to the Deno tree.
- **Third-party title-check action** (`amannn/action-semantic-pull-request`) — rejected in favor
  of the tool's own `check-title`, so the grammar that gates PRs is the same tested code that later
  reads those titles from history.
- **Manual or dropped `PublicAPI` move** — rejected; the tool does it so the release PR is the API
  diff.
- **`deps` as a scope, or `fix:` only, for dependency updates** — rejected for a `deps:` type;
  dev-only bumps use `chore(deps):` and release nothing.
- **Release PR opened with `GITHUB_TOKEN`**, with checks dispatched manually or skipped — rejected
  for a dedicated `RELEASE_PR_TOKEN`, so the release PR is validated like any other PR.
- **Removing the PR prerelease channel** — rejected; it stays and reads the shared version.
- **Tag first, then run gates** — rejected. A gate failure would leave a permanent tag with no
  packages. Gates-first plus state-based `detect` means a failed run leaves nothing behind.
- **Detecting "release PR merged" via labels or PR lookups** — rejected for comparing declared
  versions with tags: stateless, idempotent, and independent of who opened the PR.

---

## Open Questions

| # | Question | Status |
|---|----------|--------|
| 1 | Are `perf` and `revert` patch-level releasable types? | Resolved — `perf` is patch-level. `revert` gets no rule and is not an allowed type: reverts are too situational, so the author titles the revert PR by its effect on consumers (user, 2026-09-17). |
| 2 | Form of the internal Rust dependency requirement. | Resolved — exact (`=X.Y.Z`), rewritten by the tool with the workspace version; a loose `"0"` was rejected because it lets `.crate` consumers mix minors (user, 2026-09-17). |
| 3 | TypeScript package entry point. | Resolved — a single `src/mod.ts` exporting `unification`, `factStore`, `planner` namespaces; three subpath exports rejected (user, 2026-09-17). |
| 4 | Release engine. | Resolved — own Deno tool at `tools/release/` (user, 2026-09-17). |
| 5 | Rust `publish = false`. | Resolved — dropped, for verified workspace packaging (user, 2026-09-17). |
| 6 | TypeScript npm build. | Resolved — dnt (user, 2026-09-17). |
| 7 | Who moves PublicAPI Unshipped → Shipped. | Resolved — the tool, inside the release PR (user, 2026-09-17). |
| 8 | Dependency-update titles. | Resolved — `deps:` type; dev-only bumps are `chore(deps):` (user, 2026-09-17). |
| 9 | How the release PR gets its checks. | Resolved — dedicated `RELEASE_PR_TOKEN` secret (user, 2026-09-17). |
| 10 | PR prerelease packages. | Resolved — kept; read the shared version (user, 2026-09-17). |

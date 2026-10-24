# Epic 15 — Automated Releases: Implementation Plan

> **Epic**: [`docs/epics/15-automated-releases.md`](../epics/15-automated-releases.md)
> **Design**: [`docs/designs/15-automated-releases-design.md`](../designs/15-automated-releases-design.md)
> **Status**: Implemented <!-- lifecycle: Draft → Approved → Implemented → Superseded by [plan](…) -->
> **Superseded in part by**: [`docs/plans/18-node-toolchain-migration-plan.md`](18-node-toolchain-migration-plan.md) — the TypeScript packaging and release-tool runtime tasks only
> **Supersedes**: [`docs/plans/07-dotnet-packaging-and-docs-plan.md`](07-dotnet-packaging-and-docs-plan.md) (the NuGet Distribution scope only: per-project versions, the `v*` tag-push release workflow, and the manual release checklist)

---

## Overview

The work splits into two streams that meet at the release workflow.

The **tool stream** (Tasks 1, 5–9) builds `tools/release/` from the inside out: the title grammar
first, because it is both the smallest useful deliverable (the PR title check) and the input type
of everything else; then the pure policy; then the text the tool writes; then the shell that
touches `git` and `gh`. Every core task is pure and table-tested, so the ADR-0007 policy is
executable long before any workflow exists.

The **packaging stream** (Tasks 2–4) makes each language declare its version once and package
cleanly, and adds the per-PR checks that keep it that way. These three tasks are independent of
each other and of Task 1, and may be done in parallel. Task 5 (the declaration editors) waits for
them because it is tested against the real files' text.

Task 10 joins the streams: `release.yml` replaces `dotnet-release.yml` in one commit, so the
repository never has two release routes or none. Documentation (Task 11) comes last so it
describes what was built. Nothing in this plan can be proven end to end before it is on `main`
with the owner's settings applied; the Rollout Checklist in Notes covers that and is the
maintainer's, not a task's.

---

## Verification Gates

Every task must leave the following passing before it is committed. Each language's gates are
required for tasks that touch that language's folder.

**Release tool** (from `tools/release/`) — required for every task that touches `tools/release/`
or any of the three version-declaration files:

- `deno check`
- `deno test --allow-read --allow-write --allow-run --allow-env`
- `deno fmt --check`
- `deno lint`

**.NET** (from `dotnet/`):

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

**Rust** (from `rust/`) — `--locked` from Task 3 on:

- `cargo build --workspace --locked`
- `cargo test --workspace --locked`
- `cargo clippy --workspace --all-targets --locked -- -D warnings`
- `cargo fmt --all --check`
- `cargo package --workspace --locked` (from Task 3 on)

**TypeScript** (from `typescript/`):

- `deno check`
- `deno test`
- `deno fmt --check`
- `deno lint`
- `deno run -A build_npm.ts` (from Task 4 on)

**Workflows**: there is no local gate for workflow YAML. Each task that edits a workflow lists what
to inspect; live verification is the Rollout Checklist.

---

## Task List

- [x] **Task 1: Release tool skeleton and the PR title check**
  Create `tools/release/` (own `deno.json` with the same fmt/lint settings as `typescript/`,
  `main.ts`, `src/core/`, `src/shell/`, `tests/`) with `core/result.ts` (`Result<T>`),
  `core/errors.ts` (`ReleaseError`, starting with `InvalidTitle` and `InvalidVersion`),
  `core/language.ts` (`Language` with each one's folder, tag prefix, declaration file, changelog
  path), `core/version.ts` (`Version`, `parse` rejecting prerelease/build suffixes, `bumpPatch`,
  `bumpMinor`, `bumpMajor`, `sameMinor`), and `core/title.ts` (`CommitType`, `Title`, `parseTitle`
  with the design's type and scope lists, `(#123)` capture, and no `revert` type). Add the
  `check-title` command reading env `PR_TITLE`, printing the expected format, allowed types, and
  allowed scopes on failure. Add `.github/workflows/pr-title.yml` (`pull_request_target` on
  `opened`, `edited`, `reopened`, `synchronize`; checks out `main`; title passed only through
  `env`) and `.github/workflows/release-tool-validation.yml` (path-filtered on `tools/release/**`,
  `dotnet/Directory.Build.props`, `rust/Cargo.toml`, `typescript/deno.json`, and itself). Add
  `tools/` to CLAUDE.md's Repository Layout and Build/Test sections and route it to the TypeScript
  agents. Done when table tests cover every valid form and rejection reason, including GitHub's
  default `Revert "…"` title, and `check-title` satisfies the `CONTRIBUTING.md` scenarios
  *Invalid title* and *Scoped title*.

- [x] **Task 2: .NET declares its version once**
  Move `<VersionPrefix>0.1.0</VersionPrefix>` into `dotnet/Directory.Build.props` and delete it
  from the three csproj files. In `dotnet-validation.yml`, add a step that fails, naming the file,
  if any project under `dotnet/src` declares `Version`, `VersionPrefix`, or `PackageVersion`; and
  make the prerelease job read the version with `dotnet msbuild -getProperty:VersionPrefix` so the
  package version and the PR comment no longer hardcode `0.1.0`. Done when packing all three
  projects locally yields `0.1.0` packages, the override check fails on a scratch csproj carrying a
  `VersionPrefix` (`versioning.md` scenario *Override added*) and passes on the real tree, and the
  prerelease step's version expression matches scenario *PR prerelease*.

- [x] **Task 3: Rust workspace packages cleanly**
  In `rust/Cargo.toml` drop `publish = false`, add `license` and `repository` to
  `[workspace.package]`, and add `plant-unification` and `plant-fact-store` to
  `[workspace.dependencies]` with `path` and `version = "=0.1.0"`. In each crate, remove
  `publish.workspace`, inherit `license` and `repository`, add a one-line `description`, and
  reference siblings as `<name>.workspace = true`. Add `--locked` to every cargo command in
  `rust-validation.yml` and a `cargo package --workspace --locked` step. Done when
  `cargo package --workspace --locked` produces three verified `.crate` files at 0.1.0 and the
  packaged `plant-planner` manifest shows `=0.1.0` requirements on its siblings.

- [x] **Task 4: TypeScript builds an npm package**
  Add `"name": "@scmccart/plant"`, `"version": "0.1.0"`, and `"exports": "./src/mod.ts"` to
  `typescript/deno.json`; add `src/mod.ts` exporting the `unification`, `factStore`, and `planner`
  namespaces; add `build_npm.ts` (dnt, entry `./src/mod.ts`, ESM only, no shims, type-check on,
  output `npm/`, version read from `deno.json`, `license`, `repository`, and
  `publishConfig.registry = https://npm.pkg.github.com` in the generated `package.json`);
  git-ignore `typescript/npm/`; add the dnt build as a step in `typescript-validation.yml`; extend
  the fmt/lint `include` lists to cover `build_npm.ts`. Done when the build emits
  `npm/esm/mod.js`, `npm/esm/mod.d.ts`, and a `package.json` named `@scmccart/plant` at 0.1.0, and
  a Node process can `import` the packed tarball from a temp project.

- [x] **Task 5: Declaration editors and the repository conformance test**
  Add `core/declarations.ts`: `readDotnetVersion`/`setDotnetVersion` (`<VersionPrefix>` in
  `Directory.Build.props`), `readRustVersion`/`setRustVersion` (`[workspace.package] version` plus
  the two `=X.Y.Z` sibling requirements in the same file), `setRustLockVersion` (the three crates'
  entries in `Cargo.lock`), `readDenoVersion`/`setDenoVersion`. All are text → `Result<text>` and
  fail with `DeclarationMissing` when the element is absent. Done when tests against copies of the
  real files' text show that only the version tokens change (comments and formatting preserved),
  each `DeclarationMissing` case is covered, and the conformance test reading the three real files
  asserts each parses and all share MAJOR.MINOR. After applying `setRustVersion` and
  `setRustLockVersion` to a scratch copy of `rust/`, `cargo build --workspace --locked` must pass
  there (design scenario *Rust lockfile*).
  Depends on: Task 1, Task 2, Task 3, Task 4

- [x] **Task 6: Release policy — `affected`, `levelOf`, `plan`**
  Add `core/policy.ts` with `Level`, `Commit`, `Released`, `LanguageRelease`, `ReleasePlan`,
  `affected`, `levelOf`, and `plan`, and `MinorMismatch` in `ReleaseError`, exactly as the
  design's algorithm steps 1–8 state. Done when table tests reproduce these `releasing.md`
  scenarios with the scenario's own versions: *Feature in one language* (including `alignmentOnly`
  for the other two), *Pre-1.0*, *Post-1.0*, *Single-language fix*, *Corpus fix*, *Docs-only*,
  *Releasable type, no language touched*; plus `perf` and `deps` as patch, a `BREAKING CHANGE:`
  footer, a commit with `title = null` releasing nothing, and `MinorMismatch` on mixed released
  versions.
  Depends on: Task 1

- [x] **Task 7: Changelog text, PublicAPI move, and PR body**
  Add `core/changelog.ts` (`renderChangelogSection` with groups Breaking Changes, Features, Fixes,
  Performance, Dependencies, each entry `subject (#pr)` linked to the PR, and the fixed
  alignment-only sentence; `prependChangelog`; `extractSection`), `core/public_api.ts`
  (`shipPublicApi`), and `renderPrBody`. Add `NotesMissing` to `ReleaseError`, returned by
  `extractSection` when the version has no section. Done when tests cover render for a mixed
  release and an alignment-only release, prepend to an empty and a non-empty file,
  `extractSection` round-trip and `NotesMissing`, and `shipPublicApi` for append-and-sort,
  `*REMOVED*` lines, empty Unshipped, and header preservation (scenario *Unshipped entries*).
  Depends on: Task 6

- [x] **Task 8: `detect`, the git shell, and the read-only commands**
  Add `core/detect.ts` (`PendingTag`, `detect`, `DeclarationDrift`), `shell/ports.ts` (`Git`,
  `GitHub`), and the real `Git` adapter: newest `<language>-vX.Y.Z` tag per language with the
  `v0.1.0` fallback, first-parent commits after a ref with their file lists and bodies, and the
  newest first-parent commit whose parsed declared version differs from its parent's. Wire the
  `plan`, `detect` (JSON to `$GITHUB_OUTPUT`), and `notes <language> <version>` commands. For the
  manual re-publish path, `detect --language <language> --version <version>` returns the existing
  tag as the single `PendingTag` or fails with `TagNotFound` (the design names the error but not
  the command that raises it; this flag is where it lives). Every
  `Err` exits non-zero with a `::error::` annotation. Done when `detect` table tests cover steady
  state, each legal bump, drift, mismatch (scenario *Hand-edited declaration*), and mixed
  pending/steady, and `TagNotFound`; and an integration test on a temporary git repository shows that a later commit
  editing a declaration file without changing its version does not move `PendingTag.sha`, and that
  a repository with only `v0.1.0` and non-conventional subjects yields an empty plan.
  Depends on: Task 5, Task 6, Task 7

- [x] **Task 9: The `release-pr` command**
  Add the real `GitHub` adapter over `gh` and the `release-pr` command: compute the plan; on an
  empty plan close any open release PR; otherwise, from a fresh checkout of `main`, apply version
  edits with Rust mirrors, prepend changelog sections, run `shipPublicApi` on all three .NET
  packages when .NET is releasing, commit as `chore: release <language> <version>, …`, force-push
  `release/next`, and create or edit the single PR (same title, `renderPrBody`, label `release`)
  using the token in env `RELEASE_PR_TOKEN`. Done when an integration test (real `git`, fake
  `GitHub`) shows: the commit's contents for a Rust-only plan touch only `rust/Cargo.toml`,
  `rust/Cargo.lock`, and `rust/CHANGELOG.md`; a second releasable commit updates the same PR rather
  than opening another (scenario *Second merge updates the same PR*); applying the commit and then
  running `detect` returns the expected `PendingTag`s; the generated title passes `parseTitle`; and
  an `Err` plan pushes nothing.
  Depends on: Task 8

- [x] **Task 10: `release.yml` replaces `dotnet-release.yml`**
  Add `.github/workflows/release.yml`: triggers `push` to `main` and `workflow_dispatch`
  (`language`, `version`); concurrency group `release`, never cancelled; permissions
  `contents: write`, `packages: write`. Jobs: `detect`; `release-dotnet`, `release-rust`,
  `release-typescript`, each conditional on its language being pending, each checking out
  `PendingTag.sha` and running in the fixed order notes → gates → package → smoke → tag + GitHub
  Release (with the design's titles and assets) → registry publish, with `--skip-duplicate` for
  NuGet and an `npm view` pre-check for npm; and `release-pr`, which needs all earlier jobs and
  runs only when none failed. The manual path calls `detect --language … --version …`, checks out the existing tag (failing
  with `TagNotFound` when it is absent), and uses `gh release upload --clobber`. The .NET smoke test
  installs all three packages and compiles the quick-start snippet carried over from
  `dotnet-release.yml`; the TypeScript smoke imports the tarball under Node and type-checks a
  one-line consumer with `tsc`. Delete `dotnet-release.yml` in the same commit. Done when a review
  of the YAML confirms each job's step order, that no step interpolates untrusted text into a
  script, that `RELEASE_PR_TOKEN` is referenced only by the `release-pr` job, and that no workflow
  triggers on `v*` tags (scenario *Old tag-push path is gone*).
  Depends on: Task 2, Task 3, Task 4, Task 9

- [x] **Task 11: Contributor, maintainer, and consumer documentation**
  Write `CONTRIBUTING.md` (title format, types and their bumps, how paths decide which languages
  release, scopes, how to title a revert by its effect) and `docs/guide/releasing.md` (how a
  release is cut, how shared MAJOR.MINOR is kept and refused, both recovery procedures, and the
  owner-applied settings — squash-only with PR title as message, required title check, up-to-date
  branches, `RELEASE_PR_TOKEN` and its scopes — each with how to verify it). Apply the design's
  `versioning.md` deltas (ADDED requirements, the three MODIFIED requirements with their
  replacement text, removal of the Release checklist). Update the root `README.md`, add
  `rust/README.md`, and update `typescript/README.md` with per-language authentication and install
  instructions, including the Rust tag dependency, and the statement that MAJOR.MINOR is comparable
  across languages and patch numbers are not. Do not mention Dependabot. Confirm ADR-0007 matches
  what was delivered. Done when every requirement under the design's Spec Deltas is stated in its
  target document and every story in the epic's *Contributor and Consumer Guidance* and *Decision Record* features can be answered by pointing
  at a section.
  Depends on: Task 10

---

## Notes

**Parallelism.** Tasks 2, 3, and 4 are independent of each other and of Tasks 1 and 6. Task 6 needs
only Task 1.

**Agent routing.** `tools/release/` → typescript-engineer / typescript-tester; Task 2 →
csharp-engineer; Task 3 → rust-engineer; Task 4 → typescript-engineer; Task 11 →
software-architect.

**The implementing PR's own title.** The title check runs from `main`, so it does not run on the
PR that introduces it. That PR touches all three language folders: titled `feat: …` it produces a
`0.2.0` release PR for every language as soon as it merges; titled `chore: …` it produces none.
This is the maintainer's choice at merge time.

**Commits in this plan.** `tools/` commits before the merge need not be conventional; after squash
only the PR title reaches `main`.

**Risks.**
- The Rust `Cargo.lock` text edit must match what cargo itself would write; Task 5's scratch
  `--locked` build is the guard.
- dnt is fetched from JSR at build time; the TypeScript validation and release jobs need network
  access to `jsr.io` and `registry.npmjs.org`.
- GitHub Packages for npm requires the scope to equal the lowercase repository owner
  (`@scmccart`).

**Rollout Checklist** (maintainer, after merge; not an implementation task).
1. Apply the settings in `docs/guide/releasing.md`; create `RELEASE_PR_TOKEN`.
2. Open a PR with a bad title: the check fails and shows the format. Fix the title: it passes.
3. Merge a releasable PR: one release PR appears with the expected versions, changelogs, and (for
   .NET) the PublicAPI move; validation workflows and the title check run on it.
4. Merge the release PR: the expected `<language>-vX.Y.Z` tags and GitHub Releases exist with
   notes and assets; NuGet and npm packages are visible in the feeds; unreleased languages are
   unchanged.
5. Run `release.yml` manually for an existing language and version: it succeeds and changes
   nothing.
6. Install from each channel following the READMEs: NuGet, the Rust tag dependency, npm.
7. Push a throwaway `v9.9.9` tag, confirm no workflow runs, and delete the tag.

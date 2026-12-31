# 7. Shared minor versions with per-language patch releases

Date: 2026-09-17

## Status

Accepted

## Context

PlanT has three implementations of one design in one repository ([ADR-0004](0004-multi-language-implementations-in-one-repository.md)):
a complete .NET library, a Rust port, and a TypeScript port. Releasing is still manual and
.NET-only. `dotnet-release.yml` runs when someone pushes a `v*` tag by hand. It packs only the
`PlanT` package, even though `PlanT.Storage` and `PlanT.Storage.Files` also carry a version, and
creates a GitHub Release with GitHub's generated notes. Each of the three .NET projects sets its own
`VersionPrefix`. The Rust workspace sets `publish = false`, and the TypeScript skeleton has no
version. The only release so far is a bare `v0.1.0` tag. Nothing ties a version number to what
changed, and nothing keeps the three languages' version numbers related.

The forces in play:

- **The implementations are meant to be interchangeable.** They all read the same design docs and
  must pass the same scenario corpus. A consumer comparing "PlanT 0.4 for Rust" with "PlanT 0.4 for
  .NET" would reasonably expect the same capabilities and the same behavior.
- **Most changes only affect one language.** A bug fix in the Rust unifier or a NuGet dependency
  update changes one implementation. Releasing all three for it would publish versions of the other
  two with nothing in them, which is noise for their consumers and dilutes what a new version
  signals.
- **SemVer only helps if bumps are applied consistently.** Choosing patch, minor, or major by hand
  at release time depends on someone remembering what merged since the last release.
- **The unit of change is the pull request.** Epics land as PRs. A PR's title is written
  deliberately and reviewed, while individual commit messages on a branch are working notes. The
  repository currently allows merge, squash, and rebase merges, so what ends up on `main` varies.
- **The project follows a docs-first process with explicit gates.** Epics, designs, and plans move
  forward only after approval. Publishing a release is an outward-facing act and deserves the same
  kind of gate.
- **No official registries yet.** The project is not ready to claim names on nuget.org, crates.io,
  npm, or JSR. GitHub Packages is next to the source, uses the repository's own permissions, and
  can be left later without anything published to a public registry.
- **GitHub Packages has no Cargo registry.** It hosts NuGet, npm, Maven, RubyGems, and container
  images, but not crates.

The alternatives considered:

1. **Full lockstep: one version, and every release includes every language.** Every number means
   the same thing everywhere. It was rejected because a single-language fix or dependency update
   would force empty releases of the other languages.
2. **One repository-wide number sequence, with each release including only the languages that
   changed.** A number would identify one release everywhere, but each language would skip numbers.
   A language could also go from `0.3.1` to `0.3.3` while picking up behavior another language
   shipped as a feature, so the patch number would stop meaning "fixes only". Rejected.
3. **Fully independent versions per language.** Each language would be accurate on its own, but the
   numbers would stop saying anything about whether languages match. Rejected because it contradicts
   the "one design, several implementations" premise.
4. **A tag on every merge, with publishing gated separately.** Each qualifying merge would push a
   tag, and a later approval would publish it. This produces tags that are never released, and
   release notes would have to be assembled outside the tagging tool. Rejected in favor of one tag
   per release.
5. **Fully automatic publishing on every qualifying merge.** It was rejected because it removes the
   gate.
6. **Manual versioning, as today.** It was rejected for the reasons above.

## Decision

We will version each language separately, but all languages share the same MAJOR.MINOR. Feature
and breaking releases include every language. Patch releases include only the languages a change
affects. Versions come from Conventional Commit PR titles, and a release happens only when someone
merges a release pull request.

1. **PR titles are the commit messages that matter.** Every PR title must follow
   [Conventional Commits](https://www.conventionalcommits.org). A CI check validates the title on
   every PR. `main` accepts squash merges only, and the squash commit takes the PR title as its
   message. `fix:`, `perf:`, and dependency updates are patch-level changes, `feat:` is a minor change, and
   `!` or a `BREAKING CHANGE:` footer is a major change. Other types (`docs`, `test`, `ci`, `chore`,
   and so on) never cause a release on their own.
2. **Every package in a language shares that language's version.** All .NET packages (`PlanT`,
   `PlanT.Storage`, `PlanT.Storage.Files`) share one version, all Rust crates share one, and the
   TypeScript package has its own. Each language states its version in exactly one place.
3. **MAJOR.MINOR is shared across languages.** A minor or major change anywhere in the repository
   releases every language at the same new `X.Y.0`, including languages with no code change in that
   release. At any time, every language's latest release has the same MAJOR.MINOR, so `X.Y` means
   the same feature and behavior line in every language. The release tooling enforces this. A
   release that would leave the languages on different MAJOR.MINOR versions is refused.
4. **Patch releases include only the affected languages.** A patch-level change releases only the
   languages whose implementation it touches, and each advances its own patch number. Changes to
   the shared behavioral contract (the scenario corpus or the shared fixtures) affect every
   language.
5. **A release PR is the gate.** A release-please-style bot keeps one open release PR up to date.
   It covers every language with a pending release, bumps those languages' version declarations,
   and writes each language's changelog from the Conventional Commit history since that language's
   last release. Merging it is the only thing that creates tags and GitHub Releases. Each released
   language gets its own tag (`dotnet-vX.Y.Z`, `rust-vX.Y.Z`, `typescript-vX.Y.Z`) and its own
   GitHub Release, with notes taken from its changelog. Nothing is tagged or published before that
   merge.
6. **Pre-1.0 breaking changes bump the minor version.** While the version is `0.x`, a breaking
   change bumps the minor number (and so releases every language), as SemVer allows for initial
   development. Moving to `1.0.0` is a deliberate decision, not a side effect of a `!` title.
7. **GitHub Packages only, for now.** Publishing targets the GitHub Packages registry for the
   repository owner. The .NET packages go to its NuGet feed and the TypeScript package to its npm
   feed. Because GitHub Packages has no Cargo registry, Rust crates are distributed as packaged
   `.crate` files attached to the Rust GitHub Release, and consumers can depend on the release tag
   as a git dependency. Publishing to nuget.org, crates.io, npm, or JSR requires a new ADR.
   *Amended 2026-12-30 by [ADR-0022](0022-dotnet-packages-are-also-published-to-nuget-org.md): a
   .NET release also publishes to nuget.org. The other registries still need an ADR.*
8. **Publishing runs from the release event.** One release workflow opens the release PR, creates
   the tags and releases, and runs the publish job of each language released. The existing
   tag-push-triggered `dotnet-release.yml` is replaced by this workflow.

This beats full lockstep because single-language fixes stay local. It beats independent versions
because a consumer can still read `X.Y` as "the same capabilities, whatever the language".

## Consequences

**Positive:**

- A fix or dependency update in one language ships without empty releases of the others.
- `X.Y` means the same thing in every language. With the shared corpus as the behavioral contract,
  "PlanT 0.4" names one feature and behavior line, and the patch number only signals fixes within
  one language.
- The type of change is declared once, at PR review, where it is cheapest to get right. The size
  of each bump, which languages it touches, and the release notes follow from it mechanically.
- Releasing becomes a reviewable act. The release PR shows exactly which languages will release,
  at which versions, and with which notes, before anything is tagged. This fits the project's
  approval-gated workflow.
- Keeping each version in one place per language removes today's three copies of the .NET
  `VersionPrefix` that could drift apart.

**Negative / risks:**

- **Patch numbers diverge.** `dotnet 0.3.1` and `rust 0.3.1` are unrelated releases. Only MAJOR.MINOR
  can be compared across languages. The changelogs and this ADR are the reference for that.
- **Features still release every language.** A `feat` in one language produces a minor release of
  the others with no code change. This is the accepted cost of sharing MAJOR.MINOR. It happens
  rarely, since most such releases are port catch-ups that land in several languages together.
- **Deciding which languages a change affects is by path, and paths can mislead.** A change under
  one language folder releases that language. A change to the corpus or fixtures releases all of
  them. A change elsewhere (docs, CI) releases none. A fix that changes shared behavior but only
  touches one language's code releases only that language. Mitigation: behavioral parity is still
  enforced by every language's corpus run, not by the release process.
- **Keeping MAJOR.MINOR shared needs extra tooling.** Off-the-shelf release bots either version
  components independently or link them fully, and neither matches this policy exactly. The
  design must add the enforcement and keep it tested.
- **Mistitled PRs mis-version releases.** A breaking change titled `fix:` ships as a patch of one
  language instead of a minor release of all of them. The title check only enforces the format.
  Mitigation: reviewers treat the PR title as part of the review, and the release PR shows the
  computed versions before they land.
- **History granularity is lost.** Squash-only merging collapses a branch's commits into one commit
  on `main`. The individual commits remain visible on the closed PR.
- **GitHub Packages requires authentication to install.** Consumers of the NuGet and npm feeds need
  a GitHub token even for a public repository, and Rust consumers get a git dependency rather than a
  registry. This is acceptable while the project stays off official registries.
- **Tokens and triggers.** Tags and releases created with the workflow's default token do not
  trigger other workflows. Publishing therefore has to run in the same workflow as the release bot
  (or use a dedicated app token). The design has to account for this.
- **Existing process is superseded.** Merge and rebase merges must be disabled in the repository
  settings. That setting lives outside the repository and is maintained by the owner. The manual
  `v*` tag-push release path goes away, and tags change from a single `v` prefix to one prefix per
  language, starting from the existing `v0.1.0` as every language's baseline.
- **Follow-up decisions.** Leaving GitHub Packages for official registries, and the move to `1.0.0`,
  each need their own decision when the time comes.

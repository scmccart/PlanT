# Versioning Policy

Planter follows [Semantic Versioning 2.0.0](https://semver.org/): `MAJOR.MINOR.PATCH`.

Planter is one design with three implementations — .NET, Rust, and TypeScript. Each carries **its
own version**, and all three share the same MAJOR.MINOR. The policy is
[ADR-0007](../adr/0007-shared-minor-versions-with-per-language-patch-releases.md); how a release
is actually cut is [`releasing.md`](releasing.md).

## Reading a Planter version

- **`MAJOR.MINOR` is comparable across languages.** `0.4` means the same feature and behavior line
  in every implementation, because features and breaking changes release all three together and
  the shared scenario corpus is what they are all judged against.
- **Patch numbers are not comparable.** `dotnet 0.3.1` and `rust 0.3.1` are unrelated releases. A
  patch release goes out for the languages a fix touched, and each advances its own patch number,
  so the three drift apart within a minor line by design. Read a language's own `CHANGELOG.md` for
  what its patch contains.

## One version per language

All packages of a language in a release report the same version: after a dotnet 0.3.1 release,
`Planter`, `Planter.Storage`, and `Planter.Storage.Files` in the feed are all 0.3.1.

Each language declares that version in exactly one place:

| Language | Declaration |
|----------|-------------|
| .NET | `dotnet/Directory.Build.props` → `<VersionPrefix>` |
| Rust | `rust/Cargo.toml` → `[workspace.package] version` (with the workspace's own `=X.Y.Z` internal requirements and `rust/Cargo.lock` kept in step by the release tool) |
| TypeScript | `typescript/package.json` → `"version"` (with the root `version` and `packages[""].version` of `typescript/package-lock.json` kept in step by the release tool) |

No package may override its language's declaration. A project under `dotnet/src` that declares its
own `Version`, `VersionPrefix`, or `PackageVersion` **fails .NET validation**, naming the file —
so adding `<VersionPrefix>0.9.0</VersionPrefix>` to `Planter.Storage.csproj` cannot reach `main`.
Rust crates inherit with `version.workspace = true`, and the npm package has no separate
version: `typescript/package.json` is the published manifest itself.

The TypeScript lockfile mirrors the declaration, the way `rust/Cargo.lock` does:
`typescript/package-lock.json`'s root version must equal `typescript/package.json`'s on every
commit to `main`. A PR that changes only `package.json`'s `"version"` fails the release-tool
validation workflow, naming `typescript/package-lock.json`.

The release tool writes all of these. Bumping one by hand is a mistake the release process
refuses; see the failure table in [`releasing.md`](releasing.md#failures-you-can-meet).

## Shared MAJOR.MINOR

The newest `dotnet-v`, `rust-v`, and `typescript-v` tags always agree on MAJOR.MINOR. A `feat` or
a breaking change anywhere releases every language at the same new `X.Y.0`, including languages
with no code change — those releases say so in their notes. A state that would leave the languages
on different MAJOR.MINOR versions is refused with a message naming each language's version, and
nothing is tagged or published.

## Numbering continues from `v0.1.0`

`v0.1.0` — the single repository-wide tag from before per-language releases — is every language's
baseline. The first automated release of each language is a successor of `0.1.0`, and `v0.1.0`
itself is never moved, re-tagged, or re-released. From then on, tags are per language:
`dotnet-vX.Y.Z`, `rust-vX.Y.Z`, `typescript-vX.Y.Z`.

## While pre-1.0 (0.x)

Planter is currently in the `0.x` line. Under SemVer, `0.x` carries a looser contract than `1.x`,
and Planter uses that latitude deliberately while the public surface is still settling:

- **Minor bumps (`0.1.0` → `0.2.0`) may contain breaking changes.** This is stated loudly, here
  and in each release's notes — a `0.x` minor bump is not a promise of compatibility the way a
  `1.x` minor bump is.
- **Patch bumps (`0.1.0` → `0.1.1`) never break.** A patch release is always safe to take: bug
  fixes, performance improvements, and dependency updates only.
- There is no compatibility guarantee *across* minor versions during `0.x` — pin a minor version
  in production until 1.0.0 ships if you need stability.

## What triggers 1.0.0

Moving to `1.0.0` is a deliberate maintainer decision, recorded in its own ADR. **No PR title,
including a breaking one, moves a `0.x` version to `1.0.0`**: below 1.0 a breaking change is a
minor bump, so `0.9.x` becomes `0.10.0`, not `1.0.0`.

## After 1.0.0

Once `1.0.0` ships, full SemVer applies:

- **Major** (`1.0.0` → `2.0.0`): breaking changes to the public API.
- **Minor** (`1.0.0` → `1.1.0`): backward-compatible additions.
- **Patch** (`1.0.0` → `1.0.1`): backward-compatible bug fixes.

From 1.0.0 on, a breaking change releases every language at the next major rather than the next
minor.

## The mechanical input: `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt`

The version policy isn't just a promise in prose — it has a mechanical anchor. Every public symbol
in the .NET packages is tracked by the [`Microsoft.CodeAnalysis.PublicApiAnalyzers`](https://github.com/dotnet/roslyn-analyzers)
package via a `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt` pair in each of
`dotnet/src/Planter`, `dotnet/src/Planter.Storage`, and `dotnet/src/Planter.Storage.Files`:

- A new public symbol shows up first in `PublicAPI.Unshipped.txt` — the build fails until it's
  declared there, so the surface can never grow by accident.
- At each .NET release, the release tool moves the unshipped entries into `PublicAPI.Shipped.txt`,
  and **that move appears in the release PR's diff — it is the API diff the maintainer reviews
  before merging.**
- **Removing or changing an entry already in `PublicAPI.Shipped.txt` is a breaking change** —
  it shows up as a loud diff in review, and (post-1.0) is exactly what forces a major version bump.
  Pre-1.0, it's what a minor bump's release notes call out under "breaking changes."

## Distribution channel

Stable releases are published **only by merging the release PR**. The three .NET packages go to
nuget.org, from version 0.4.0 on, and to the GitHub Packages NuGet feed
([ADR-0022](../adr/0022-dotnet-packages-are-also-published-to-nuget-org.md)). `@scmccart/planter` goes to
the GitHub Packages npm feed. The Rust crates are `.crate` files attached to the Rust GitHub Release,
since GitHub Packages has no Cargo registry. Publishing to crates.io, npmjs.com, or JSR is deferred and
needs a new ADR (ADR-0007 §7).

A version on nuget.org is permanent: it can be unlisted, and never replaced or deleted. A bad release
is followed by a new patch.

The PR-validation prerelease packages (`X.Y.Z-prNN-<sha>`) remain a try-before-merge channel: they
are **not** releases, and their `X.Y.Z` is read from the .NET version declaration. With the
declaration at 0.3.1, .NET validation on PR 42 publishes `0.3.1-pr42-<sha>` and the PR comment
shows that version.

Installation instructions for each language are in the [root README](../../README.md),
[`rust/README.md`](../../rust/README.md), and [`typescript/README.md`](../../typescript/README.md).

## Cutting a release

See [`releasing.md`](releasing.md). There is no manual checklist any more: the version bump, the
changelog, the `PublicAPI` move, and the quick-start smoke compile are all performed by the
release automation, and what a maintainer reviews is the release pull request.

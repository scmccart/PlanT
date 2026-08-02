# Versioning Policy

PlanT follows [Semantic Versioning 2.0.0](https://semver.org/): `MAJOR.MINOR.PATCH`.

## While pre-1.0 (0.x)

The package is currently in the `0.x` line. Under SemVer, `0.x` carries a looser contract than
`1.x`, and PlanT uses that latitude deliberately while the public surface is still settling:

- **Minor bumps (`0.1.0` → `0.2.0`) may contain breaking changes.** This is stated loudly, here
  and in each release's notes — a `0.x` minor bump is not a promise of compatibility the way a
  `1.x` minor bump is.
- **Patch bumps (`0.1.0` → `0.1.1`) never break.** A patch release is always safe to take: bug
  fixes, documentation, performance improvements, and non-breaking additions only.
- There is no compatibility guarantee *across* minor versions during `0.x` — pin a minor version
  in production until 1.0.0 ships if you need stability.

## What triggers 1.0.0

PlanT reaches `1.0.0` once the epic 06 scenario test corpus and the epic 09 performance baselines
both exist. Those two bodies of work are what turn "the design is implemented" into "the behavior
is pinned and the performance envelope is known" — the bar this project holds for making a
stability promise.

## After 1.0.0

Once `1.0.0` ships, full SemVer applies:

- **Major** (`1.0.0` → `2.0.0`): breaking changes to the public API.
- **Minor** (`1.0.0` → `1.1.0`): backward-compatible additions.
- **Patch** (`1.0.0` → `1.0.1`): backward-compatible bug fixes.

## The mechanical input: `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt`

The version policy isn't just a promise in prose — it has a mechanical anchor. Every public symbol
in `PlanT` is tracked by the [`Microsoft.CodeAnalysis.PublicApiAnalyzers`](https://github.com/dotnet/roslyn-analyzers)
package (Epic 07 Task 1) via `dotnet/src/PlanT/PublicAPI.Shipped.txt` and `dotnet/src/PlanT/PublicAPI.Unshipped.txt`:

- A new public symbol shows up first in `PublicAPI.Unshipped.txt` — the build fails until it's
  declared there, so the surface can never grow by accident.
- At each release, unshipped entries move to `PublicAPI.Shipped.txt`. That file-move is the
  release's API diff, and it's what the maintainer reviews before tagging.
- **Removing or changing an entry already in `PublicAPI.Shipped.txt` is a breaking change** —
  it shows up as a loud diff in review, and (post-1.0) is exactly what forces a major version bump.
  Pre-1.0, it's what a minor bump's release notes call out under "breaking changes."

## Distribution channel

PlanT's v1 distribution channel is **GitHub Packages** — both the stable releases `release.yml`
publishes on `v*` tags, and the PR-validation workflow's prerelease packages
(`0.1.0-prNN-<sha>`), which are the try-before-merge channel for in-flight changes. NuGet.org
publishing is deferred until the library is ready for public adoption; when that changes, only the
workflow's push target and a `NUGET_API_KEY` secret need to be added — the pipeline shape is
already right for it.

## Release checklist

Before tagging a release, the maintainer works through this list:

- **Re-verify [`docs/guide/quick-start.md`](quick-start.md) compiles as written.** The page embeds
  [`examples/PlanT.Examples.QuickStart/Program.cs`](../../dotnet/examples/PlanT.Examples.QuickStart/Program.cs)
  verbatim (modulo the file's header comment); CI already builds and runs that example on every
  change, but a release is the deliberate checkpoint to eyeball the two side by side and catch any
  drift the doc/example duplication (accepted for v1 — see
  [`docs/designs/07-dotnet-packaging-and-docs-design.md`](../designs/07-dotnet-packaging-and-docs-design.md),
  Open Question 3) could otherwise let slip past review.
- **Move `PublicAPI.Unshipped.txt` entries to `PublicAPI.Shipped.txt`.** This file-move *is* the
  release's API diff (see "The mechanical input," above) — review it before moving anything, and
  call out any breaking entries in the release notes' breaking-changes section per the `0.x` policy.
- **Refresh version numbers.** Bump `VersionPrefix` in `dotnet/src/PlanT/PlanT.csproj` to match the tag
  being cut, consistent with the SemVer rules on this page.

# PlanT (TypeScript / Deno)

This is the TypeScript port skeleton for PlanT, mirroring the layering contract of the .NET
implementation (`dotnet/`) and the Rust port (`rust/`): the unification engine has no
dependencies, the fact store depends only on it, and the planner depends on both. See the
repository root [CLAUDE.md](../CLAUDE.md) and [docs/designs/planner.md](../docs/designs/planner.md)
for the authoritative design.

Currently this tree contains only placeholder modules — the port itself lands as future epics. The
package is published anyway, so the distribution channel is proven before there is anything to
ship through it; the shape of `src/mod.ts` may still be revised while the version is below 1.0.

## Install

The package is `@scmccart/plant`, published to this repository's **GitHub Packages npm feed**
(npmjs.com and JSR are deferred — see
[ADR-0007](../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md) §7). GitHub
Packages requires authentication even for a public repository, so point the `@scmccart` scope at
the feed and supply a GitHub personal access token with the `read:packages` scope. In your
project's `.npmrc`:

```
@scmccart:registry=https://npm.pkg.github.com
//npm.pkg.github.com/:_authToken=<a-token-with-read:packages>
```

Then:

```bash
npm install @scmccart/plant
```

The package is generated with [dnt](https://github.com/denoland/dnt) and carries its own type
declarations, so it works from Node-compatible tooling with no Deno toolchain. It is **ESM only**,
and its entry point is declared through an `exports` map — which means a TypeScript consumer must
use a `moduleResolution` of **`node16`, `nodenext`, or `bundler`**. The legacy `node` resolution
cannot read an `exports` map and will not find the package's types. The release workflow's smoke
test installs the tarball into a bare project and type-checks a consumer with
`--module nodenext --moduleResolution nodenext` on every release, so that combination is the one
known to work.

Import the three layers as namespaces:

```ts
import { factStore, planner, unification } from "@scmccart/plant";
```

## Versioning

The TypeScript package carries its own version, and it shares MAJOR.MINOR with the .NET and Rust
implementations: **`X.Y` is comparable across languages, patch numbers are not.** See
[`docs/guide/versioning.md`](../docs/guide/versioning.md), and `CHANGELOG.md` in this folder for
what each TypeScript release contains.

## Toolchain

Pinned Deno version: **2.9.8** (matches `deno-version` in
[`.github/workflows/typescript-validation.yml`](../.github/workflows/typescript-validation.yml)).

## Layout

- `src/mod.ts` — the package entry point; re-exports the three layers as namespaces.
- `src/unification/mod.ts` — unification engine layer (no dependencies).
- `src/fact_store/mod.ts` — fact store layer (depends on unification).
- `src/planner/mod.ts` — planner layer (depends on both).
- `tests/` — Deno tests.
- `build_npm.ts` — the dnt build that produces the npm package into `npm/` (git-ignored).

## Gates

Run from this directory (`typescript/`):

```bash
deno check
deno test
deno fmt --check
deno lint
deno run -A build_npm.ts
```

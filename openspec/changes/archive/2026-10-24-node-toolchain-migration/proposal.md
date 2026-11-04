# Proposal: Node.js Toolchain Migration

> Formerly Epic 18. Archived as Implemented (2026-10-24).
> **Supersedes**: `multi-language-repo-layout` (formerly Epic 10) — features TypeScript (Deno) Bootstrap, Development-Process Agents and Skills (the TypeScript agents' Deno scope)
> **Supersedes**: `automated-releases` (formerly Epic 15) — feature TypeScript Package Publishing
> **Supersedes**: `typescript-port` (formerly Epic 17) — feature Published Package Carries the Port

## Why

Moves the TypeScript port and the release tool off Deno and onto a pinned Node.js LTS release, as
[ADR-0010](../../../../docs/adr/0010-node-replaces-deno-for-typescript-tooling.md) records. Cloudflare acquired
the Deno team on 2026-10-09, and Deno-led runtime development ends around October 2027. The
migration is meant to finish while the Deno toolchain is still maintained. It is a toolchain
change only. No algorithm, contract, public API, or published-package shape changes, and the
shared scenario corpus is the parity bar, the same way it was for the port itself. Depends on
`automated-releases` (the release tool and publishing path) and `typescript-port` (the TypeScript port being migrated).

## What Changes

### Feature: TypeScript Port on Node

The TypeScript port builds, type-checks, and tests on Node with no Deno toolchain installed.

- As a developer, every existing TypeScript test runs on Node's built-in test runner and passes,
  with the same number of tests as before the migration
- As a developer, the TypeScript port runs the full shared scenario corpus and the shared fixtures
  on Node and agrees with the .NET and Rust implementations on every case
- As a developer, the test run can read the shared corpus and fixtures but nothing else outside
  the port's folder, and a test that reaches beyond that grant fails
- As a developer, the property-based tests keep running with the same generators and run counts
- As a developer, the layering and public-surface checks still hold and still fail when a layer
  imports upward or the exported surface changes
- As a developer, a type-only check over the source, tests, and build configuration rejects
  TypeScript syntax that Node can't run by stripping types

### Feature: Equivalent Quality Gates

The port keeps a check, test, format, lint, and doc-lint bar at least as strict as the one Deno
enforced.

- As a developer, one documented command each runs type-checking, tests, format checking, linting,
  and doc linting from the TypeScript folder
- As a developer, the formatter keeps the current style settings (line width, indentation, quote
  and semicolon style), so migrating changes no formatting beyond what the new tool requires
- As a developer, an exported symbol without a doc comment fails the doc-lint gate
- As a developer, every toolchain component is pinned to an exact version, and CI uses the same
  pins as local development
- As a developer, the Node version is pinned in one place that both CI and local tooling read

### Feature: Package Build Without dnt

The published npm package is built directly from the TypeScript source and keeps its existing
contract.

- As a user, the package installs from the GitHub Packages npm feed under the same name, with type
  declarations, and works from Node-compatible tooling with no Deno toolchain
- As a user, the package entry point keeps its three-namespace shape and is ESM only
- As a user, the README still takes me from install to a first plan on a small worked domain
- As a developer, the package build fails if the published manifest declares any runtime
  dependency
- As a developer, the published package's exported API is identical to the last Deno-built
  release
- As a developer, a consumer type-check against the built package passes

### Feature: Release Tool on Node

The release tool runs on Node and behaves exactly as it does on Deno.

- As a maintainer, the release tool's commands (PR-title check, release planning, changelog and
  notes generation, version-declaration edits) take the same inputs and produce the same outputs
  and exit codes on Node
- As a developer, every existing release-tool test passes on Node, including the tests that run
  real `git` against temporary repositories
- As a developer, the release tool reads and edits TypeScript's version declaration in its new
  location, preserving the file's formatting, and the shared-minor and patch rules of ADR-0007
  are otherwise unchanged
- As a developer, the release tool keeps its pure-core / thin-shell split, and only the shell
  touches processes, files, and the environment

### Feature: CI and Release Workflows on Node

Every workflow that installed Deno installs a pinned Node instead.

- As a developer, the TypeScript validation workflow runs the new gates and the package build on
  Node, with its existing path filters
- As a developer, the release-tool validation workflow runs the tool's gates on Node and still
  triggers when a version-declaration file changes, including TypeScript's new one
- As a contributor, the PR-title check runs the release tool on Node and accepts and rejects the
  same titles as before
- As a maintainer, a TypeScript release publishes only after the Node check, test, format, lint,
  and doc-lint gates pass, and the release workflow's other steps that ran on Deno run on Node
- As a developer, the code-review workflow's environment provides Node and no longer installs Deno
- As a developer, no workflow, script, or configuration file in the repository references Deno
  after the migration

### Feature: Contributor Guidance

Repository guidance tells contributors and agents to use the Node toolchain.

- As a contributor, the TypeScript and release-tool build instructions list the Node commands, and
  the repository overview no longer describes the port as a Deno project
- As a developer, the TypeScript engineer and tester agent definitions describe the Node toolchain
  and its commands
- As a user, the package README and installation guidance mention no Deno requirement or Deno
  consumer path that no longer applies

### Feature: Decision Record

The toolchain change is recorded as an accepted architecture decision.

- As a developer, ADR-0010 is Accepted and describes the delivered toolchain, including the
  version-declaration move and the retirement of dnt
- As a developer, when this epic lands, the superseded `multi-language-repo-layout`, `automated-releases`, and `typescript-port`
  documents and their designs carry `Superseded by` back-links to this change

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `typescript-implementation`: the quality gates and package build run on a pinned Node.js toolchain (node:test, Biome, tsc, TypeDoc) instead of Deno and dnt; the version declaration moves to `typescript/package.json`. Defined by `typescript-port`, which must be archived first.
- `release-automation`: the release tool and the TypeScript release path run on Node, and the TypeScript version declaration and lockfile move to `typescript/package.json` and `typescript/package-lock.json`.

## Impact

`typescript/` toolchain files (`package.json`, `package-lock.json`, `tsconfig`, Biome and TypeDoc config, `.nvmrc`; `deno.json`, `build_npm.ts` retired), `tools/release/` runtime and its declaration editors, every workflow that installed Deno (TypeScript validation, release-tool validation, PR title check, release, code review), the `typescript-package` action, contributor guidance (`CLAUDE.md` files, `CONTRIBUTING.md`, READMEs, TypeScript agent definitions), and `docs/reference/typescript-immutable-value-libraries.md`. No algorithm, contract, public API, or published-package shape changes.

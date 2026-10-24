# 10. Node.js replaces Deno for TypeScript tooling

Date: 2026-10-24

## Status

Accepted

## Context

Two parts of the repository run on Deno. The TypeScript port in `typescript/` is a Deno project.
Its 526 tests use `Deno.test`, and a few read the shared `corpus/` and `fixtures/` through Deno's
file APIs. `deno check`, `deno doc --lint`, `deno fmt`, and `deno lint` are its quality gates.
`build_npm.ts` uses dnt (`jsr:@deno/dnt`) to turn the Deno source tree into the npm package
`@scmccart/plant`, which is published to GitHub Packages. The release tool in `tools/release/` is
also a Deno program. Its pure core plans releases, and its thin shell runs `git` and `gh` through
`Deno.Command`, reads and writes files, and reads the environment. CI installs a pinned Deno in
five workflows: `typescript-validation.yml`, `release-tool-validation.yml`, `release.yml`,
`pr-title.yml`, and `copilot-code-review.yml`. `typescript/deno.json` holds TypeScript's version
declaration, and the release tool edits it ([ADR-0007](0007-shared-minor-versions-with-per-language-patch-releases.md)).

Deno was chosen when Epic 10 bootstrapped the TypeScript skeleton. That choice was made in the
Epic 10 and 15 designs. No ADR recorded it.

On 2026-10-09 Cloudflare acquired the Deno team. The announcement commits to one more year of
monthly bug-fix and security releases of the Deno runtime, after which Deno-led development ends.
That puts the end around October 2027. The runtime stays open source, and others may take it over,
but nobody has committed to doing so. Deno Deploy shuts down after six months. JSR keeps running
on Cloudflare infrastructure. PlanT uses neither Deploy nor KV. Its exposure is the runtime and
the toolchain built into it: the test runner, type checker, formatter, linter, doc linter, and
permission sandbox. The published library has no runtime dependency on Deno. `src/` uses no
`Deno.*` API, and the package consumers install is already an npm package.

The forces in play:

- **Toolchain lifetime.** A toolchain with no maintainer stops getting security fixes, falls
  behind new TypeScript releases, and eventually stops installing on supported CI images. A
  library that expects to keep shipping releases needs a toolchain that will outlive the library's
  own release cadence.
- **Vendor concentration.** Deno's end came from a single company changing direction. A
  replacement owned by another single company carries the same risk.
- **Consumer fit.** The package's consumers install from an npm registry, and most run Node.
  Testing and building on the runtime consumers actually use removes a translation step: today
  dnt rewrites the Deno tree into a Node package that the test suite never runs against.
- **Migration cost.** The Deno surface is narrow. It is the test harness, about a dozen file and
  process calls, the dnt build, and CI setup. The source already imports with explicit `.ts`
  specifiers, and nearly all of it is erasable TypeScript syntax.
- **Time.** The deadline is soft. The pinned Deno keeps working after support ends, and
  security releases continue until then. The urgency is moving before the toolchain degrades,
  not moving this week.

The alternatives considered:

1. **Stay on Deno and wait for a community fork.** This costs nothing now. It bets the
   toolchain on a successor that doesn't exist yet and whose governance is unknown, and it
   postpones the same migration to a point where the toolchain may already be stale.
2. **Bun.** Bun is fast, runs TypeScript natively, and has a built-in test runner close to
   `Deno.test`. It is owned and steered by a single company, so moving there swaps one
   single-vendor dependency for another.
3. **Node.js LTS.** Node is governed by the OpenJS Foundation and follows a published LTS
   schedule. It now provides what Deno did: native TypeScript type stripping, a built-in test
   runner (`node:test`), a built-in assertion module, and a permission model. The type checker,
   formatter, linter, and doc linter become separate, widely used tools rather than one binary.

## Decision

We will replace Deno with Node.js, on a pinned Active LTS release, as the runtime and toolchain
for both `typescript/` and `tools/release/`. After the migration, no Deno toolchain remains in
the repository or in CI.

1. **Runtime and tests.** Tests run on Node's built-in runner (`node:test`) with
   `node:assert/strict`. Corpus and fixture reads stay scoped through Node's permission model, so
   the test task keeps its read-only reach into `../corpus` and `../fixtures`.
2. **Gates.** The TypeScript compiler (`tsc`) type-checks. One formatter-and-linter replaces
   `deno fmt` and `deno lint`. A doc linter keeps the rule that every exported symbol is
   documented. The design names the specific tools and versions; this ADR does not.
3. **Package build.** The npm package is built by `tsc` straight from a checked-in
   `package.json`. dnt is removed. The published package keeps its existing contract: the same
   name, ESM only, no runtime `dependencies`, the same three-namespace entry point, and
   publication to GitHub Packages.
4. **Version declaration.** TypeScript's single version declaration moves from
   `typescript/deno.json` to `typescript/package.json`. The release tool reads and edits that file
   instead. ADR-0007's versioning policy is otherwise unchanged.
5. **Release tool.** `tools/release/` moves to Node with its core/shell split intact. Only the
   shell's process, file, and environment calls change.
6. **Parity is the bar.** The migration changes no algorithm, contract, or public API. The
   TypeScript port must pass the full shared corpus and its existing tests under Node, and the
   release tool must produce the same release plans, changelogs, and file edits.

Node beats Bun because the reason for leaving Deno is single-vendor risk, and Node's foundation
governance and published LTS schedule address that risk directly. It beats waiting for a fork
because the migration is small now, and it gets larger and riskier the longer the toolchain is
left unmaintained.

## Consequences

**Positive:**

- The toolchain has foundation governance and a published support window. The next forced
  migration is an LTS upgrade, not a runtime replacement.
- Tests run on the runtime most consumers use. The dnt translation step goes away, so the code
  under test and the code published are the same compiled tree.
- `package.json` becomes the single manifest for the TypeScript port, in the form npm tooling,
  editors, and contributors already expect.

**Negative / risks:**

- **More tools to pin.** Deno shipped the checker, test runner, formatter, linter, and doc linter
  in one binary. Node needs several dev dependencies, each pinned and kept current. Mitigation:
  they are dev-only and locked in `package-lock.json`. The published package still has no
  runtime `dependencies`, and the build keeps failing if one appears.
- **Weaker sandboxing by default.** Deno denies file access unless granted. Node grants it unless
  `--permission` is passed. Mitigation: the test task always runs with the permission model on
  and explicit read grants, so a test that reaches outside the corpus fails the same way it does
  today.
- **A large, mechanical test rewrite.** 526 `Deno.test` registrations and their assertions must
  be ported. Mitigation: `node:test` and `node:assert/strict` map nearly one-to-one, and the
  corpus pass/fail counts before and after are the parity check.
- **Non-erasable syntax is disallowed.** Node's type stripping rejects TypeScript-only runtime
  syntax such as parameter properties and enums. One test helper uses a parameter property today.
  Mitigation: `tsc`'s `erasableSyntaxOnly` turns it into a type-check error, so it can't creep
  back in.
- **Implemented documents now describe a retired toolchain.** The Epic 10, 15, and 17 designs and
  epics name Deno. They are immutable. The superseding epic that carries out this ADR records
  `Supersedes` links to them and adds `Superseded by` back-links when it lands. Agent definitions
  and per-folder `CLAUDE.md` files are living guidance and are updated directly.
- **Follow-up decisions.** The design must choose the formatter/linter and doc linter, the exact
  Node LTS pin, and how `release.yml` gates and builds the package. Publishing to npmjs.com or JSR
  is still deferred by ADR-0007 §7 and is not reopened here.

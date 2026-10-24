# Epic 18 — Node.js Toolchain Migration: Technical Design

> **Epic**: [`docs/epics/18-node-toolchain-migration.md`](../epics/18-node-toolchain-migration.md)
> **Status**: Implemented <!-- lifecycle: Draft → Approved → Implemented → Superseded by [design](…) -->
> **Date**: 2026-10-24
> **Supersedes**: [`docs/designs/10-multi-language-repo-layout-design.md`](10-multi-language-repo-layout-design.md)
>   (the TypeScript (Deno) Bootstrap scope and the TypeScript agents' Deno toolchain only)
> **Supersedes**: [`docs/designs/15-automated-releases-design.md`](15-automated-releases-design.md)
>   (the TypeScript package shape, the `typescript/deno.json` version declaration, the release
>   tool's Deno runtime, and the `release-typescript` gates only; the release policy is untouched)
> **Supersedes**: [`docs/designs/17-typescript-port-design.md`](17-typescript-port-design.md)
>   (the dnt build, the `deno task` gates, and the Deno packaging guidance only; every type,
>   algorithm, and surface decision is untouched)

Carries out [ADR-0010](../adr/0010-node-replaces-deno-for-typescript-tooling.md). Every toolchain
claim below comes from a spike against the real `typescript/src` tree and the real `corpus/` on
Node 26.12.1 and 24.21.0 (recorded under "Spike findings"). Nothing was assumed from documentation
alone.

---

## Goals

- `typescript/` type-checks, tests, formats, lints, doc-lints, and builds its npm package on a
  pinned Node 26 LTS, with no Deno installed.
- Every existing TypeScript test passes on Node. The test count equals the count from the last
  Deno run, and the full corpus and fixtures agree with .NET and Rust.
- The published `@scmccart/plant` keeps its contract: the same name, ESM only, the same `exports`
  entry, type declarations, no runtime `dependencies`, the same three-namespace surface, and the
  GitHub Packages feed. Its emitted `.d.ts` surface is identical to the last Deno-built release.
- `tools/release/` runs on Node with byte-identical outputs and exit codes for every command, and
  its whole suite passes, including the real-`git` integration tests.
- TypeScript's version declaration moves to `typescript/package.json`. The release tool bumps it
  and its `package-lock.json` mirror in one edit, the way it already handles Rust's
  `Cargo.toml` / `Cargo.lock`.
- All five workflows that install Deno install Node from the pinned version file. After the
  migration, no file in the repository references Deno except history (changelogs, Implemented
  documents, ADRs).
- ADR-0010 (Accepted 2026-10-24) still describes the delivered toolchain when the epic lands.
  Any change found during implementation goes into a superseding or amending ADR, not into an edit. The Epic 10, 15, and 17 epics and designs get their `Superseded by` back-links then.

## Non-Goals

- Any change to an algorithm, a public type, a corpus case, a fixture, or the published surface.
  ADR-0004's parity bar applies unchanged.
- Publishing to npmjs.com or JSR (ADR-0007 §7 still defers it).
- A CommonJS build, a browser bundle, or an `engines` constraint on consumers. The consumer
  contract is unchanged, and what the package needs from its host is still ES2022.
- TypeScript 7 (the native compiler). TypeDoc 0.28 doesn't support it yet (its peer range ends at
  6.0.x), so the toolchain pins 6.0.3. Moving to 7 is a later `deps` change.
- Rewriting tests for idiom. The port is mechanical: `Deno.test` becomes `test`, and Deno's file,
  process, and environment calls become their `node:` equivalents. Test bodies and assertions
  don't change. The suite already imports `node:assert/strict` (31 files), `node:path`, and
  `node:url`.
- Changing release policy, change detection, the changelog format, or the PR-title grammar.

---

## Architecture Overview

| Project / Module | Role in this epic |
|------------------|-------------------|
| `typescript/package.json` (new) | The single manifest: name, version (the version declaration), `type: module`, `exports`, `files`, `publishConfig`, `scripts`, pinned `devDependencies`. It is both the dev and the publish manifest, and it has no `dependencies` key. |
| `typescript/package-lock.json` (new) | The lockfile. Its root `version` and `packages[""].version` mirror the declaration, so the release tool writes them. |
| `typescript/.nvmrc` (new) | The exact Node version (`26.x.y`). Read by `actions/setup-node` (`node-version-file`) and by nvm/fnm locally. |
| `typescript/tsconfig.json` (new) | The type-check config: `src/`, `tests/`, `noEmit`, `allowImportingTsExtensions`, `types: ["node"]`. |
| `typescript/tsconfig.build.json` (new) | The emit config: `src/` only, `types: []`, `lib: ["es2022"]`, `rewriteRelativeImportExtensions`, `declaration`, output to `dist/`. With no ambient libraries, `src/` can't start using Node or DOM APIs. |
| `typescript/biome.json` (new) | Format and lint config (replaces `deno.json`'s `fmt`/`lint`). |
| `typescript/typedoc.json` (new) | The doc-lint gate (replaces `deno doc --lint`). It emits nothing. |
| `typescript/deno.json`, `deno.lock`, `build_npm.ts` | Deleted. |
| `typescript/src/**` | Tooling-only edits: Biome's reflow, explicit return types where `useExplicitType` asks for them, `import type` where Biome's `useImportType` asks for it, doc comments on the 7 union-member properties TypeDoc flags (and `excludeInternal`; spike finding 4), and the Biome lint fixes listed under "Spike findings". No behavior changes. |
| `typescript/tests/**` | `Deno.test` becomes `node:test`. Deno's file calls become `node:fs`. The one parameter property (`tests/corpus/model.ts:37`) becomes a field. A new `tests/manifest_test.ts` takes over `build_npm.ts`'s no-`dependencies` check. |
| `tools/release/package.json`, `package-lock.json`, `.nvmrc`, `tsconfig.json`, `biome.json` (new) | Same toolchain as `typescript/`, separately pinned. `"private": true`, `type: module`, and no `dependencies`, so running the tool needs no `npm ci`. |
| `tools/release/deno.json`, `deno.lock` | Deleted. |
| `tools/release/src/shell/**`, `main.ts` | `Deno.Command` becomes `node:child_process` `execFile` (promisified, with the same argument vectors and `cwd`). File calls become `node:fs/promises`, `Deno.env` becomes `process.env`, `Deno.args` becomes `process.argv.slice(2)`, and `Deno.exit` becomes `process.exitCode`. |
| `tools/release/src/core/declarations.ts`, `language.ts` | The TypeScript reader and editor retarget `package.json`, and a lockfile editor is added (see Key Types). |
| `tools/release/tests/**` | `Deno.test` becomes `node:test` and `@std/assert` becomes `node:assert/strict`. `Deno.execPath()` becomes `process.execPath`. The temp-dir, chmod, and env helpers become their `node:` equivalents. |
| `.github/workflows/typescript-validation.yml`, `release-tool-validation.yml`, `release.yml`, `pr-title.yml`, `copilot-code-review.yml` | `setup-deno` becomes `setup-node` with `node-version-file`, followed by `npm ci` where gates run and the new commands. `release-tool-validation.yml`'s path filters swap `typescript/deno.json` for `typescript/package.json` and `typescript/package-lock.json`, and add `typescript/.nvmrc` (the pins test reads it). `copilot-code-review.yml` runs `npm ci` in both folders in its pre-fetch step. `typescript-validation.yml` also filters on `.github/actions/typescript-package/**`. `release-tool-validation.yml` gains a **release rehearsal** job and also filters on `release.yml` and `.github/scripts/**` (see "Release-path rehearsal"). |
| `.github/actions/typescript-package/action.yml` (new, composite) | Build → `npm pack` → tarball-version check → consumer smoke test, moved out of `release.yml` unchanged in substance. It takes the expected version as an input and outputs the tarball path. `release-typescript` and `typescript-validation.yml` both call it, so every PR runs the exact package-and-smoke steps a release will run. |
| `.github/scripts/split-pending.mjs` (new) | The inline `PENDING` → `GITHUB_OUTPUT` script from `release.yml`'s `detect` job, as a plain-JavaScript file, so the release job and the rehearsal run the same file. |
| `.gitignore` | `typescript/npm/` becomes `typescript/dist/`, plus `**/node_modules/`. |
| Guidance: root `CLAUDE.md`, `README.md`, `CONTRIBUTING.md`, `typescript/CLAUDE.md`, `typescript/README.md`, `tools/release/CLAUDE.md`, `.claude/agents/typescript-{engineer,tester}.md`, `docs/guide/releasing.md`, `docs/guide/versioning.md`, `docs/reference/typescript-immutable-value-libraries.md` | Updated to the Node toolchain (see Spec Deltas and "Guidance changes"). `docs/epics/README.md`'s intro and Epic 10's row text are Implemented history and are left alone. |

The layering rule doesn't change: `typescript/` and `tools/release/` each install their own
toolchain and never reach into each other's `node_modules`. `tools/release/` still only *reads*
`typescript/package.json` and `package-lock.json`.

### Pinned toolchain

Both folders pin the same versions. A test in `tools/release/` (see Testing Approach) checks
that the two `.nvmrc` files and the two folders' TypeScript and Biome pins agree, so they can't
drift apart.

| Component | Pin | Replaces |
|-----------|-----|----------|
| Node | exact Node 26 LTS patch in `.nvmrc` (26.12.1 at spike time; the newest 26.x at implementation) | Deno 2.9.8 |
| `typescript` | `6.0.3` | `deno check` |
| `@types/node` | latest `26.x`, exact | Deno's built-in types |
| `@biomejs/biome` | `2.6.3` | `deno fmt`, `deno lint` |
| `typedoc` | `0.28.20` (`typescript/` only) | `deno doc --lint` |
| `fast-check` | `4.10.2` (`typescript/` only, unchanged) | `npm:fast-check@4.10.2` |

Every devDependency is an exact version (no `^`), and CI installs with `npm ci`.

### Command mapping

`typescript/package.json` `scripts`, run as `npm run <name>`:

| Script | Command | Was |
|--------|---------|-----|
| `check` | `tsc -p tsconfig.json && tsc -p tsconfig.build.json --noEmit && typedoc` | `deno task check` |
| `test` | `node --permission --allow-fs-read=./ --allow-fs-read=../corpus/ --allow-fs-read=../fixtures/ --test --test-isolation=none "tests/**/*_test.ts"` | `deno task test` |
| `fmt` | `biome format --write` | `deno fmt` |
| `fmt:check` | `biome format` | `deno fmt --check` |
| `lint` | `biome lint` | `deno lint` |
| `build` | `node scripts/clean.ts && tsc -p tsconfig.build.json` | `deno run -A build_npm.ts` |

- **Why `--test-isolation=none`:** the default runs each test file in a child process, and the
  permission model denies spawning one (`ERR_ACCESS_DENIED`, verified). Granting
  `--allow-child-process` would let the children run unsandboxed, which defeats the grant. With
  isolation off, every file runs in one process, which is also how `deno test` ran them.
- **Why no `node_modules` grant:** `npm run` sets the working directory to `typescript/`, and the
  `./` grant already covers `node_modules/`. The `../fixtures/` grant is the one Deno's
  `--allow-read=../corpus,../fixtures,src` already had.
- **`scripts/clean.ts`:** a three-line `rmSync("dist", { recursive: true, force: true })`, so the
  build can't ship stale files. It's a script and not `rm -rf`, so it behaves the same on every
  OS.

`tools/release/package.json` scripts: `check` (`tsc`), `test` (`node --test "tests/**/*_test.ts"`,
with default process isolation and no `--permission`; see Error Handling), `fmt`, `fmt:check`,
`lint`. The tool itself runs as `node tools/release/main.ts <command>` from the repository root,
using Node's type stripping, so a job that only *runs* the tool (`pr-title.yml`, the release
jobs) needs `setup-node` and nothing else.

### Release-path rehearsal

The release job runs only when a version is pending, so a toolchain fault in it would otherwise
first show up during a real release. Every step of `release.yml` that this epic changes is
therefore exercised on PRs, minus the tag, GitHub Release, and registry push:

- **TypeScript package path.** The `typescript-package` composite action runs on every
  `typescript-validation.yml` run, with the expected version set to `package.json`'s own. The
  release job calls the same action with `$VERSION`. The two paths share the build, pack, version
  check, and smoke test by construction, not by keeping copies in sync.
- **Release-tool path.** A `rehearse` job in `release-tool-validation.yml` checks out the full
  history (`fetch-depth: 0`) and runs, with the **same commands and flags as `release.yml`**:
  - `detect`, with `GITHUB_OUTPUT` pointed at a temp file;
  - `.github/scripts/split-pending.mjs` over that output;
  - `notes <language> <version>` for each of the three languages at its latest tag's version;
  - the `pr-title.yml` `check-title` invocation, once with a valid title and once with an invalid
    one, asserting exit codes.

  It fails on any non-zero exit (or, for the invalid title, a zero exit).
- **Workflow syntax.** The rehearsal job runs `actionlint` (pinned) over `.github/workflows/`, so a
  YAML or expression error in any workflow touched here fails on the PR. Before, it would fail on
  the next push to `main`.
- **What is not rehearsed.** Tag creation, `gh release create`, `npm publish`, and the .NET and
  Rust package pushes. These steps don't change in this epic, only the toolchain under the steps
  before them. The rollout checklist covers the first real TypeScript release after the epic lands.

### Spike findings

Run on 2026-10-24 against a copy of `typescript/src` and `corpus/`:

1. `tsc` 6.0.3 with `tsconfig.build.json`'s options (`types: []`, `lib: ["es2022"]`,
   `rewriteRelativeImportExtensions`, `erasableSyntaxOnly`, `verbatimModuleSyntax`, `strict`)
   compiles `src/` with **zero errors and no source changes**. The emitted `.js` imports end in
   `.js`, and Node 26 imports the emitted package by name through its `exports` map. All three
   namespaces load.
2. `isolatedDeclarations` **can't** be turned on. The private `declare readonly [KEY]: string`
   fields (`term.ts`, `fact.ts`, `substitution.ts`) fail TS9038 even with `KEY: unique symbol`.
   Explicit return types are enforced by Biome's `useExplicitType` instead, on every function
   in `src/`, `tests/`, and `tools/release/` (Open Question 5). The spike measured 16 findings in
   `src/`, all fixable by adding an annotation. The `tests/` and `tools/release/` counts are
   measured in the plan's first task and fixed in the same lint commit.
3. TypeScript 7.0.2 is current, but `typedoc@0.28.20` peers on `typescript` ≤ 6.0.x. That's why
   the toolchain pins 6.0.3.
4. TypeDoc validation (`notDocumented`, `notExported`, `invalidLink`, warnings as errors,
   `emit: none`) exits 4 on today's `src/`. It flags 7 undocumented properties on inline union
   members (`ActionCost`'s `kind` ×2, `cost`, `evaluate`; `PlanValidity`'s `kind` ×3), plus one
   `notExported` warning: the non-exported `interface Node` in `substitution.ts` is referenced by
   `Substitution`'s `@internal` `[HEAD]` member. `deno doc --lint` checked neither. Deleting
   `Cost`'s doc comment adds another error. The port adds the 7 doc comments and sets
   `excludeInternal: true`, so `@internal` members, which aren't public surface, are left out of
   validation. The gate ends up stricter than before.
   *(Amended 2026-10-24 during Task 2. The original text said "8 properties". The implementer
   measured 7 plus the `Node` warning, and `excludeInternal` was chosen as the smallest fix that
   keeps every public export checked; the deleted-doc-comment probe still fails with it on.)*
5. Biome with the current style settings (line width 100, indent 2, double quotes, semicolons)
   reflows 11 of the `src/` files (about 169 lines changed). Biome's recommended rules also flag
   two `useImportType`, one `noAssignInExpressions`, and one `useMathMinMax`. The reflow is its
   own commit so that review can skip it.
6. `node --test` under `--permission` with read grants: corpus reads pass, a read of
   `/etc/hostname` throws `ERR_ACCESS_DENIED`, fast-check runs, and a test file importing outside
   the grant counts as a **failure** (exit 1).
7. **Silent-success hazards**, both verified:
   - A `.ts` entry point under `--permission`, in a folder whose `package.json` lacks
     `"type": "module"`, exits **0 with no output**. With `"type": "module"` present, it runs.
   - `node --test` with a glob that matches nothing exits **0**.

   See Error Handling for how both are closed.

---

## Key Types and Interfaces

The library's public types don't change. The only type-level changes are in the release tool.

### New Types

| Type | Kind | Project / Module | Purpose |
|------|------|------------------|---------|
| `TYPESCRIPT_LOCK_FILE` | `const` (`"typescript/package-lock.json"`) | `tools/release/src/core/declarations.ts` | The lockfile path, next to `RUST_LOCK_FILE`. |
| `readTypescriptVersion(text): Result<Version>` | function | same | Reads `package.json`'s top-level `"version"`. It is today's `readDenoVersion` logic, renamed, because the same top-level-JSON-string scan applies. Fails with `DeclarationMissing` / `InvalidVersion` exactly as before. |
| `setTypescriptVersion(text, version): Result<string>` | function | same | A text edit of `package.json`'s top-level `"version"`, preserving formatting. It is today's `setDenoVersion`, renamed. |
| `setTypescriptLockVersion(text, version): Result<string>` | function | same | Rewrites `package-lock.json`'s top-level `"version"` and `packages[""].version` the way `npm install` would, leaving the other bytes alone. Fails with `DeclarationMissing` if either is absent. |

### Modified Types

| Type | Change | Reason |
|------|--------|--------|
| `LANGUAGE_INFO.typescript.declarationFile` | `"typescript/deno.json"` becomes `"typescript/package.json"` | The declaration moves (ADR-0010 §4). |
| `readDenoVersion`, `setDenoVersion` | Removed, replaced by the two functions above | They are named after a file that no longer exists. |
| `declarationEdits` (`shell/release_pr.ts`) | The TypeScript branch returns two edits, `package.json` and `package-lock.json`, in one result. It is the same shape as the Rust branch, and the same all-or-nothing rule applies. | The lockfile's root version must never disagree with the manifest. `npm ci` does **not** catch that drift (it exits 0 when only the root version differs, verified), so the tool writes both and the conformance test enforces it. |
| `READERS` in `shell/git.ts` | `typescript: readTypescriptVersion` | Follows the rename. |
| `ports.ts` interfaces | No change | The shell keeps its shape. Only the bodies behind `createGit` and `createGitHub` swap Deno calls for `node:` calls. |

### `typescript/package.json` (shape)

```json
{
  "name": "@scmccart/plant",
  "version": "0.2.0",
  "description": "A lifted backward (regressive) A* planner over a Prolog-style fact store — TypeScript.",
  "license": "MIT",
  "repository": { "type": "git", "url": "git+https://github.com/scmccart/PlanT.git" },
  "bugs": { "url": "https://github.com/scmccart/PlanT/issues" },
  "type": "module",
  "exports": { ".": { "types": "./dist/mod.d.ts", "default": "./dist/mod.js" } },
  "files": ["dist/", "README.md"],
  "publishConfig": { "registry": "https://npm.pkg.github.com" },
  "scripts": { "...": "see Command mapping" },
  "devDependencies": { "...": "exact pins, see Pinned toolchain" }
}
```

The `exports` map, ESM-only output, and declaration files match what dnt generated. The
TypeScript entry in `CHANGELOG.md` for the release that ships this epic records the one
consumer-visible difference, if the `.d.ts` diff (Testing Approach) finds any. The goal is none.
`devDependencies` appear in the published manifest, but npm never installs them for a consumer.
`files` keeps `src/`, `tests/`, and the configs out of the tarball.

---

## Data Flow / Sequence

### Use Case: A developer runs the TypeScript gates

1. `nvm use` in `typescript/` reads `.nvmrc`, then `npm ci` installs the exact devDependencies.
2. `npm run check`: `tsc` type-checks `src/` and `tests/` against `@types/node`, then the build
   config type-checks `src/` alone with no ambient libraries, then TypeDoc fails on any
   undocumented export.
3. `npm run test`: `node --test`, sandboxed to read `./`, `../corpus/`, and `../fixtures/`, runs
   every `tests/**/*_test.ts` in one process, and Node's type stripping executes the `.ts` files
   directly.
4. `npm run fmt:check` and `npm run lint`: Biome.
5. `npm run build`: cleans `dist/`, then emits `.js` and `.d.ts` from `src/`.

### Use Case: A TypeScript release

The `release-typescript` job keeps its order: notes → gates → package → smoke → tag + GitHub
Release → `npm publish`.

1. `actions/setup-node` with `node-version-file: typescript/.nvmrc`, `registry-url`, and `scope`
   (one step, replacing both the Deno and the Node setup steps).
2. Notes: `node tools/release/main.ts notes typescript "$VERSION"`. It reads git and files and
   needs no install.
3. `npm ci`, then `npm run check`, `test`, `fmt:check`, and `lint` in `typescript/`, then the
   test-count guard (see Error Handling).
4. The `typescript-package` composite action (with `$VERSION`): `npm run build`, then `npm pack`
   **in `typescript/`**. The tarball's `package.json` version must equal `$VERSION`, with the same
   check and error text as today, now naming `typescript/package.json`.
5. In the same action, the smoke test is unchanged: it installs the tarball into a bare project, imports it under
   Node, and type-checks and runs the README consumer with `--module nodenext`. The workflow-level
   `NODE_VERSION: '22.x'` is removed, so the smoke test runs on the pinned Node 26.
6. The tag, the GitHub Release, and `npm publish "$RUNNER_TEMP/package.tgz"` are unchanged.

### Use Case: The release PR bumps TypeScript

1. `release-pr` computes the TypeScript version as today.
2. `declarationEdits("typescript")` reads `typescript/package.json` and
   `typescript/package-lock.json` and returns both edits, or neither with the first error.
3. The release commit carries both files. On that PR, the release-tool validation workflow's
   conformance test (which now also triggers on both files) fails if they disagree.

### Use Case: A PR title is checked

`pr-title.yml` runs `node --permission --allow-fs-read=tools/release/ tools/release/main.ts check-title`
with `PR_TITLE` in the environment. `check-title` reads no files and spawns nothing. The read
grant covers the tool's own modules and its `package.json`, which makes `"type": "module"` (and
so ESM loading) take effect. A title is accepted or rejected exactly as on Deno, with the same
messages and exit codes.

### Use Case: The inline `PENDING` script in `release.yml`

The `deno run - <<'TS'` block that turns `PENDING` into `GITHUB_OUTPUT` lines moves to
`.github/scripts/split-pending.mjs`, plain JavaScript with the same logic and log lines
(`process.env.PENDING`, `appendFileSync(process.env.GITHUB_OUTPUT, …)`), run as
`node .github/scripts/split-pending.mjs`. The rehearsal runs the same file. The comment explaining
why it isn't jq stays, reworded for Node.

---

## Error Handling Strategy

The repository's convention doesn't change. Expected failures are `Result` values, the shell
turns them into exit codes, and nothing new throws across a module boundary. This epic's new
failure modes are toolchain failures, and the design's job is to make each one fail **loudly**.

- **New error cases.** `setTypescriptLockVersion` returns `DeclarationMissing` (an existing
  variant) when the lockfile has no root `version` or no `packages[""].version`. No new variants.
- **Error production boundaries.** The shell's process wrapper maps `execFile`'s rejection to
  the same `Result` today's `Deno.Command` wrapper produces: a non-zero exit carries code, stdout,
  and stderr, and an ENOENT for a missing `git`/`gh` maps to today's "could not run" error.
  `ENOENT` from `readFile` maps to today's `Deno.errors.NotFound` branch in
  `release_pr.ts:read`. `main.ts` sets `process.exitCode` and returns rather than calling
  `process.exit`, because `process.exit` can drop pending writes to a piped stdout and the
  release workflow captures `notes` through a pipe.
- **Silent-success hazards (spike finding 7).**
  - *ESM entry under `--permission`:* `tools/release/package.json` and `typescript/package.json`
    both declare `"type": "module"`, and `tools/release/tests/check_title_test.ts` spawns the tool
    with **the exact flags `pr-title.yml` uses** and asserts the expected stdout and exit code for
    an accepted and a rejected title. A missing `"type"`, or a grant too narrow to read it, turns
    that test red.
  - *Glob matching nothing:* every CI and release test step (both folders) tees the runner's
    summary and fails when the `tests` count is 0. That zero-tests guard is the only permanent
    count check. The exact count is verified once, during the migration (Testing Approach).
- **Release-tool tests run without `--permission`.** They spawn `git`, temporary `gh` stubs, and
  the tool itself, and Node's child-process grant is all-or-nothing. Today's Deno grant
  (`--allow-read --allow-write --allow-run --allow-env`) was effectively unrestricted too, so
  nothing is lost. They keep default process isolation because `github_test.ts` mutates `PATH`.
- **User-visible failures.** A version mismatch between the tarball and the tag keeps its
  `::error::` message, now naming `typescript/package.json`. Lockfile drift surfaces as a
  conformance-test failure in release-tool validation, naming `typescript/package-lock.json`.
  `npm ci` can't be relied on here because it ignores the root version.

---

## Testing Approach

The migration is judged by parity, measured before and after:

- **Test-count baseline (one-time migration check, not kept in CI).** Before any test is ported, record `deno task test`'s passed count (and
  `tools/release`'s) in the plan's first task. After the port, `npm run test`'s count must equal
  it. Corpus and property tests register per case and per seed range. The counts must match
  exactly, and so must the per-file counts, compared file by file.
- **Corpus and fixtures.** These come in through the count. The corpus runner's own hardening
  tests (`runner_hardening_test.ts`) still prove that an unreadable or malformed case fails rather
  than being skipped.
- **Published-surface parity.** The plan's first task captures the `.d.ts` tree from the last
  Deno build (`deno run -A build_npm.ts`, then `npm/esm/**/*.d.ts`). After the migration,
  `dist/**/*.d.ts` is diffed against it, normalized for import specifier extensions and comment
  placement. Any remaining difference is a defect, or an accepted and changelogged difference the
  user signs off on. `tests/surface_test.ts` keeps auditing the runtime surface.
- **Manifest test (`typescript/tests/manifest_test.ts`, new).** `package.json` has no
  `dependencies` key, its `exports` targets exist under `dist/` after a build (skipped with a
  logged reason when `dist/` is absent, and always run in CI after `npm run build`), and `files`
  excludes `src/` and `tests/`. It replaces `build_npm.ts`'s inline check.
- **Release tool, unit.** `declarations_test.ts` gains table cases for `readTypescriptVersion`,
  `setTypescriptVersion`, and `setTypescriptLockVersion`. They run against copies of the **real**
  `typescript/package.json` and `package-lock.json` text and assert that only the version bytes
  changed, plus `DeclarationMissing` for each absent field. The existing `deno.json` cases are
  rewritten against `package.json`, with the same edge cases (top-level `"version"` not first, a
  nested `"version"` key, invalid JSON).
- **Release tool, conformance.** `conformance_test.ts` also asserts that `package-lock.json`'s
  two versions equal `package.json`'s. A new `toolchain_pins_test.ts` asserts that the two
  `.nvmrc` files are identical and that the TypeScript and Biome pins match across the two
  `package.json`s.
- **Release tool, integration.** `release_pr_test.ts` and `integration_test.ts` keep their
  real-`git` temp repositories. The fixture repo gains a `typescript/package.json` and
  `package-lock.json` in place of `deno.json`, and the release-PR assertion checks both files on
  the release branch. `check_title_test.ts` spawns `process.execPath` with the workflow's flags
  (see Error Handling).
- **Output parity.** Before porting the shell, run `plan`, `notes typescript 0.2.0`, and
  `check-title` (one valid title, one invalid) on Deno against the repository, and save
  stdout/stderr/exit codes as plan-local golden files. After the port, run the same commands on
  Node and diff. The golden files are a migration check, not checked-in tests.
- **Workflows.** The release-path rehearsal (Architecture Overview) and `actionlint` cover every
  changed workflow step except tag, release, and publish. The plan's rollout checklist adds what a
  PR can't show:
  - `typescript-validation`, `release-tool-validation` (including `rehearse`), `pr-title`, and
    the .NET and Rust validation workflows are all green on the migration PR;
  - the first push to `main` after merging runs `release.yml`'s `detect` on Node and reports
    "Nothing to release" (or the expected pending tag);
  - the first real TypeScript release publishes, and its tarball installs in a bare project;
  - `grep -ri deno` over the live tree finds only the allowed history.

  The `workflow_dispatch` path is never used as a test, because it re-publishes a real tag.
- **Layering.** `tests/layering_test.ts` is unchanged and keeps passing. `tsconfig.build.json`'s
  `types: []` adds a compile-time check that `src/` doesn't touch platform APIs.

---

## Spec Deltas

This repository has no `docs/specs/` (see Designs 11–17), so there's no spec baseline to
drift-check. The library is **behavior-invariant**: no corpus case, fixture, or public API
changes. The observable contract this epic changes is contributor- and maintainer-facing, and it
lives in the documents Design 15 created.

### `docs/guide/versioning.md`

#### MODIFIED Requirements

##### Requirement: One version per language
All packages of one language in a release SHALL report the same version, and each language SHALL
declare that version in exactly one file: `dotnet/Directory.Build.props`, `rust/Cargo.toml`, and
`typescript/package.json`.

###### Scenario: .NET packages
- GIVEN dotnet 0.3.1 was released
- THEN `PlanT`, `PlanT.Storage`, and `PlanT.Storage.Files` in the feed are all 0.3.1

###### Scenario: TypeScript declaration
- GIVEN typescript 0.3.1 was released
- THEN `typescript/package.json`'s `"version"` at the release tag is `0.3.1`, and the published `@scmccart/plant` is 0.3.1

#### ADDED Requirements

##### Requirement: The TypeScript lockfile mirrors the declaration
`typescript/package-lock.json`'s root version SHALL equal `typescript/package.json`'s version on
every commit to `main`.

###### Scenario: Hand-bumped manifest
- GIVEN a PR changes only `typescript/package.json`'s `"version"`
- THEN the release-tool validation workflow fails, naming `typescript/package-lock.json`

### `docs/guide/releasing.md`

#### MODIFIED Requirements

##### Requirement: One release PR
There SHALL be at most one open release PR, and its version-declaration bumps SHALL include
`typescript/package.json` and `typescript/package-lock.json` whenever TypeScript is releasing.

###### Scenario: TypeScript patch
- GIVEN a merged `fix(typescript): …` touching only `typescript/`
- WHEN the release PR is opened
- THEN it changes `typescript/package.json`, `typescript/package-lock.json`, and `typescript/CHANGELOG.md`, and no other language's files

##### Requirement: Gates precede publishing
A language's release SHALL NOT be tagged or published unless its build, test, lint, and (for
TypeScript) doc-lint gates and its package smoke check passed in the same run.

###### Scenario: Failing TypeScript doc lint at release
- GIVEN a merged release PR listing typescript 0.3.1, and an export without a doc comment
- WHEN the release run reaches the TypeScript gates
- THEN no `typescript-v0.3.1` tag or release exists and nothing was published to the npm feed

##### Requirement: The TypeScript package is published
A TypeScript release SHALL publish `@scmccart/plant` at the release version, with type
declarations, to the GitHub Packages npm feed, built on Node with no Deno toolchain.

###### Scenario: Node consumer
- GIVEN typescript 0.3.0 was released
- WHEN a consumer with the registry configured runs `npm install @scmccart/plant@0.3.0`
- THEN `import { planner } from "@scmccart/plant"` type-checks with `tsc` under `nodenext` and loads under Node

### `CONTRIBUTING.md`

#### ADDED Requirements

##### Requirement: Local title check
The contributor guide SHALL show how to check a PR title locally with the Node command the
workflow runs.

###### Scenario: Local check
- GIVEN a contributor with the pinned Node installed
- WHEN they run `PR_TITLE="fix(rust): handle empty goal" node tools/release/main.ts check-title` from the repository root
- THEN it exits 0, and a title without a type exits non-zero with the same message the PR check shows

##### Requirement: Per-language gates
The contributor guide SHALL list `npm run check` / `test` / `fmt:check` / `lint` from
`typescript/` and from `tools/release/` as those folders' gates.

###### Scenario: TypeScript contributor
- GIVEN a contributor changing `typescript/src/`
- WHEN they follow the guide's commands
- THEN they run the same gates `typescript-validation.yml` runs, and no Deno command appears in the guide

### Guidance changes (no behavioral requirement)

- `typescript/CLAUDE.md`, `tools/release/CLAUDE.md`: the npm-script commands, the `.nvmrc` pin,
  and why `test` must be run through `npm run` (the grants and the isolation flag live there).
- `.claude/agents/typescript-engineer.md`, `typescript-tester.md`: the Node toolchain, the
  `node:test` idioms (`test`, `t.test` for steps, `--test-name-pattern` in place of `--filter`),
  and the Biome/TypeDoc gates.
- Root `CLAUDE.md`: "Repository Layout" calls `tools/release/` a Node tool and drops "(Deno)".
  Root `README.md`: the `typescript/` line.
- `typescript/README.md`: the title loses "/ Deno", and "generated with dnt" becomes "compiled
  with `tsc`". The install and `moduleResolution` guidance is unchanged.
- `docs/reference/typescript-immutable-value-libraries.md`: the "Packaging a Zero-Dependency
  Library for Deno and npm" section becomes "…for npm". It covers `.ts` specifiers with
  `rewriteRelativeImportExtensions`, `erasableSyntaxOnly`, a build config with `types: []`, a
  manifest test instead of a build-script check, and TypeDoc validation as the `missing_docs`
  analog. The testing idioms say "one named `test` per case".

---

## Alternatives Considered

- **A generated publish manifest in `npm/` (today's shape, written by a Node script)** — rejected
  (user decision). It keeps devDependencies out of the published manifest, but it adds a build
  script and a second `package.json`, and the lockfile would still need its version mirrored.
- **ESLint + Prettier** — rejected (user decision): two tools, a flat config, and
  typescript-eslint, for rules Biome's recommended set and `useExplicitType` already cover.
- **API Extractor for doc lint** — rejected (user decision): it bundles its own TypeScript 5.9,
  needs a heavier config, and its API report duplicates `tests/surface_test.ts`.
- **Node 24** — rejected (user decision): it enters maintenance this month and support ends in
  April 2028, so the upgrade comes sooner.
- **`isolatedDeclarations` instead of a lint rule for explicit return types** — rejected by the
  spike (finding 2): it's incompatible with the private symbol-keyed fields, and supporting it
  would mean redesigning the cached-key pattern. That is out of scope.
- **TypeScript 7 for type-checking alongside TypeScript 6 for TypeDoc** — rejected: two compilers
  that can disagree, for a speedup a suite this size doesn't need.
- **`--allow-child-process` with default test isolation** — rejected: the child processes would
  run without the read restriction, so the sandbox would stop sandboxing.
- **Running the release tool through `npm run` in workflows** — rejected: it would need `npm ci`
  in jobs that only run the tool. Node's type stripping runs `main.ts` directly with no install.

---

## Open Questions

| # | Question | Status |
|---|----------|--------|
| 1 | Package layout: publish from `typescript/` or a generated `npm/` manifest? | Resolved — **publish from `typescript/`**, one manifest, lockfile version mirrored by the release tool (user, 2026-10-24). |
| 2 | Formatter and linter? | Resolved — **Biome 2.6.3** (user, 2026-10-24). |
| 3 | Doc-lint tool? | Resolved — **TypeDoc 0.28.20 validation**, so TypeScript is pinned to 6.0.3 (user, 2026-10-24). |
| 4 | Node LTS line? | Resolved — **Node 26**, exact patch pinned at implementation (user, 2026-10-24). |
| 5 | `useExplicitType` everywhere, or only on exports? | Resolved — **everywhere**, in both folders. Stricter is better (user, 2026-10-24). |
| 6 | Keep a test-count floor in CI? | Resolved — **no**. The exact count is a one-time migration check, and CI keeps only the zero-tests guard (user, 2026-10-24). |
| 7 | How is the release job protected, given it only runs when something is released? | Resolved — the **release-path rehearsal**: a shared `typescript-package` composite action on every TypeScript PR, a `rehearse` job running the release tool's release-job commands, and `actionlint` (user asked that no release or build path break, 2026-10-24). |

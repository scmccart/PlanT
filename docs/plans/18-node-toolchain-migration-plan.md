# Epic 18 — Node.js Toolchain Migration: Implementation Plan

> **Epic**: [`docs/epics/18-node-toolchain-migration.md`](../epics/18-node-toolchain-migration.md)
> **Design**: [`docs/designs/18-node-toolchain-migration-design.md`](../designs/18-node-toolchain-migration-design.md)
> **Status**: Implemented <!-- lifecycle: Draft → Approved → Implemented → Superseded by [plan](…) -->
> **Supersedes**: [`docs/plans/10-multi-language-repo-layout-plan.md`](10-multi-language-repo-layout-plan.md)
>   (TypeScript bootstrap tasks only)
> **Supersedes**: [`docs/plans/15-automated-releases-plan.md`](15-automated-releases-plan.md)
>   (the TypeScript packaging and release-tool runtime tasks only)
> **Supersedes**: [`docs/plans/17-typescript-port-plan.md`](17-typescript-port-plan.md)
>   (the dnt build and Deno gate plumbing only)

---

## Overview

The migration is a parity exercise, so the plan starts by **measuring the Deno baseline** (Task 1)
while Deno still runs everything. Every later task is judged against those numbers and files.

`typescript/` moves first and in layers:
1. The Node toolchain is added next to Deno, starting with the type-check and doc gates (Task 2).
2. The tests move to `node:test` (Task 3), at which point Deno can no longer run them.
3. Biome takes over formatting and linting (Task 4).
4. `tsc` replaces dnt as the package build (Task 5).

The version declaration then moves to `typescript/package.json` (Task 6). In the same task, the
release tool's *core* is retargeted while the tool still runs on Deno, so its conformance test
stays green across the move. Only after that does CI switch: the TypeScript workflow and the
release job's TypeScript path go through the shared `typescript-package` action (Task 7).

The release tool's *runtime* then moves to Node (Task 8), and the workflows that run it, including
the release-path rehearsal, switch over (Task 9). Guidance and the final Deno sweep come last
(Task 10).

Each task is one or more commits that leave the gates below green. The epic is intended to merge
as one PR, so CI only sees the end state. The per-task gates are what keep each intermediate
commit honest.

---

## Verification Gates

Toolchain: Node from the folder's `.nvmrc` (`nvm install && nvm use`), then `npm ci`. Until a
folder is migrated, its Deno gates apply. A task says when it retires them.

**`typescript/`, Node gates** (each listed as soon as the task that introduces it lands):

- `npm run check` (from Task 2)
- `npm run test`, and the summary reports a non-zero `tests` count (from Task 3)
- `npm run fmt:check` (from Task 4)
- `npm run lint` (from Task 4)
- `npm run build`, then `npm run test` again so `tests/manifest_test.ts` sees `dist/` (from Task 5)

**`typescript/`, Deno gates** (until retired; run from `typescript/`):

- `deno run -A build_npm.ts` (retired by Task 5)
- `deno task check` and `deno task test` (retired by Task 3; see the Task 3 amendment in Notes)
- `deno fmt --check` and `deno lint` (retired by Task 4)

**`tools/release/` gates:**

- Until Task 8: `deno check`, `deno test --allow-read --allow-write --allow-run --allow-env`,
  `deno fmt --check`, `deno lint`
- From Task 8: `npm run check`, `npm run test` (non-zero `tests` count), `npm run fmt:check`,
  `npm run lint`

**Workflows** (from Task 7 for the ones a task touches): `actionlint` over `.github/workflows/`
passes, run as the pinned Docker image (`docker run --rm -v "$PWD:/repo" -w /repo
rhysd/actionlint:<pin>` from the repository root). No task touches `dotnet/` or `rust/`. Their gates are unaffected, except that their
release jobs' `notes` step moves to Node in Task 9, and the rehearsal covers that change.

---

## Task List

- [x] **Task 1: Record the Deno baseline**
  On the unmodified tree, record each of the following under
  `docs/plans/18-node-toolchain-migration-baselines/`, a temporary folder that Task 10 deletes:
  1. `deno task test`'s per-file passed counts and total for `typescript/`, and the same for
     `tools/release/`.
  2. The `.d.ts` tree from `deno run -A build_npm.ts` (`npm/esm/**/*.d.ts`).
  3. stdout, stderr, and exit code of these release-tool commands, run from the repository root
     exactly as `release.yml` and `pr-title.yml` invoke them:
     - `plan`;
     - `detect`, with `GITHUB_OUTPUT` pointed at a temp file;
     - `notes dotnet|rust|typescript 0.2.0`;
     - `check-title`, once with `feat(typescript): x` and once with `bad title`.
  4. Biome's `useExplicitType` finding counts for `typescript/tests/` and `tools/release/`
     (`npx @biomejs/biome@2.6.3 lint` with the design's config), so Tasks 4 and 8 know their size.

  Done: the folder exists with one file or subfolder per item above, each named after what it
  records, and the plan's Notes section lists the two totals.

- [x] **Task 2: Node toolchain scaffold and the check gate in `typescript/`**
  Add `.nvmrc` (the newest Node 26.x patch), and add `package.json` with the design's shape
  **without `"version"`**, so there are never two declarations. It has `type: module`,
  `exports`, `files`, `publishConfig`, the scripts from the design's Command mapping, and the exact
  devDependency pins. Also add:
  - `package-lock.json`;
  - `tsconfig.json` and `tsconfig.build.json`, with the design's options, except that
    `tsconfig.json` covers only `src/` and `scripts/` for now. The tests still call `Deno.test`
    until Task 3 ports them, and Task 3 adds `tests/` to it;
  - `typedoc.json`, with validation and warnings treated as errors;
  - `scripts/clean.ts`;
  - `node_modules/` and `dist/` entries in `.gitignore`.

  Add doc comments to the 7 union-member properties TypeDoc flags (`ActionCost`'s `kind`, `cost`,
  `evaluate`; `PlanValidity`'s `kind`), and set `excludeInternal: true` in `typedoc.json`
  (design amendment, spike finding 4). Turn the parameter property in `tests/corpus/model.ts`
  into a declared field assigned in the constructor.

  Done:
  - `npm run check` passes. Deleting any exported symbol's doc comment makes it fail, naming the
    symbol; revert that probe before committing.
  - `tsc -p tsconfig.build.json --noEmit` passes with `types: []`.
  - All Deno gates still pass.

  Depends on: Task 1

- [x] **Task 3: Port the TypeScript tests to `node:test`**
  - `Deno.test(name, fn)` becomes `test(name, fn)` from `node:test`, and `t.step` becomes `t.test`.
  - The `Deno.readTextFile`, `readTextFileSync`, `readDir`, `readDirSync`, `realPathSync`, and
    `statSync` calls in `tests/layering_test.ts`, `tests/corpus/{validate,validate_test,check}.ts`,
    and `tests/fixtures/substitution_equality_test.ts` become their `node:fs` equivalents.
  - `fast-check` resolves from `node_modules`.
  - Add `tests/manifest_test.ts`, covering no `dependencies` key, `files` excluding `src/` and
    `tests/`, and `exports` targets existing under `dist/`. The `exports` check is skipped with a
    logged reason when `dist/` is absent.

  This retires the `deno task test` and `deno task check` gates. Deno applies `tsconfig.json`'s
  `types: ["node"]`/`lib` to everything in its `include`, so it can't type-check the Node-typed
  tests. `npm run check` (`tsc` over `src/`, `tests/`, and `scripts/`, plus TypeDoc) now covers
  everything it checked.

  Done:
  - `npm run test` passes under the design's `--permission` grants with
    `--test-isolation=none`. Its per-file and total counts equal Task 1's baseline, plus the new
    manifest tests.
  - A planted `readFileSync("/etc/hostname")` in a test fails with `ERR_ACCESS_DENIED`; revert the
    probe.
  - No `Deno.` reference remains under `typescript/tests/`.
  - `tsconfig.json` includes `tests/`, and `npm run check` passes with it.

  Depends on: Task 2

- [x] **Task 4: Biome formatting and linting in `typescript/`**
  Add `biome.json`: line width 100, indent 2, double quotes, semicolons, recommended rules, and
  `useExplicitType` as an error, covering `src/`, `tests/`, and `scripts/`.
  1. Commit A applies `biome format --write` **only**, with no other change, so review can skip it.
  2. Commit B fixes every lint finding: `useExplicitType` everywhere (16 in `src/` plus Task 1's
     `tests/` count), `useImportType`, `noAssignInExpressions`, and `useMathMinMax`. It adds no
     `biome-ignore` suppressions. If a finding truly can't be fixed without a behavior change,
     stop and ask.

  This retires `deno fmt --check` and `deno lint`.

  Done: `npm run fmt:check` and `npm run lint` pass, and `npm run check` and `npm run test` still
  pass with Task 3's counts.

  Depends on: Task 3

- [x] **Task 5: Package build with `tsc`, replacing dnt**
  `npm run build` cleans `dist/` and emits it from `tsconfig.build.json`. Diff `dist/**/*.d.ts`
  against Task 1's `.d.ts` baseline, normalizing `.js` import-specifier extensions and comment
  placement. Delete `build_npm.ts`, and remove `typescript/npm/` from `.gitignore`. This retires
  the dnt build.

  Done:
  - The normalized `.d.ts` diff is empty, or every remaining hunk is listed in the task's commit
    message and approved by the user before commit.
  - `tests/manifest_test.ts`'s `exports` check runs, not skipped, and passes after
    `npm run build`.
  - `node --input-type=module -e 'import("./dist/mod.js")'` loads all three namespaces.

  Depends on: Task 4

- [x] **Task 6: Move the version declaration to `typescript/package.json`**
  Add `"version": "0.2.0"` to `typescript/package.json` and run `npm install`, so that
  `package-lock.json`'s root `version` and `packages[""].version` read `0.2.0`. Delete
  `typescript/deno.json` and `deno.lock`.

  In `tools/release/`, **still on Deno**:
  - `LANGUAGE_INFO.typescript.declarationFile` becomes `"typescript/package.json"`.
  - Add `TYPESCRIPT_LOCK_FILE`.
  - `readDenoVersion` and `setDenoVersion` become `readTypescriptVersion` and
    `setTypescriptVersion`.
  - Add `setTypescriptLockVersion`.
  - `READERS` and `declarationEdits` return both TypeScript edits, all or nothing.
  - In the tests, the `deno.json` cases in `declarations_test.ts` are rewritten against the real
    `package.json` text, with new cases for the lockfile editor (including `DeclarationMissing`
    for each absent field).
  - `conformance_test.ts` asserts that the lockfile's two versions equal `package.json`'s.
  - The fixture repositories in `release_pr_test.ts` and `integration_test.ts` carry
    `typescript/package.json` and `package-lock.json`.

  Done:
  - The release tool's Deno gates pass. Each new editor test asserts that only the version bytes
    changed.
  - A release-PR integration test bumping TypeScript shows both files on the release branch
    (design scenario "TypeScript patch").
  - Hand-editing only `package.json`'s version makes `conformance_test.ts` fail, naming
    `typescript/package-lock.json` (design scenario "Hand-bumped manifest"); revert the probe.
  - `typescript/deno.json`, `deno.lock`, and `build_npm.ts` are gone, and nothing under
    `typescript/src/`, `tests/`, `scripts/`, or its config files references Deno (whole-word
    match). Prose in `typescript/README.md` and `CLAUDE.md` is Task 10's job.

  Depends on: Task 5

- [x] **Task 7: `typescript-package` action and the TypeScript CI and release path on Node**
  Add `.github/actions/typescript-package/action.yml`, a composite action with an
  `expected-version` input and a `tarball` output. It runs:
  1. `npm run build`;
  2. `npm pack` in `typescript/`;
  3. the tarball-version check, with today's error text naming `typescript/package.json`;
  4. the README consumer smoke test, moved verbatim from `release.yml`.

  `typescript-validation.yml`:
  - uses `setup-node` with `node-version-file: typescript/.nvmrc`, then `npm ci`;
  - runs `check`, `test`, `fmt:check`, and `lint`;
  - adds the zero-tests guard: tee the summary and fail on `tests 0`;
  - calls the action with `package.json`'s own version;
  - adds `.github/actions/typescript-package/**` to its path filters.

  In `release.yml`'s `release-typescript` job:
  - one `setup-node` step, with `node-version-file`, `registry-url`, and `scope`, replaces the
    old Node setup step. The **Setup Deno step stays**, because this job's `notes` step still
    runs on Deno until Task 9 removes both;
  - the gates, plus the zero-tests guard, run on Node, followed by the action with `$VERSION`;
  - publish consumes the action's tarball.

  This job's `notes` step stays on Deno until Task 9.

  Done:
  - `actionlint` passes.
  - Locally, running the action's steps by hand with `expected-version` `0.2.0` passes, and with
    `0.2.1` fails with the version error.
  - The workflow-level `NODE_VERSION` is no longer used by the TypeScript job.
  - `typescript-validation.yml` contains no Deno step.
  - A pinned `actionlint` is runnable locally through Docker (`docker run --rm -v "$PWD:/repo"
    -w /repo rhysd/actionlint:<pin>`), and the plan's Notes record the pin that Task 9's CI step
    reuses.

  Depends on: Task 6

- [x] **Task 8: The release tool on Node**
  Add `tools/release/package.json` (`private`, `type: module`, no `dependencies`, exact pins
  matching `typescript/`), plus `package-lock.json`, `.nvmrc` (identical to
  `typescript/.nvmrc`), `tsconfig.json`, and `biome.json` with the same settings. Delete
  `deno.json` and `deno.lock`.

  Port `src/shell/**` and `main.ts` per the design:
  - `execFile` replaces `Deno.Command`, with the same argument vectors and `cwd`;
  - `node:fs/promises` replaces Deno's file calls, with `ENOENT` mapping to today's `NotFound`
    branch;
  - `process.env` and `process.argv.slice(2)` replace `Deno.env` and `Deno.args`;
  - `process.exitCode` replaces `Deno.exit`.

  Port the tests: `@std/assert` becomes `node:assert/strict`, and `Deno.execPath()` becomes
  `process.execPath`. `check_title_test.ts` spawns the tool with **exactly**
  `pr-title.yml`'s future flags (`--permission --allow-fs-read=tools/release/`, from the
  repository root) and asserts stdout and exit code for an accepted and a rejected title. Add
  `toolchain_pins_test.ts`, which checks that the `.nvmrc` files and the TypeScript and Biome pins
  agree across both folders.

  Then, as in Task 4, a Biome format-only commit, followed by a lint-fix commit with
  `useExplicitType` everywhere and no suppressions.

  Done:
  - The Node gates pass. The test count equals Task 1's `tools/release/` baseline plus the new
    pins tests.
  - Rerunning Task 1's release-tool commands with `node tools/release/main.ts` reproduces the
    golden stdout, stderr, and exit codes byte for byte, with `notes` piped through `cat` to
    prove no truncation.
  - Removing `"type": "module"` from `tools/release/package.json` turns `check_title_test.ts`
    red; revert the probe.
  - No `Deno.` reference remains under `tools/release/`.

  Depends on: Task 6

- [x] **Task 9: Release-tool workflows on Node and the release-path rehearsal**
  Add `.github/scripts/split-pending.mjs`, the inline `PENDING` script as plain JavaScript with
  the same output lines.

  `release.yml`:
  - `detect` runs `node tools/release/main.ts detect …`, followed by
    `node .github/scripts/split-pending.mjs`;
  - every job's `notes` step (dotnet, rust, typescript) runs on Node, using a `setup-node` with
    `node-version-file: tools/release/.nvmrc` where the job has none;
  - `DENO_VERSION` and `NODE_VERSION` are removed.

  `pr-title.yml` runs
  `node --permission --allow-fs-read=tools/release/ tools/release/main.ts check-title`.

  `release-tool-validation.yml`:
  - runs the Node gates, plus the zero-tests guard;
  - its path filters swap `typescript/deno.json` for `typescript/package.json`,
    `typescript/package-lock.json`, and `typescript/.nvmrc`, and add
    `.github/workflows/release.yml` and `.github/scripts/**`;
  - it gains the `rehearse` job (`fetch-depth: 0`), which runs `detect`, `split-pending.mjs`,
    `notes` for each language at its latest tag's version, `check-title` valid and invalid, and a
    pinned `actionlint`.

  `copilot-code-review.yml` replaces Setup Deno with `setup-node`, plus `npm ci` in both folders
  in its pre-fetch step.

  Done:
  - `actionlint` passes.
  - Running the `rehearse` job's commands locally from the repository root passes, and the
    `detect`/split output matches Task 1's `detect` baseline.
  - `grep -rn -i deno .github/` finds nothing.

  Depends on: Task 7, Task 8

- [x] **Task 10: Guidance, spec-delta documents, and the Deno sweep**
  Apply the design's Spec Deltas to their documents:
  - `docs/guide/versioning.md`: the declaration table and inheritance sentence, plus the lockfile
    mirror;
  - `docs/guide/releasing.md`: the `plan` command, the release-PR file list, and the doc-lint gate;
  - `CONTRIBUTING.md`: the local title check and the per-language gates.

  Apply the design's "Guidance changes" to:
  - `typescript/CLAUDE.md`, `tools/release/CLAUDE.md`, and the root `CLAUDE.md` and `README.md`;
  - `typescript/README.md`;
  - `.claude/agents/typescript-engineer.md` and `typescript-tester.md`;
  - `docs/reference/typescript-immutable-value-libraries.md`.

  Delete `docs/plans/18-node-toolchain-migration-baselines/`.

  Done:
  - `grep -rnwi -E 'deno|dnt' --exclude-dir=node_modules --exclude-dir=.git --exclude-dir=.codegraph .`
    (whole-word, so "denote" doesn't match) finds matches only in
    `CHANGELOG.md` files, `docs/adr/`, Implemented epics, designs, and plans, and this epic's own
    documents.
  - Every command quoted in the updated guides is run once and works as quoted.
  - The "Local check" scenario in the design's `CONTRIBUTING.md` deltas passes as written.

  Depends on: Task 9

---

## Notes

- **Pre-flight amendments (2026-10-24, user-approved):** Task 2's `tsconfig.json` excludes
  `tests/` until Task 3, Task 6's Deno-reference criterion is scoped to code and configs, Task 7
  keeps Setup Deno for `notes`, Task 10's grep is whole-word, and `actionlint` runs as a pinned
  Docker image.
- **Task 3 amendment (2026-10-24, orchestrator):** `deno task check` retires in Task 3, not
  Task 5. Once `tsconfig.json` includes `tests/`, Deno type-checks them with Node's `lib`/`types`
  and fails on `import.meta.url`/`dirname`. Its coverage is already in `npm run check`.
- **actionlint pin** (Task 7): `rhysd/actionlint:1.7.12`. `.github/actionlint.yaml` ignores
  exactly the pre-existing SC2012 shellcheck info finding in `dotnet-benchmarks.yml`. That file
  is out of this epic's scope, so the ignore is scoped to it (orchestrator ruling).
- **Baseline totals** (Task 1): `typescript/` has 473 tests plus 10 `t.step` steps.
  `tools/release/` has 103 tests across 15 files. Biome's `useExplicitType` findings: 111 in
  `typescript/tests/` and 37 in `tools/release/`.
- **One PR.** The tasks are commits on one branch. Merging partway would leave `main` with
  `typescript-validation.yml` on Deno and tests on `node:test` (after Task 3), so no partial
  merge.
- **Why the release-tool core moves before its runtime (Task 6 before Task 8).** It keeps every
  conformance and integration test running on a known-good runtime while the declaration file
  changes underneath it. Task 8's golden-output parity then isolates runtime differences from
  declaration changes.
- **Task 7's half-migrated `release-typescript` job** (gates on Node, `notes` on Deno) exists only
  between commits on the branch and is never merged.
- **Rollout checklist (after merge, not part of any task's Done):**
  1. The first push to `main` runs `release.yml`'s `detect` on Node and reports the expected
     result.
  2. The first `typescript-v*` release publishes, and its tarball installs into a bare project and
     type-checks the README consumer.
  3. The `pr-title` check rejects a bad title on a real PR.

  `workflow_dispatch` is never used as a test, because it re-publishes a real tag.
- **Risk: TypeScript 7.** If TypeDoc ships TypeScript 7 support during implementation, the pin
  stays at 6.0.3 anyway. Upgrading is a later `deps` change, per the design's Non-Goals.

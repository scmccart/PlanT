# Contributing to Planter

Planter is a spec-driven project: non-trivial scope becomes an [OpenSpec](https://github.com/Fission-AI/OpenSpec)
change (proposal, spec deltas, design, tasks) that is approved before code gets written, and
completed changes are archived under `openspec/`. `CLAUDE.md` describes that workflow and the
architecture constraints every change is held to. This page covers the mechanics of getting a
change onto `main`: how to title your pull request, and what that title causes.

## Pull request titles

**Every PR title must be a Conventional Commit.** A check on the PR fails until it is, and because
`main` takes squash merges only, the title you write becomes the single commit that lands. The
release tool reads those commits later to decide which languages release and at what version — so
the title is not decoration, it is the input to the release policy.

The grammar is:

```
type(scope)!: subject
```

The scope and the `!` are optional. Everything else is required, including the space after the
colon.

Valid:

```
feat: add plan repair
fix(rust): handle empty goal
docs: clarify corpus format
feat(dotnet)!: remove Planner.PlanAsync
```

When a title does not parse, the check prints the grammar, every allowed type, and every allowed
scope. This is the actual output for the title `Epic 16 stuff`:

```
::error::Invalid PR title "Epic 16 stuff": missing the ": " separator
Expected format: type(scope)!: subject  (scope and ! are optional)
Allowed types: feat, fix, perf, deps, docs, test, ci, chore, refactor, build, style
Allowed scopes: dotnet, rust, typescript, corpus, fixtures, plugins, docs, ci, release, deps
```

Edit the PR title and the check runs again on the edit; there is nothing to push and no job to
re-run by hand.

The check runs the tool from `main`, never from the PR's own code, so it first appears on pull
requests opened after the release automation itself landed.

You can check a title locally before you open the PR:

```bash
PR_TITLE="fix(rust): handle empty goal" node tools/release/main.ts check-title
```

## Types, and what each one releases

| Type | Release level | Meaning |
|------|---------------|---------|
| `feat` | minor | A new capability. Releases **every** language at the same new `X.(Y+1).0`. |
| `fix` | patch | A bug fix. |
| `perf` | patch | A performance improvement with no behavior change. |
| `deps` | patch | A dependency update that reaches consumers. |
| `docs`, `test`, `ci`, `chore`, `refactor`, `build`, `style` | none | Never releases anything on its own. |

Two things make a change **breaking**:

- a `!` before the colon — on *any* type, including a non-releasable one, so `chore!: …` is
  breaking;
- a `BREAKING CHANGE:` or `BREAKING-CHANGE:` footer at the start of a line in the commit body.

Prefer the `!`. It is visible in review, it is what the title check sees, and it survives the
squash unchanged; a footer only counts if it actually reaches the squash commit's body, which
depends on what the merger leaves in the merge box.

While Planter is below `1.0.0`, a breaking change is a **minor** bump, not a major one, and no title
moves a `0.x` version to `1.0.0` — `0.9.x` becomes `0.10.0`. See
[`docs/guide/versioning.md`](docs/guide/versioning.md).

### Dependency updates

Use `deps:` when the update changes what a consumer resolves — a package reference in
`dotnet/src/`, a crate in `[dependencies]`, a runtime dependency of the npm package. Use
`chore(deps):` for development-only bumps (test libraries, benchmark harnesses, CI actions); those
release nothing.

### Reverts

There is no `revert` type, deliberately: what a revert means for consumers is too situational for
a mechanical rule. **Title a revert PR by its effect**, and note in the body what it reverts:

- `fix: revert …` — the reverted change was released and this ships a patch that undoes it;
- `feat!: …` (or the matching breaking form) — the revert removes surface that was already
  released;
- `chore: revert …` — the reverted change was never released, so nothing needs to go out.

GitHub's own default title for a revert PR (`Revert "…"`) does not parse and fails the check.
Retitle it.

## Scopes

The allowed scopes are `dotnet`, `rust`, `typescript`, `corpus`, `fixtures`, `plugins`, `docs`,
`ci`, `release`, `deps`. Scope is **descriptive only** — it helps a reader skim the history. It
has no effect on what releases.

## Paths decide which languages release

The release tool looks at the files a merged commit touched, not at its scope:

- a file under `dotnet/`, `rust/`, or `typescript/` affects that language;
- a file under `corpus/` or `fixtures/` affects **all three** — they are the shared behavioral
  contract, so a change there changes every implementation's meaning;
- anything else — `docs/`, `tools/`, `.github/`, root files — affects **no** language.

So a `fix` that touches only `rust/` releases only Rust. A `fix` that touches only `corpus/`
releases all three, each at its own next patch. And `fix(ci): repair cache key`, touching only
`.github/`, releases nothing at all, however it is scoped: it is a releasable *type* that reaches
no language.

A `feat` or a breaking change is different — it releases every language, including languages the
change never touched, so that MAJOR.MINOR stays comparable across the three. Those extra releases
say so in their changelogs.

The full policy, worked through with examples, is in
[`docs/guide/releasing.md`](docs/guide/releasing.md).

## How a PR lands

A merged PR appears on `main` as **exactly one commit**, whose subject is the PR title with
GitHub's `(#N)` appended — `feat: add plan repair (#128)`. The individual commits on your branch
stay visible on the closed PR. Keep the branch's commits as working notes if you like; only the
title is contractual.

Nothing you merge publishes anything. Releases happen only when a maintainer merges the release
pull request; see [`docs/guide/releasing.md`](docs/guide/releasing.md).

## Before you open a PR

Run your language's gates from its own folder — none of them run from the repository root. The
exact commands are in [`CLAUDE.md`](CLAUDE.md) under "Build, Test, Format": `dotnet build` /
`test` / `format` from `dotnet/`, `cargo build` / `test` / `clippy` / `fmt` from `rust/`, and
`npm run check` / `test` / `fmt:check` / `lint` from `typescript/`, `tools/release/`, and
`tools/visualizer/` (run `npm ci` first, on the Node pinned in that folder's `.nvmrc`). The
visualizer also has `npm run build`. A change under `typescript/src/` runs the visualizer's checks
in CI, so run those too.

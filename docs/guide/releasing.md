# Releasing

How a Planter release happens, what refuses to happen, and what to do when a release run dies
halfway. This page is for maintainers; contributors want
[`CONTRIBUTING.md`](../../CONTRIBUTING.md), and consumers want
[`versioning.md`](versioning.md).

The policy behind all of it is
[ADR-0007](../adr/0007-shared-minor-versions-with-per-language-patch-releases.md): every language
carries its own version, all three share MAJOR.MINOR, and merging a release pull request is the
only thing that releases anything.

## The short version

1. PRs merge to `main` with Conventional Commit titles.
2. `.github/workflows/release.yml` runs on every push to `main`. It asks the release tool which
   languages have a pending release, and rebuilds one open **release PR** describing them.
3. A maintainer reviews that PR — versions, changelogs, and (for .NET) the public-API diff — and
   merges it.
4. That merge is another push to `main`. This time the tool reports declared versions with no tag,
   and the workflow runs each released language's gates, packages it, tags it, creates its GitHub
   Release, and publishes to the feed.

Nothing else releases. No tag push triggers a workflow; no workflow triggers on `v*`.

## What decides which languages release

The tool reads the first-parent commits on `main` since each language's last release tag, parses
their subjects, and looks at the paths they touched. `node tools/release/main.ts plan`
(from the repository root, on the Node pinned in `tools/release/.nvmrc`) prints the same plan the
workflow would compute, and touches nothing:

```
$ node tools/release/main.ts plan
Nothing to release.
```

The rules, with worked examples:

**A `feat` releases every language at the same new minor.** Suppose the latest releases are
dotnet 0.2.1, rust 0.2.3, typescript 0.2.0, and `feat(rust): add plan repair` merges touching only
`rust/`. The release PR lists all three at **0.3.0**. The .NET and TypeScript changelog sections
say the release contains no changes and exists to keep MAJOR.MINOR aligned.

**A breaking change releases every language too** — at the next minor while the version is below
1.0.0, and at the next major from 1.0.0 on. A `!` on any type, or a `BREAKING CHANGE:` /
`BREAKING-CHANGE:` footer, makes a change breaking. With every language at 0.3.x,
`fix(dotnet)!: rename Planner.Plan` produces **0.4.0** everywhere; with every language at 1.2.x,
the same title produces **2.0.0** everywhere.

**A `fix`, `perf`, or `deps` releases only the languages whose folders it touched**, each at its
own next patch. From dotnet 0.3.0, rust 0.3.1, typescript 0.3.0, a `fix(rust): …` touching only
`rust/` puts **rust 0.3.2** in the release PR and nothing else.

**A patch-level change under `corpus/` or `fixtures/` releases every language**, each at its own
next patch, because those are the shared behavioral contract. From dotnet 0.3.0, rust 0.3.2,
typescript 0.3.0, a `fix(corpus): correct expected plan cost` gives dotnet 0.3.1, rust 0.3.3,
typescript 0.3.1 — divergent patch numbers, one shared minor.

**Everything else releases nothing.** `docs: fix typo` opens no release PR. Neither does
`fix(ci): repair cache key` touching only `.github/` — a releasable type that reaches no language
folder still has nothing to release. If no release PR is open, none is opened.

## The release pull request

After a releasable merge there is exactly **one** open release PR, on branch `release/next`,
labelled `release`. It contains:

- each releasing language's version-declaration bump — `dotnet/Directory.Build.props`,
  `rust/Cargo.toml` (workspace version plus the `=X.Y.Z` internal requirements) and
  `rust/Cargo.lock`, `typescript/package.json` and `typescript/package-lock.json`;
- a new section in each releasing language's `CHANGELOG.md`, grouped into Breaking Changes,
  Features, Fixes, Performance, and Dependencies, each entry linking the PR that contributed it;
- when .NET is releasing, the move of every `PublicAPI.Unshipped.txt` entry into
  `PublicAPI.Shipped.txt` for `Planter`, `Planter.Storage`, and `Planter.Storage.Files`, leaving each
  Unshipped file with only its `#nullable enable` header. **That diff is the release's API
  review** — read it before merging.

Its body is a table of language / from → to, followed by each language's notes. Its title is the
commit it will land as, for example `chore: release dotnet 0.2.0, rust 0.2.0, typescript 0.2.0`.

The branch is rebuilt from `main` on every push, so a second releasable merge updates the same PR
rather than opening another, and the PR never carries conflicts or hand-written commits. **Do not
edit it by hand** — the next push overwrites it, and a hand-edited version that is not a legal
successor of the last release is refused with `DeclarationDrift`.

Because the branch is pushed with a dedicated token (see
[Repository settings](#repository-settings-the-owner-applies)), the release PR gets the ordinary
validation workflows and the title check like any other PR — including Rust validation running
`--locked` against the bumped `Cargo.lock`.

## What merging it does

Each releasing language gets its own job, and every job runs the same fixed order:

> notes → gates → package → smoke test → tag + GitHub Release → registry publish

The order is the safety property. Reading the notes first means a version bumped by hand, with no
changelog section, fails (`NotesMissing`) before any work happens. Gates before tagging means a
failing test leaves no tag and nothing in a feed. A language's gates are its build, test and lint;
for TypeScript they also include doc lint (TypeDoc, run by `npm run check`), and the package smoke
test follows them. Tagging before publishing means nothing reaches a feed that is not addressable
by a tag.

The release path itself is rehearsed before it runs for real: the release-tool validation workflow's
`rehearse` job runs `detect`, the pending split, `notes` for each language's latest tag, and a valid
and an invalid `check-title` with the same flags as the release and title-check workflows, and
lints every workflow with actionlint. A change that would only break on the next release breaks
there first.

Every job checks out the **release commit** — the commit that changed that language's version
declaration — not the commit the run happens to be triggered on, so a PR merged moments after the
release PR can never be swept, unlisted, into the tagged version.

| Language | Tag | GitHub Release | Published |
|----------|-----|----------------|-----------|
| .NET | `dotnet-vX.Y.Z` | "Planter for .NET X.Y.Z", with the `.nupkg` and `.snupkg` files attached | `Planter`, `Planter.Storage`, `Planter.Storage.Files` to the GitHub Packages NuGet feed and then, once approved, to nuget.org (both `--skip-duplicate`) |
| Rust | `rust-vX.Y.Z` | "Planter for Rust X.Y.Z", with the three `.crate` files attached | nothing — GitHub Packages has no Cargo registry; consumers use the tag |
| TypeScript | `typescript-vX.Y.Z` | "Planter for TypeScript X.Y.Z" | `@scmccart/planter` to the GitHub Packages npm feed, after an `npm view` check |

A TypeScript release publishes `@scmccart/planter` at the release version, with type declarations,
to the GitHub Packages npm feed, built and tested on Node only. A consumer with the registry
configured can `npm install @scmccart/planter@<version>`, and `import { planner } from
"@scmccart/planter"` type-checks with `tsc` under `nodenext` and loads under Node; the release smoke
test checks exactly this.

Each release's notes are that language's changelog section for that version, so the changelog and
the release can never disagree — which is also why recovery from a partial failure rolls forward
rather than reverting a section a published release already quotes.

Languages not in the release keep their version, their tags, and their published packages exactly
as they were.

After every release job, one last job rebuilds the release PR. With the new tags in place the plan
is usually empty, and the PR is closed; if something merged while the release ran, the PR reopens
listing only that.

## Keeping MAJOR.MINOR shared

Every language's latest release must agree on MAJOR.MINOR. The tool checks this in two places —
when planning (against the released versions) and when detecting pending releases (against the
declared versions) — and **refuses** rather than releasing a split. Nothing is pushed, tagged, or
published by a refused run.

If `rust/Cargo.toml` on `main` is hand-edited to 0.4.0 while the other two declare 0.3.x, the
workflow fails with:

```
::error::Languages disagree on MAJOR.MINOR: dotnet 0.3.1, rust 0.4.0, typescript 0.3.2; correct rust to 0.3.x
```

The fix is to correct the outlying declaration on `main` and let the next push re-plan — but never
to a version *below* one that has already been released, which is a different refusal
(`DeclarationDrift`) and a harder one to leave. See
[Recovering a failed release](#recovering-a-failed-release).

## Failures you can meet

Every one of these is a message on a failed run, not a partial release.

| Failure | What happened | What to do |
|---------|---------------|------------|
| `Invalid PR title …` | A PR title does not parse. Only the title check raises this; an unparsable subject already on `main` is simply a commit that releases nothing. | Edit the title. |
| `Languages disagree on MAJOR.MINOR …` | Released or declared versions have split — a hand-edited declaration, or a release where one language tagged and another did not. | Correct the named declaration on `main`, upwards: set it to the MAJOR.MINOR the others are on and let that language release and catch up. Never below an already-released version — see [Recovering a failed release](#recovering-a-failed-release). |
| `<language> declares X, which is not a legal next version after Y …` | A declaration went backwards, skipped a step, or was hand-edited. | Restore it to the released version, or to a legal successor. |
| `No <language> version declaration in <file>` | The version element is missing from a declaration file. | Put it back; the file is listed in [`versioning.md`](versioning.md). |
| `No <language>/CHANGELOG.md section for X.Y.Z` | A version was bumped without the release PR, so there are no notes to release with. Raised before any build. | Revert the hand bump and let the tool produce the release PR. |
| `<language> declares X but no first-parent commit between <tag> … changed that declaration` | The tag and the branch disagree about history — the tag names a version no commit on this branch ever declared, so there is no commit to release at. | Re-cut the tag at the commit that declared its version, or correct the declaration file. |
| `No tag <tag>: that version was never released` | A manual re-publish named a version that was never tagged. | Check the version; the manual path only re-publishes existing tags. |

## Approving the nuget.org publish

A .NET release needs a second approval ([ADR-0022](../adr/0022-dotnet-packages-are-also-published-to-nuget-org.md)).
When its tag, GitHub Release and GitHub Packages publish are done, the job **Publish to nuget.org**
waits. The run on the Actions tab shows *Review deployments*.

1. Look at the GitHub Release: the version, the notes, and the attached packages, which are the files
   the job will publish. A version on nuget.org can be unlisted, and never replaced or deleted.
2. Approve, or reject. Rejecting undoes nothing: the version stays tagged and on GitHub Packages.

**Decide soon.** Release runs go one at a time, so until you approve or reject, later pushes to `main`
do not update the release PR and nothing else releases.

## Recovering a failed release

**If only *Publish to nuget.org* failed or was rejected**, press *Re-run failed jobs* on that run. It
publishes the same files, skips what nuget.org already has, and asks for approval again. If the run's
packages have expired, use the manual entry point described under "A failure after the tag". Never
re-run *all* jobs. A failure at *Get a short-lived nuget.org key* means that the policy on nuget.org does
not match (see [the settings](#repository-settings-the-owner-applies)); correct it, then re-run.

For everything else there are three cases, and which one you are in depends on whether the tag exists. The middle case
splits further on whether *any* language tagged, and on whether the release commit has already
been reverted — so read it to the end before acting.

**A transient failure before the tag** — a flaky gate, a runner fault. Nothing was tagged and
nothing was published. Re-run the failed job. Any later push to `main` also retries on its own:
the version is still declared and still untagged, so the tool still reports it as pending.

**A real failure before the tag** — the release commit itself cannot pass a language's gates. This
is unlikely, because the release PR passed the same gates. Do not patch the release commit. What
to do next depends on whether *any* language already tagged, and the two answers are opposites, so
check first:

```bash
git fetch --tags && git tag --list 'dotnet-v0.2.0' 'rust-v0.2.0' 'typescript-v0.2.0'
```

(using the version the release PR was cutting). The release jobs are independent, so a `feat` that
releases all three languages normally fails *partially*: two tag and publish, one does not.

***No language tagged.*** Nothing is published and nothing is addressable. Revert the release
commit with a `chore:` title (retitle GitHub's default `Revert "…"`, which does not parse); that
releases nothing and returns every declaration to its released version. Merge the real fix, and a
fresh release PR appears listing it.

***Some language tagged.*** **Do not revert.** Those tags and their packages are public and cannot
be withdrawn, and a revert would put every declaration *below* a released version — the
`DeclarationDrift` state, which fails `detect` on every subsequent push to `main` and so stops
every release job and the release PR alike, with the feed still holding the version you just
un-declared. It would also delete a changelog section that a published GitHub Release already
quotes.

Roll forward instead. The tagged versions stand; the lagging language catches up to them:

1. Land one commit that fixes the gate failure **and brings every language's version declaration
   to the highest already-tagged version** — for the languages that tagged, that is where they
   already are; for the lagging language, it is the re-declaration that makes `detect` release at
   *this* commit instead of the original release commit.
2. On merge, `detect` reports exactly the language that did not tag — `["typescript-v0.2.0"]` —
   its job runs at the new commit, and the tags converge.

Nothing is deleted, nothing is re-published, and every tag still points at a commit whose changelog
section is that release's notes.

***Already reverted, after some language tagged.*** Reverting is the instinctive move, and it is
what someone working from memory does, so this state is worth knowing even though it should be
rare. Rolling forward does **not** get you out of it, because the revert removed the changelog
sections along with the version bumps. Nudging declarations from here fails either way:

- move only the lagging language's declaration →
  `::error::Languages disagree on MAJOR.MINOR: dotnet 0.1.0, rust 0.1.0, typescript 0.2.0`;
- move all three → `detect` is satisfied and reports the lagging language pending, and the release
  then stops at its first gate with `::error::No typescript/CHANGELOG.md section for 0.2.0`. That
  is the notes gate working: it refuses to tag a version that has no notes.

**Revert the revert.** Put the release commit's content back in full — all three version
declarations *and* the changelog sections the revert deleted. With those restored, `detect` is
clean, `notes` succeeds, and the language that never tagged releases and catches up, exactly as in
the roll-forward case above. Carry the gate fix in the same commit.

In every one of these sub-states, until the lagging language tags, the languages' *released*
versions disagree on MAJOR.MINOR, so the release PR job refuses with
`Languages disagree on MAJOR.MINOR …` on each push. That is the expected reading of the state, not
a second fault: it clears when the lagging language's release lands.

**A failure after the tag** — the tag and GitHub Release exist but the push to GitHub Packages failed.
**Do not press re-run**: the automatic path would try to create a release that already exists and fail.
Use the manual entry point instead. On the Actions tab, run the **Release** workflow with
`workflow_dispatch`, giving `language` and `version`:

- it checks out the existing tag, and fails with `No tag …` if there is none;
- it repeats the gates, the packaging, and the smoke test;
- it replaces the release assets with `gh release upload --clobber`;
- it publishes with the duplicate-tolerant commands (`dotnet nuget push --skip-duplicate`, and an
  `npm view` pre-check before `npm publish`);
- for .NET, it then waits for the nuget.org approval, as a release does;
- it creates no tag and no version, and it does not touch the release PR.

Running it again on a version that is already fully published succeeds and changes nothing.

To re-publish a version tagged before the move to Node (the 0.2.0 releases and earlier), set *Use
workflow from* to that version's tag, for example `typescript-v0.2.0`, instead of `main`. The tool
and toolchain those tags carry are the previous ones, and `main` cannot run them: the run must use
the workflow and toolchain recorded at the tag.

The same holds for every version below 0.4.0, which was released when the project was named PlanT: the
workflow on `main` looks for the new project and package names, which those tags do not have. Versions
from 0.4.0 on are dispatched from `main` as described above.

## Repository settings the owner applies

These live outside the repository and cannot be set from inside it. The release process depends on
all six.

**Squash merging only, with the PR title as the commit message.** In *Settings → General → Pull
Requests*: allow squash merging, disable merge commits and rebase merging, and set the default
squash commit message to **"Pull request title and description"**. The title becomes the commit's
subject either way; the description becomes its body, which is where a `BREAKING CHANGE:` footer
is read from, so the title-only option would silently disable that path. The policy reads squash
subjects, so a merge commit or a rebase would put commits on `main` the tool never sees as titles. *Verify*: merge any PR and confirm `main` gained exactly one commit whose
subject is the PR title with `(#N)` appended — `git log --oneline -1 main`.

**The title check as a required status.** In *Settings → Rules* (or branch protection for `main`),
require the status check **Check PR title**. Without it a mistitled PR can still be merged, and a
mistitled commit releases nothing or the wrong thing. *Verify*: open a PR with a bad title and
confirm the merge button is blocked, then fix the title and confirm it clears.

**Require branches to be up to date before merging.** Same ruleset. The release PR is rebuilt from
`main` on every push; this setting stops a maintainer from merging a release PR that predates a
later merge, which would tag versions computed against stale history. *Verify*: with a release PR
open, merge an unrelated PR and confirm the release PR reports it is out of date until the
workflow rebuilds it.

**The `RELEASE_PR_TOKEN` secret.** A fine-grained personal access token (or GitHub App token)
scoped to **this repository only**, with **Contents: read and write** and **Pull requests: read
and write**. It exists for one reason: a branch pushed with the default `GITHUB_TOKEN` does not
start other workflows, so the release PR would get no validation. It is used *only* to push
`release/next` and to open or edit the release PR; tagging, GitHub Releases, and package
publishing all use the default `GITHUB_TOKEN`. Add it under *Settings → Secrets and variables →
Actions*. *Verify*: `gh secret list` shows `RELEASE_PR_TOKEN`, and the first release PR has the
ordinary validation checks running on it.

**The `release` label.** The tool creates the release PR with `--label release`, and `gh pr create`
fails if the label does not exist, so create it before the first release PR:

```bash
gh label create release --description "Release pull request, generated by tools/release"
```

*Verify*: `gh label list` includes `release`.

**Trusted publishing to nuget.org.** Three settings, and no stored key:

- An environment named `release` (*Settings → Environments*) that allows only the branch `main` and
  has the owner as required reviewer. *Verify*: `gh api repos/scmccart/Planter/environments/release`
  shows both rules, and `.../release/deployment-branch-policies` lists only `main`.
- The repository variable `NUGET_USER` (*Settings → Secrets and variables → Actions → Variables*): the
  name of the nuget.org profile that publishes. Without it the job is skipped. *Verify*:
  `gh variable list` shows it.
- A trusted publishing policy in that nuget.org account, for the repository owner `scmccart`, the
  repository `Planter`, the workflow file `release.yml` and the environment `release`. *Verify*: only a
  publish can, at the step *Get a short-lived nuget.org key*.

Renaming the repository, `release.yml` or the environment breaks publishing until the policy names the
new one.

## Things that are not releases

- **PR-validation prerelease packages** (`X.Y.Z-prNN-<sha>`) are published by .NET validation on
  every PR so a change can be tried before merge. They are not releases, they are not tagged, and
  they take `X.Y.Z` from the .NET version declaration.
- **The `v0.1.0` tag** is the baseline every language's numbering continues from. It is never
  moved, re-tagged, or re-released.
- **Pushing a tag** does nothing. No workflow in this repository triggers on a tag; push `v9.9.9`
  and nothing runs.

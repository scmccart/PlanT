# Design

## Context

See proposal.md for why. The constraints that shape the approach:

- `~/src/agent-plugins` (at `bb56b84`) defines the pattern. Its `tools/build_plugins.py` is a zero-dependency Python 3.10+ CLI (`build`, `check`, `validate`, `list`). It reads `src/catalog.json` and `src/plugins/<plugin>/` (a `plugin.json` manifest, `skills/<skill>/SKILL.md` with references and assets, and optional `claude/` and `antigravity/` overlays copied to the package root). It renders `{{@var}}` and `{{@if target}}` markers, and writes `dist/claude/<plugin>` (`.claude-plugin/plugin.json`), `dist/antigravity/<plugin>` (`plugin.json`), and `.claude-plugin/marketplace.json`. Its paths are fixed relative to one root: `src/`, `dist/`, and `.claude-plugin/`.
- Claude Code reads a GitHub marketplace from `.claude-plugin/marketplace.json` at the repository root. A plugin's `source` may be any relative path inside the repository.
- A Claude Code plugin declares language servers in `.lsp.json` at the plugin root: a map from server name to `command`, `args`, and `extensionToLanguage`. Claude Code runs the server over stdio and, by default, pushes its diagnostics into context after edits.
- The repository root holds the three language folders, the shared contract (`docs/`, `corpus/`, `fixtures/`), and `tools/`. `tools/` is where code that reads several language folders lives (CLAUDE.md, Repository Layout).
- The TypeScript port runs its `.ts` sources directly on the pinned Node, with no build step, and has no runtime dependencies. Every port loads the shared `fixtures/language/` conformance cases identically.
- The release tool decides releases by touched paths. A path outside the language folders and the shared corpus and fixtures releases nothing. PR-title scopes are a fixed list in `tools/release/src/core/title.ts`, and the title check runs from `main`.

## Goals / Non-Goals

**Goals:**
- Keep the copied build tool as close to its origin as possible, so a later re-copy is a small diff.
- Make every `.plant` example in the plugin executable truth, checked on every change that could break it.
- Keep each skill short, and put depth in its `references/`, loaded only when needed.

**Non-Goals:**
- A shared library between this repository and `agent-plugins`.
- Checking prose claims beyond the `.plant` examples. Embedding snippets are checked by hand once, during implementation.

## Decisions

### 1. Layout: sources and output under `plugins/`, catalog at the root

```text
.claude-plugin/marketplace.json        # generated; plugin source ./plugins/dist/claude/plant
plugins/
├── src/
│   ├── catalog.json                   # marketplace name `plant-plugins`, plugins: ["plant"]
│   └── plugins/plant/
│       ├── plugin.json                # targets: claude, antigravity
│       ├── claude/.lsp.json           # Claude-only overlay
│       └── skills/
│           ├── plant-language/        # SKILL.md + references/
│           ├── plant-embedding/       # SKILL.md + references/{dotnet,rust,typescript}.md
│           └── plant-lsp/             # SKILL.md + references/editors.md
└── dist/{claude,antigravity}/plant/   # generated
tools/plugins/
├── build_plugins.py                   # copied from agent-plugins, path constants changed
├── test_build_plugins.py              # copied tests, adjusted to the paths
├── check_examples.ts                  # Node: extract and load every `.plant` example
└── check_examples_test.ts
```

The repository root stays as it is, except for `plugins/` (content, not a language) and the one root file Claude Code requires. Install is `claude plugin marketplace add scmccart/PlanT`, then `claude plugin install plant@plant-plugins`.

Alternatives: the agent-plugins layout exactly (`src/` and `dist/` at the root) would read as source code for a fourth language, and would collide with what the root README says the root holds. `--root plugins` with the catalog under `plugins/.claude-plugin/` would leave the tool unchanged, but Claude Code would not find the marketplace at the repository root.

### 2. The copy changes only its paths

The tool keeps one repository root but resolves three locations from it: sources at `plugins/src`, output at `plugins/dist`, and the catalog at `.claude-plugin/marketplace.json`, with each plugin's `source` written as `./plugins/dist/claude/<name>`. Its header records the origin commit and lists these changes. Everything else (templating, overlays, the static checks, `validate`'s optional `claude` and `agy` validators) is untouched. The copied tests are adjusted only where they assert paths.

### 3. Example marking in fenced blocks

A fenced block whose info string is `plant` is a checked example. A failing example is marked in the info string: `plant fails=<errorKind>@<line>:<column>`, for example ` ```plant fails=nonGroundFact@1:8`. The checker:

- scans every `.md` under `plugins/src/plugins/` (the sources, so a failure names an editable file);
- rejects a `plant` block holding a `{{@` template marker, because a checked example must be the same in both targets;
- rejects an info string it can't parse;
- loads each block's text as one document and compares it with the mark, reporting the file, the block's starting line, and both errors.

Blocks tagged `text`, or with a host language, are not checked. Prose fragments that aren't whole documents use `text`.

Alternative: an HTML comment before the block. Rejected, because the info string travels with the block when it is moved or copied.

### 4. The TypeScript loader checks the examples

`check_examples.ts` imports `typescript/src/language/mod.ts` and runs on the pinned Node with `--permission`, reading only `plugins/src/` and `typescript/src/`. Every port passes the same conformance fixtures, so one loader stands for all three. The TypeScript loader needs no build and no `npm ci`, and a tool under `tools/` may read a language folder. The load error kind is compared by its name from the shared design (`nonGroundFact`), which is what the skills use.

Alternatives: the Rust loader through a new `examples/` program in `plant-language` would add a file to a published crate, and cause a Rust release, for tooling. The language server has no batch check mode, and adding one would grow ADR-0012's scope.

### 5. Skill content is derived, not invented

Each skill restates the contract from its source of truth: `docs/designs/language.md` and `docs/guide/language-server.md` for `plant-language` and `plant-lsp`, and each port's README and public API for `plant-embedding`. Each `SKILL.md` covers what an agent needs in most cases (for `plant-language`: the clause forms, the five most common errors, the lints, and a worked domain), with the full error-kind table and grammar in `references/`. Links to depth are full `https://github.com/scmccart/PlanT/blob/main/...` URLs. Descriptions name concrete triggers, such as `.plant` files, "PlanT domain", "load error", "embed the planner", and "plant-language-server".

### 6. The Claude overlay declares the server

`plugins/src/plugins/plant/claude/.lsp.json`:

```json
{ "plant": { "command": "plant-language-server", "extensionToLanguage": { ".plant": "plant" } } }
```

`command` is the bare binary name, so it resolves through `PATH`, where the install scripts suggest putting it. With no binary, Claude Code reports the server as failing to start, and `plant-lsp` says how to install it. The Antigravity package gets no equivalent. Antigravity has no built-in language-server declaration; it reaches language servers through third-party MCP bridges, which this plugin does not depend on. `plant-lsp` covers wiring the server by hand there.

### 7. Versioning and release

The plugin has its own version in `plugin.json`, starting at `0.1.0`, bumped by hand when a skill changes, and outside the release tool. Each skill names the PlanT release its API and syntax describe (`0.3.0`). A `plugins` scope joins the PR-title scopes, so plugin PRs can be titled `docs(plugins): ...` or `feat(plugins): ...`. Plugin paths cause no library release under the existing path rule. This change's own PR is titled without a scope, because the title check runs from `main`, where `plugins` is not yet allowed.

### 8. The validation workflow

`plugins-validation.yml` runs on pull requests and pushes to `main`, path-filtered to `plugins/**`, `tools/plugins/**`, `.claude-plugin/**`, `typescript/src/**`, and itself. Its steps:

1. `python3 tools/plugins/build_plugins.py check`;
2. `python3 -m unittest discover -s tools/plugins`;
3. on the Node version pinned in `typescript/.nvmrc`, `node --test tools/plugins/check_examples_test.ts`;
4. `node --permission ... tools/plugins/check_examples.ts`.

`build_plugins.py validate` also runs the `claude` and `agy` validators, which aren't on the runners. It runs locally during implementation, not in CI.

### 9. ADR-0013

It records that agent plugins live in this repository under `plugins/`, built by a copied tool, and that their `.plant` examples are checked by a real loader. It also records that the plugin is guidance derived from the shared contract and never a second source of it. Where a skill and `docs/designs/language.md` disagree, the design wins and the skill is the bug.

## Risks / Trade-offs

- [The copied tool drifts from `agent-plugins`] → The header records the origin commit and the path-only changes, so a re-copy is mechanical.
- [Embedding snippets go stale as APIs change] → Each snippet is checked by hand once during implementation, kept short, and paired with the port's README link. A later change can add compiled snippets.
- [The TypeScript loader alone checks examples, and a port-specific bug could hide] → The conformance fixtures already hold the ports identical, and the language-design rule wins over any port.
- [Claude Code shows a failing server when the binary is missing] → `plant-lsp` and the guide say to install the server first. The failure is limited to `.plant` files.
- [Antigravity skill semantics differ from Claude's] → The copied tool's templating already handles the known differences, such as the instructions file and the tool names. `validate` runs locally with `agy` when it is available.

## Migration Plan

Additive. Rollback is removing `plugins/`, `tools/plugins/`, `.claude-plugin/`, and the workflow. Users who added the marketplace would see it emptied.

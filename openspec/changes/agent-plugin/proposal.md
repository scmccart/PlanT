# Proposal

## Why

PlanT now has a text language, three embeddable libraries, and a language server, and agents are increasingly the ones writing domains and wiring PlanT into hosts. An agent working from training data alone does not know the PlanT language. It writes Prolog rules (`:-`), nested terms, or misspelled predicates the loader accepts silently, and it guesses at each port's API. The repository is now public, so it can ship guidance that installs from the repository itself, the same way the user's `agent-plugins` repository ships theirs.

## What Changes

- Add one agent plugin, `plant`, with three skills:
  - `plant-language`: write and fix `.plant` files. Covers the grammar, the lexical rules, the error kinds and what usually causes each, the lints `PLANT001`–`PLANT005`, the canonical layout, and how to model a domain (facts, operators with `needs`/`adds`/`drops` and `cost`, goals).
  - `plant-embedding`: embed PlanT in a host program in .NET, Rust, or TypeScript. Covers installing the package, loading a `.plant` text, calling the planner, reading the plan or the failure value, simulating and validating plans, and writing documents back.
  - `plant-lsp`: install `plant-language-server` and wire it into an editor or agent client. Covers the install scripts, version pinning, editor configuration, and `.editorconfig` lint configuration.
- The Claude Code package also declares the language server in `.lsp.json`, so Claude Code runs it on `.plant` files whenever the binary is on `PATH` and pushes its diagnostics into the agent's context after edits.
- Follow the `agent-plugins` pattern. Canonical, templated sources live under `plugins/src/`. A copy of that repository's zero-dependency Python build tool, under `tools/plugins/`, emits native packages for Claude Code (`plugins/dist/claude/`) and Antigravity (`plugins/dist/antigravity/`), plus the Claude marketplace catalog at `.claude-plugin/marketplace.json`. The generated output is committed, so the repository installs directly with `claude plugin marketplace add scmccart/PlanT`.
- Add a `plugins-validation` workflow. It checks that the committed output matches the sources, runs the build tool's tests, and loads every `.plant` example in the skills with the TypeScript loader. An example marked as a failure must fail with the error kind and position it states. The workflow runs when the plugin sources, the tool, or the TypeScript language module change.
- Add `plugins` as an allowed PR-title scope. Plugin changes cause no library release.
- Record the decision in ADR-0013.

## Capabilities

### New Capabilities
- `agent-plugin`: the `plant` agent plugin. Covers its three skills and what each must cover, the Claude Code language-server declaration, the dual-target build from canonical sources, installation from the repository, and the requirement that every `.plant` example in it loads, or fails, as it says.

### Modified Capabilities
- `repository-layout`: adds a requirement that the plugin has its own path-filtered `plugins-validation` workflow, alongside the per-language and release-tool workflows.

## Impact

- New: `plugins/src/` (catalog, the `plant` manifest, three skills, a Claude overlay holding `.lsp.json`), `plugins/dist/` (generated), `.claude-plugin/marketplace.json` (generated), `tools/plugins/` (the copied build tool and its tests, and a Node example checker), `.github/workflows/plugins-validation.yml`, `docs/adr/0013-*.md`, and a `docs/guide/agent-plugin.md` page.
- Changed: `tools/release/src/core/title.ts` (the `plugins` scope) and its tests; the README, CLAUDE.md (repository layout and documentation map), and `.gitattributes` (the generated output stays LF).
- No change to any library, the language server, the language, the corpus, or the fixtures. No release is caused.
- The new tooling depends on Python 3.10+ for the build tool, which is preinstalled on GitHub runners, and on Node, already pinned for the release tool, for the example checker.
- ADRs: relies on ADR-0004 (one repository, shared contracts at the root), ADR-0011 (the language is a shared contract, so a skill restates it rather than inventing rules), and ADR-0012 (the language server ships as release binaries that the `plant-lsp` skill installs). ADR-0013 records the plugin's place in the repository.

## Out of Scope

- Publishing the plugin to any marketplace other than this repository's own catalog.
- Compiling or running the embedding code snippets in CI. Only `.plant` examples are checked. Snippets stay short, and each one points at the port's README.
- Keeping the copied build tool in sync with `agent-plugins` automatically.
- An Antigravity language-server integration. Antigravity reaches language servers only through third-party MCP bridges, and the plugin takes no third-party dependency. The `plant-lsp` skill covers wiring the server by hand there.
- Other agents or clients (Cursor, Copilot) beyond the guidance in `plant-lsp`.

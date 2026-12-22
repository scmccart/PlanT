# 13. Agent plugins are guidance in the repository, checked against the loader

Date: 2026-12-22

## Status

Accepted

## Context

Agents now write PlanT domains and wire PlanT into hosts. An agent working from training data
alone does not know the PlanT language. It writes Prolog rules (`:-`) and nested terms, which the
language does not have, and misspelled predicates, which the loader accepts in silence. It also
guesses at each port's API. The `agent-plugin` change adds a plugin, `plant`, with three skills
that teach an agent to write `.plant` files, embed the planner, and set up the language server.

The repository is public, so it can ship that plugin itself. The maintainer's `agent-plugins`
repository already ships plugins for two clients, Claude Code and Antigravity, built from
templated sources by a zero-dependency Python tool.

The forces in play:

- **Guidance that teaches a language goes stale when the language changes.** A skill that shows
  a wrong example teaches the mistake it was meant to prevent, and nobody notices until an agent
  repeats it.
- **The language already has one contract.** [ADR-0011](0011-plant-language-is-a-shared-contract.md)
  makes [`language.md`](../designs/language.md) and its conformance cases the single definition
  of the language. A second description that can disagree with it is a second contract in all
  but name.
- **The repository root is reserved.** Per [ADR-0004](0004-multi-language-implementations-in-one-repository.md),
  the root holds the language folders and the shared inputs (`docs/`, `corpus/`, `fixtures/`), and
  `tools/` holds code that reads more than one language folder. Claude Code reads a GitHub
  marketplace only from `.claude-plugin/marketplace.json` at the repository root.
- **Plugins are not libraries.** A change to a skill should cause no library release, and should
  not run the language workflows.

The alternatives considered:

1. **A separate plugin repository**, or a plugin inside `agent-plugins`. Install would still be
   one command, but the examples would be checked against a released loader at best, and a
   language change could land without its skills changing in the same pull request.
2. **The `agent-plugins` layout as it is**, with `src/` and `dist/` at the root. This leaves the
   copied tool untouched, but a root `src/` reads as a fourth language and contradicts what the
   root holds.
3. **Unchecked prose and examples.** Cheapest to write, and exactly the guidance that goes stale.
4. **Checking the examples with every port's loader.** The conformance cases already hold the
   three loaders identical, so a second and third check adds CI time and catches nothing new.

## Decision

We will ship agent plugins from this repository, as guidance derived from the shared contract,
with every `.plant` example checked by a real loader.

1. **Plugins live under `plugins/`.** Canonical sources are under `plugins/src/`, and the
   generated packages for Claude Code and Antigravity are under `plugins/dist/`. The one root
   file outside it is `.claude-plugin/marketplace.json`, which Claude Code requires. Both are
   generated, committed, and checked against a fresh build in CI.
2. **The build tool is a copy.** `tools/plugins/build_plugins.py` is copied from `agent-plugins`.
   Only its paths change, and its header records the origin commit and those changes, so a later
   re-copy is a small diff. Nothing keeps the copies in sync automatically.
3. **Every `.plant` example is executable truth.** A fenced `plant` block in a skill must load, and
   a block marked `plant fails=<kind>@<line>:<column>` must fail with exactly that first error. A
   Node checker under `tools/plugins/` loads every block with the TypeScript loader, which needs no
   build. The `plugins-validation` workflow runs it whenever the plugin sources, its tooling, or
   `typescript/src/` change, so a language change that breaks an example fails in the same pull
   request.
4. **The plugin is guidance, never a second source of the contract.** Each skill restates rules
   from `language.md`, the language-server design and guide, and each port's public API. It adds
   no rule of its own. Where a skill and `language.md` disagree, the design wins and the skill is
   the bug.
5. **The plugin is outside the library release.** It has its own version in `plugin.json`, bumped
   by hand, and its paths cause no library release. PR titles may use the `plugins` scope.

## Consequences

**Positive:**

- An agent with the plugin installed writes `.plant` files that load, and gets the language
  server's diagnostics in Claude Code without further setup once the binary is on `PATH`.
- A language change and the skill examples it affects change together, and CI enforces it.
- Install is one marketplace command in Claude Code, straight from the repository.
- The root gains only `plugins/` and the one file Claude Code requires.

**Negative / risks:**

- **The copied tool drifts from its origin.** Mitigation: the header's origin commit and list of
  changes make a re-copy mechanical.
- **Only `.plant` examples are checked.** Embedding snippets in .NET, Rust, and TypeScript can go
  stale when an API changes. Mitigation: they are short, they name the PlanT release they
  describe, and each points at its port's README.
- **One loader checks the examples.** A bug in only the TypeScript loader could pass a wrong
  example. Mitigation: the conformance cases hold the loaders identical, and the design wins over
  any port.
- **Committed generated output.** A source edit without a rebuild fails CI. Mitigation: the
  failure names the stale files and the command that regenerates them.
- **Antigravity gets no language-server declaration.** It reaches language servers only through
  third-party MCP bridges, and the plugin takes no third-party dependency. The `plant-lsp` skill
  covers wiring the server by hand there.

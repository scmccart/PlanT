# The Planter Agent Plugin

`planter` is an agent plugin for Claude Code and Antigravity. It teaches a coding agent to write
`.plant` files that load, to embed the Planter planner in a .NET, Rust, or TypeScript host, and to
install and set up the Planter language server. In Claude Code it also runs the language server on
`.plant` files, so the agent sees load errors and lint warnings after each edit.

The plugin is guidance, not a second definition of the language. Each skill restates the shared
contract: [`docs/designs/language.md`](../designs/language.md), the
[language server guide](language-server.md), and each port's public API. Where a skill and
`language.md` disagree, the design is right and the skill is the bug.
[ADR-0013](../adr/0013-agent-plugins-are-guidance-checked-against-the-loader.md) records the
decision.

## Install

### Claude Code

Add this repository as a marketplace, then install the plugin from it:

```sh
claude plugin marketplace add scmccart/Planter
claude plugin install planter@planter-plugins
```

The marketplace is named `planter-plugins`, and `planter` is its only plugin. To get the language
server's diagnostics too, install `planter-language-server` and put it on `PATH` first (see
[the language server guide](language-server.md#install)).

### Antigravity

Install from a clone of the repository. Either install the package into
`~/.gemini/config/plugins/`:

```sh
agy plugin install <clone>/plugins/dist/antigravity/planter
```

Or load it live from the clone by adding an entry to `~/.gemini/config/plugins.json`:

```json
{
  "entries": [
    { "path": "<clone>/plugins/dist/antigravity" }
  ]
}
```

Replace `<clone>` with the path to your clone, such as `~/src/Planter`.

## The skills

| Skill | Use it for |
| --- | --- |
| `planter-language` | Writing, reviewing, and fixing `.plant` files: facts, limits, operators with `needs`, `adds`, `drops`, and `cost`, and goals. Covers the lexical rules, every load error kind with its usual cause and fix, the lints `PLANT001` to `PLANT006`, the canonical layout, and how to model a domain. |
| `planter-embedding` | Calling Planter from a host program: installing the package, loading a `.plant` text, planning for a goal, reading the plan or the failure value, bounding a call, watching the search, simulating and validating a plan, and writing a document back. One reference per port. |
| `planter-lsp` | Installing `planter-language-server` on Linux or Windows, pinning a version, wiring it into an editor or agent client, and configuring its lints with `.editorconfig`. |

An agent loads a skill when its task matches the skill's description, such as a `.plant` file, a
load error, "embed the planner", or `planter-language-server`. Each skill keeps the common cases in
its `SKILL.md` and the full detail in its `references/`, which the agent reads only when it needs
them. A skill works without a checkout of this repository. Its links to more depth are full URLs
to the published docs.

Each skill names the Planter release its syntax and API describe. The plugin has its own version, in
`plugin.json`, separate from the library versions.

## The language server in Claude Code

The Claude Code package declares the language server in `.lsp.json`:

```json
{
  "plant": {
    "command": "planter-language-server",
    "extensionToLanguage": {
      ".plant": "plant"
    }
  }
}
```

Claude Code starts the server over stdio for `.plant` files and adds its diagnostics to the
agent's context after edits. The command is the bare binary name, so it must be on `PATH`. If the
binary is missing, Claude Code reports that the server failed to start. The failure affects only
`.plant` files, and the `planter-lsp` skill says how to install the server.

The Antigravity package has no language-server declaration. Antigravity reaches language servers
only through third-party MCP bridges, and the plugin takes no third-party dependency. The
`planter-lsp` skill covers wiring the server by hand there.

## Editing the plugin

### Layout

```text
.claude-plugin/marketplace.json        # generated: the Claude Code marketplace catalog
plugins/
├── src/                               # canonical sources: edit these
│   ├── catalog.json                   # the marketplace name and its plugins
│   └── plugins/planter/
│       ├── plugin.json                # name, version, targets
│       ├── claude/.lsp.json           # Claude Code only
│       └── skills/<skill>/            # SKILL.md and references/
└── dist/                              # generated: never edit by hand
    ├── claude/planter/
    └── antigravity/planter/
tools/plugins/
├── build_plugins.py                   # the build tool, copied from agent-plugins
├── test_build_plugins.py              # its tests
├── check_examples.ts                  # loads every .plant example in the sources
└── check_examples_test.ts             # its tests
```

Edit only `plugins/src/`. Text that differs between the two clients uses the build tool's
`{{@var}}` and `{{@if claude}}` ... `{{@endif}}` markers, and files for one client only go in that
client's overlay folder (`claude/` or `antigravity/`). The header of
[`tools/plugins/build_plugins.py`](../../tools/plugins/build_plugins.py) records where the tool was
copied from and what was changed.

### Build and check

Run these from the repository root. The build tool needs Python 3.10 or later and nothing else:

```sh
python3 tools/plugins/build_plugins.py list       # plugins, versions, targets, and skills
python3 tools/plugins/build_plugins.py build      # regenerate plugins/dist/ and the marketplace
python3 tools/plugins/build_plugins.py check      # fail if the generated output is stale
python3 tools/plugins/build_plugins.py validate   # check, static checks, then the claude and agy validators
python3 -m unittest discover -s tools/plugins     # the build tool's tests
```

`validate` also runs the `claude` and `agy` CLI validators, so it needs both installed. CI does not
have them and runs `check` instead.

After editing a source, run `build` and commit the regenerated `plugins/dist/` and
`.claude-plugin/marketplace.json` with it. CI fails when they do not match a fresh build.

### `.plant` examples

Every fenced block tagged `plant` in a skill or reference is a checked example, and must be a
complete document:

````markdown
```plant
axeAvailable.

operator GetAxe
    needs axeAvailable
    adds hasAxe.

?- hasAxe.
```
````

An example that shows a mistake states the first error it must fail with, as a kind from
`language.md` and a 1-based line and column:

````markdown
```plant fails=nonGroundFact@1:11
at(robot, ?room).
```
````

A `plant` block may not contain `{{@` template markers, because a checked example must read the
same in both packages. For fragments that are not whole documents, tag the block `text`. Blocks
with any other tag are not checked.

The checker loads each example with the TypeScript loader, on the Node version pinned in
`typescript/.nvmrc`:

```sh
node --test tools/plugins/check_examples_test.ts
node --permission --allow-fs-read=plugins/src/ --allow-fs-read=typescript/src/ \
  --allow-fs-read=tools/plugins/ tools/plugins/check_examples.ts
```

A failure names the file, the block's starting line, and the expected and actual errors.

### CI and releases

The `plugins-validation` workflow
([`.github/workflows/plugins-validation.yml`](../../.github/workflows/plugins-validation.yml)) runs
when `plugins/`, `tools/plugins/`, `.claude-plugin/`, `typescript/src/`, or the workflow itself
changes. It checks that the generated output is current, runs the build tool's tests, type-checks
and lints the example checker, runs its tests, and loads every example. Because it also runs on
changes to `typescript/src/`, a language change that breaks an example fails in the same pull
request. A plugin-only change runs no language workflow.

Plugin changes cause no library release. PR titles for them may use the `plugins` scope, such as
`docs(plugins): explain PLANT003`. When a skill changes, bump `version` in `plugin.json` by hand.

# The Planter Language Server

`planter-language-server` gives your editor support for `.plant` files: load errors as you type,
warnings for likely mistakes, an outline, go to definition, find references, hover, completion,
and formatting. It speaks the Language Server Protocol over stdio, so any editor with an LSP
client can use it. There is no editor extension to install.

The server is a single executable built from the Rust implementation. It works for every Planter
user, whichever host language you plan from: it checks the file, not your code. The design is
[`docs/designs/language-server.md`](../designs/language-server.md), and the reason it exists only
in Rust is [ADR-0012](../adr/0012-language-server-is-a-rust-only-tool-shipped-as-binaries.md).

## Install

Prebuilt binaries for Linux (x86-64 and ARM64) and Windows (x86-64) are attached to each Rust
GitHub Release, starting with the first Rust release that includes the server. An install script
downloads the right one, checks it against the release's `SHA256SUMS`, and installs it in your
user directory. Neither script needs root or administrator rights, and on any failure, such as a
checksum mismatch, it installs nothing.

### Linux

```bash
curl -fsSL https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.sh | bash
```

This installs the newest Rust release's server as `~/.local/bin/planter-language-server`. If that
directory is not on your `PATH`, the script tells you how to add it.

To install a specific version, pass `--version` through `bash -s --`, or set `PLANTER_LSP_VERSION`:

```bash
curl -fsSL https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.sh | bash -s -- --version 0.4.0
curl -fsSL https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.sh | PLANTER_LSP_VERSION=0.4.0 bash
```

To install somewhere else, set `PLANTER_INSTALL_DIR`. Set it on `bash`, not on `curl`:

```bash
curl -fsSL https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.sh | PLANTER_INSTALL_DIR="$HOME/bin" bash
```

### Windows

In PowerShell (5.1 or 7):

```powershell
irm https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.ps1 | iex
```

This installs `planter-language-server.exe` in `%LOCALAPPDATA%\Programs\planter-language-server` and
adds that directory to your user `PATH`. Open a new terminal, and restart your editor, to pick up
the new `PATH`.

To install a specific version, set `PLANTER_LSP_VERSION` first, or run the script as a script block
so it takes `-Version`:

```powershell
$env:PLANTER_LSP_VERSION = '0.4.0'; irm https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.ps1 | iex
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.ps1))) -Version 0.4.0
```

To install somewhere else, set `PLANTER_INSTALL_DIR` before running it. The script adds that
directory to your user `PATH` instead:

```powershell
$env:PLANTER_INSTALL_DIR = "$HOME\tools\planter"; irm https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.ps1 | iex
```

### Reading the script before you run it

Piping a download into a shell runs it unseen. To read it first, download it, read it, then run
the file:

```bash
curl -fsSL -o install.sh https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.sh
less install.sh
bash install.sh --version 0.4.0
```

```powershell
irm https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.ps1 -OutFile install.ps1
notepad install.ps1
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Version 0.4.0
```

The same scripts are attached to every Rust release, so you can also take them from a release
page, for example
`https://github.com/scmccart/Planter/releases/download/rust-v0.4.0/install.sh`. Either copy installs
the newest release unless you name a version.

The scripts install version 0.4.0 or later. Earlier releases carry the server under its former name,
`plant-language-server`; the script says where to find the one that installs it.

### Check the install

```bash
planter-language-server --version
```

This prints `planter-language-server` and the Rust release version it was built from.

### Other platforms

There is no macOS binary. On a platform without one, build the server from a clone of the
repository with a Rust toolchain:

```bash
cargo install --locked --path rust/crates/planter-language-server
```

### Uninstall

Delete the executable. On Windows, also remove its directory from your user `PATH`.

## Editor setup

Every editor needs the same three things:

- **Command:** `planter-language-server`, with no arguments. It talks over stdin and stdout.
- **Files:** the `.plant` extension.
- **Root:** any folder. Each file is checked on its own, so the server needs no project root.

If the editor can't find the command, use the full path the install script printed.

### VS Code

VS Code starts language servers only through an extension, and Planter does not ship one. Install
a generic LSP client extension from the marketplace, and configure it to run the command
`planter-language-server` for files matching `*.plant`. The exact setting names belong to the
extension you choose.

### Neovim

Neovim 0.11 and later configure a server with `vim.lsp.config`. In your `init.lua`:

```lua
vim.filetype.add({ extension = { plant = 'plant' } })

vim.lsp.config('plant', {
  cmd = { 'planter-language-server' },
  filetypes = { 'plant' },
  root_markers = { '.editorconfig', '.git' },
})
vim.lsp.enable('plant')
```

Format with `:lua vim.lsp.buf.format()`.

### Helix

In `~/.config/helix/languages.toml`:

```toml
[language-server.planter-language-server]
command = "planter-language-server"

[[language]]
name = "plant"
scope = "source.plant"
file-types = ["plant"]
roots = []
comment-token = "//"
indent = { tab-width = 4, unit = "    " }
language-servers = ["planter-language-server"]
```

Run `hx --health plant` to check that Helix finds the server. Format with `:format`.

### Other editors

Zed, Emacs (`eglot` or `lsp-mode`), Sublime Text (the LSP package), and other editors take the
same command and file extension in their own configuration format.

## What it does

- **Load errors.** Every error the loader would report shows up as an error, with the same kind
  (`unexpectedToken`, `nonGroundFact`, `unusedParameter`, …) as its code and at the same
  position. The loader stops at the first syntax error. The server also shows the first error in
  each later broken clause, so you can fix several at once.
- **Lints.** Warnings for likely mistakes, described below. They never change whether a file
  loads.
- **Outline.** Every fact, limit, operator, and goal, in file order. An operator's sections are
  its children.
- **Go to definition.** On a predicate, this jumps to the facts and `adds` terms that supply it.
  On a `?variable`, it jumps to the variable's first use in its limit, operator, or goal.
- **Find references.** On a predicate, this finds every use with the same name and arity:
  `mature(oak)` finds `mature/1` and never `mature/0`. On a variable, it finds every use inside
  the same limit, operator, or goal only.
- **Hover.** On an operator's name: its signature, cost, and sections. On the word `limit`: what
  the limit means, in a sentence. On a predicate: how many places supply, read, and drop it. On a
  variable: where it first occurs.
- **Completion.** Section keywords after an operator head (only the ones not written yet), `per`
  after a limit's count, the file's predicates in sections, limits, and goals, and the clause's
  variables after `?`. Completion keeps working while the file has errors.
- **Formatting.** Lays out each clause the way the Planter writer does, while keeping your clause
  order and every comment. See [Formatting](#formatting).

## Lints

The server reads a predicate by its name **and arity**: `mature/1` and `mature/0` are different
predicates. Each use of a predicate in a fact, an operator, or a goal does one of three things:

- **supplies** it: an initial fact, or a term in an `adds` section;
- **reads** it: a term in a `needs` section, or a goal condition;
- **drops** it: a term in a `drops` section.

A limit's pattern does none of these. The lints compare these roles across the whole file. They run only when the file has no syntax
error, and each one is a warning unless you configure it otherwise. Their IDs are stable: an ID
always means the same check, and a retired ID is never reused.

| ID | Means |
|---|---|
| `PLANT001` | A predicate is needed or queried, but no fact or operator supplies it. |
| `PLANT002` | An operator adds a predicate that nothing needs or queries. |
| `PLANT003` | An operator drops a predicate that is never true. |
| `PLANT004` | One predicate name is used with different numbers of arguments. |
| `PLANT005` | An initial fact's predicate is never needed or queried. |
| `PLANT006` | A limit counts a predicate that no fact or operator supplies. |

### `PLANT001`: unsupplied predicate

```text
mature(oak).
axeAvailable.

operator GetAxe
    needs axeAvailable
    adds hasAx.

operator ChopLog(?tree)
    needs mature(?tree), hasAxe
    adds log(?tree).

?- log(oak).
```

`hasAxe` in `ChopLog`'s `needs` is reported: the only supplier adds `hasAx`. This is usually a
typo, and the domain cannot plan through `ChopLog`. The same typo makes `hasAx` a `PLANT002`,
since nothing reads it. Fixing the spelling clears both.

### `PLANT002`: unread effect

```text
mature(oak).

operator ChopLog(?tree) cost 4
    needs mature(?tree)
    adds log(?tree), felled(?tree).

?- log(oak).
```

`felled(?tree)` is reported: no operator needs `felled/1` and no goal asks for it. That is fine
when your host reads it, for example a game engine that plays an animation. Exclude it in
`.editorconfig` (see below).

### `PLANT003`: pointless drop

```text
dry.

operator Swim
    needs dry
    drops wet.
```

`wet` is reported: no fact holds it and no operator adds it, so the drop can never remove
anything. You probably meant `drops dry`.

### `PLANT004`: arity mismatch

```text
mature(oak).
mature(elm).

operator ChopLog
    needs mature
    adds log.

?- log.
```

The `mature` in `needs` is reported, and the facts are not: `mature` is used most often with one
argument, so that arity is taken as the intended one. A tie goes to the arity used first. The
mistake shows up in other lints too: the `needs` term is a `PLANT001`, since nothing supplies
`mature/0`, and the two facts are `PLANT005`, since nothing reads `mature/1`. Writing
`needs mature(?tree)` (with a `?tree` parameter) clears all of them.

### `PLANT005`: unread fact

```text
raining.
axeAvailable.

operator GetAxe
    needs axeAvailable
    adds hasAxe.

?- hasAxe.
```

`raining` is reported: no operator needs it and no goal asks for it, so it cannot affect a plan.
That is fine for a world file the host keeps for its own use. Turn the lint off for those files.

### `PLANT006`: pointless limit

```text
onTable(cup).

limit 2 hoding(?item).

operator Take(?item)
    needs onTable(?item)
    adds holding(?item)
    drops onTable(?item).

?- holding(cup).
```

`hoding(?item)` is reported: no fact holds `hoding/1` and no operator adds it, so the limit never
does anything. The name is misspelled, and the limit you meant to state is missing. When a limit has
several patterns, each one that nothing supplies is reported.

## Configuring lints

Lints are configured in `.editorconfig`, in the same style .NET uses for its analyzers. The
server reads the `.editorconfig` files that apply to each `.plant` file, as any EditorConfig tool
does: the nearest file wins, and `root = true` stops the search upward. Load errors cannot be
configured.

Two keys are available for each lint ID:

| Key | Values |
|---|---|
| `plant_diagnostic.<ID>.severity` | `none` (off), `suggestion` (shown as information), `warning` (the default), `error` |
| `plant_diagnostic.<ID>.excluded_predicates` | a comma-separated list of `name/arity` entries, such as `felled/1, raining/0` |

An excluded predicate is exempt from that one lint. Use it for the predicates your host supplies
or reads at runtime, which the file alone can't see.

```ini
root = true

[*.plant]
# A precondition nothing supplies is a real bug here: make it an error.
plant_diagnostic.PLANT001.severity = error
# Except this fact, which the game asserts at runtime.
plant_diagnostic.PLANT001.excluded_predicates = daylight/0
# The game engine reads these effects.
plant_diagnostic.PLANT002.excluded_predicates = felled/1, doorOpened/1

[host/*.plant]
# World files list every fact the game knows about, used or not.
plant_diagnostic.PLANT005.severity = none
```

- The ID can be written in any case: `PLANT001` and `plant001` are the same key.
- An unrecognized severity leaves the lint at its default. A malformed exclusion entry, such as
  `felled` without an arity, is skipped, and the rest of the list still applies. The server logs
  both to your editor's language-server log instead of failing.
- Files that are not saved to disk, such as an untitled buffer, use the defaults.

### Changes apply without a restart

Save `.editorconfig`, and the diagnostics of every open `.plant` file update. This needs an
editor that lets the server watch files, which most do. In an editor that doesn't, the new
settings apply the next time you open or save a `.plant` file.

## Formatting

Formatting rewrites the whole file in the canonical layout the Planter writer uses, one clause at a
time:

- each operator's head on one line, then `needs`, `adds`, and `drops`, each on its own line,
  indented four spaces;
- list items separated by `, `;
- constants spelled as the writer spells them: `"oak"` becomes `oak`, and `4.50` becomes `4.5`.

Unlike writing a loaded document, formatting keeps your clauses in the order you wrote them and
keeps every comment next to the code it was next to. A run of blank lines between clauses becomes
one blank line. Sections written out of order are put in the order `needs`, `adds`, `drops`, and
their comments move with them.

Formatting never changes what the file means: the formatted file loads to the same document. A
file with a syntax error is not formatted; fix the error first.

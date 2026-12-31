---
name: planter-lsp
description: 'Invoke when installing, updating or checking planter-language-server, the Planter language server, on Linux or Windows; when setting up LSP support (diagnostics, load errors, lints, outline, go to definition, hover, completion, formatting) for .plant files in an editor or agent client; when configuring or silencing the PLANT001–PLANT006 lints with plant_diagnostic keys in .editorconfig; or when the plant language server fails to start, is not on PATH, or shows no diagnostics. Covers Planter 0.4.0. Skip for writing .plant clauses themselves (planter-language) and for calling Planter from host code (planter-embedding).'
---

# The Planter language server

`planter-language-server` checks `.plant` files as they are edited. It reports load errors and lint warnings, and gives an outline, go to definition, find references, hover, completion, and formatting. It speaks the Language Server Protocol over **stdio** and takes no arguments, so any LSP client can run it. There is no editor extension.

It is one executable, built from the Rust port and attached to each Rust release (`rust-v<version>`). It checks the file, not host code, so it serves every Planter user whatever their host language. This skill describes Planter **0.4.0**.

## Install

Prebuilt binaries exist for Linux (x86-64, ARM64) and Windows (x86-64). The install scripts download the binary for the machine, check it against the release's `SHA256SUMS`, and install it in a user directory. They need no root or administrator rights, and on any failure they install nothing. There is no macOS binary (see "Other platforms").

### Linux

```bash
curl -fsSL https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.sh | bash
```

This installs the newest stable Rust release as `~/.local/bin/planter-language-server`.

Pin a version with `--version` passed through `bash -s --`, or with `PLANTER_LSP_VERSION`. The flag wins when both are set:

```bash
curl -fsSL https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.sh | bash -s -- --version 0.4.0
curl -fsSL https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.sh | PLANTER_LSP_VERSION=0.4.0 bash
```

Choose the directory with `PLANTER_INSTALL_DIR`. Set it on `bash`, not on `curl`, or the script never sees it:

```bash
curl -fsSL https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.sh | PLANTER_INSTALL_DIR="$HOME/bin" bash
```

The Linux script never edits `PATH`. If the install directory is not on `PATH`, it prints a line to add. For the default directory, add this to `~/.bashrc` or `~/.profile`:

```bash
export PATH="$HOME/.local/bin:$PATH"
```

### Windows

In PowerShell 5.1 or 7:

```powershell
irm https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.ps1 | iex
```

This installs `planter-language-server.exe` in `%LOCALAPPDATA%\Programs\planter-language-server` and adds that directory to the user `PATH`. Open a new terminal, and restart the editor, to pick up the new `PATH`.

Pin a version with `PLANTER_LSP_VERSION`, or run the script as a script block so it takes `-Version`:

```powershell
$env:PLANTER_LSP_VERSION = '0.4.0'; irm https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.ps1 | iex
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.ps1))) -Version 0.4.0
```

Choose the directory with `PLANTER_INSTALL_DIR`. The script adds that directory to the user `PATH` instead:

```powershell
$env:PLANTER_INSTALL_DIR = "$HOME\tools\planter"; irm https://raw.githubusercontent.com/scmccart/Planter/main/rust/install/install.ps1 | iex
```

### Reading the script first

Piping a download into a shell runs it unseen. When the user wants to read it first, download, read, then run the file:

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

Each Rust release also carries both scripts, for example `https://github.com/scmccart/Planter/releases/download/rust-v0.4.0/install.sh`.

### Confirm the install

```bash
planter-language-server --version
```

It prints `planter-language-server 0.4.0` (the Rust release it was built from). If the command is not found, the install directory is not on `PATH`: fix `PATH`, or give the client the full path the script printed.

### Other platforms and uninstall

On a platform without a binary, such as macOS, build it from a clone of `https://github.com/scmccart/Planter` with a Rust toolchain, from the clone's root:

```bash
cargo install --locked --path rust/crates/planter-language-server
```

To uninstall, delete the executable. On Windows, also remove its directory from the user `PATH`.

## Wiring it into a client

Every client needs the same three things:

- **Command:** `planter-language-server`, no arguments, over stdin and stdout.
- **Files:** the `.plant` extension, language id `plant`.
- **Root:** any folder. Each file is checked on its own.

{{@if claude}}
### Claude Code

This plugin already declares the server for Claude Code in its `.lsp.json`: a server named `plant` that runs `planter-language-server` for the `.plant` extension, mapped to the language `plant`. Nothing else needs configuring. Claude Code then receives the server's diagnostics for `.plant` files after edits.

The command is the bare binary name, so the binary **must be on `PATH`** for the process that starts Claude Code. If it is missing, Claude Code reports the `plant` server as failing to start, and only `.plant` files are affected. Install it as above, confirm `planter-language-server --version` in the same shell, then **restart the Claude Code session** so it starts the server.
{{@else}}
### Antigravity

Antigravity has no built-in language-server declaration, and this plugin does not ship one for it. Use the server from an editor instead (see `references/editors.md`). To check a file from the agent itself, load it with a Planter loader; the `planter-language` skill lists the load errors.
{{@endif}}

### Editors

`references/editors.md` has the configuration for VS Code (through a generic LSP client extension), Neovim, Helix, and other stdio LSP clients.

## What it reports

- **Load errors**, as errors, with the loader's error kind as the code (`unexpectedToken`, `nonGroundFact`, `unusedParameter`, …) at the same position. Beyond the loader's first syntax error, it also shows the first error in each later broken clause. Load errors cannot be configured.
- **Lints**, as warnings by default. They run only when the file has no syntax error, and never change whether it loads. A predicate is its name **and** arity: `mature/1` and `mature/0` differ.

| ID | Means |
|---|---|
| `PLANT001` | A predicate is needed or queried, but no fact or operator supplies it. |
| `PLANT002` | An operator adds a predicate that nothing needs or queries. |
| `PLANT003` | An operator drops a predicate that is never true. |
| `PLANT004` | One predicate name is used with different numbers of arguments. |
| `PLANT005` | An initial fact's predicate is never needed or queried. |
| `PLANT006` | A limit counts a predicate that no fact or operator supplies (releases after 0.4.0). |

This file loads, but the server reports `hasAxe` in `ChopLog` as `PLANT001` (only `hasAx` is supplied) and `hasAx` as `PLANT002` (nothing reads it). Fixing the spelling clears both:

```plant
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

- **Formatting** rewrites the file in the Planter writer's canonical layout but keeps clause order and comments. A file with a syntax error is not formatted.

## Configuring lints in .editorconfig

`.editorconfig` is the only configuration channel: no in-file suppression comments and no LSP settings. The server reads the `.editorconfig` files that apply to each `.plant` file the usual way: the nearest wins, and `root = true` stops the search upward. Two keys exist per lint ID:

| Key | Values |
|---|---|
| `plant_diagnostic.<ID>.severity` | `none` (off), `suggestion` (shown as information), `warning` (default), `error` |
| `plant_diagnostic.<ID>.excluded_predicates` | comma-separated `name/arity` entries, such as `felled/1, raining/0` |

An excluded predicate is exempt from that one lint only. Use it for predicates the host supplies or reads at runtime, which the file alone can't see.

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

- To turn a lint off for one folder, add a section matching that folder's files (as `[host/*.plant]` above) with `severity = none`. A `.editorconfig` inside the folder, without `root = true`, works too.
- The ID is case-insensitive: `PLANT001` and `plant001` are the same key.
- An unknown severity leaves the default. A malformed exclusion entry, such as `felled` with no arity, is skipped and the rest still apply. Both are logged to the client's language-server log, never shown as diagnostics.
- Unsaved buffers use the defaults.
- Saving `.editorconfig` updates every open `.plant` file's diagnostics, in clients that let the server watch files. Otherwise the change applies on the next open or save.

## More depth

- Guide: https://github.com/scmccart/Planter/blob/main/docs/guide/language-server.md
- Design: https://github.com/scmccart/Planter/blob/main/docs/designs/language-server.md
- Releases: https://github.com/scmccart/Planter/releases

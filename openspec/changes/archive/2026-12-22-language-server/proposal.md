# Proposal

## Why

The PlanT language (`domain-language`) made domains into files, but writing one is still blind work. The loader reports only the first syntax error and says nothing about likely mistakes. A misspelled predicate in a `needs` section, an effect nothing reads, or a `drops` of a fact that is never true all load cleanly and quietly produce a domain that cannot plan. The `domain-language` design deliberately left these checks out of the loader, because each can be intentional, and handed them to this change, along with multi-error reporting and editor tooling. Now that the language has shipped and its strict-symbol rules have settled, that tooling can be built against a stable grammar.

## What Changes

- **A language server for `.plant` files**: a standalone executable that speaks the Language Server Protocol over stdio, so any LSP-capable editor (VS Code through a generic client, Neovim, Helix, Zed, and others) can use it. There is no editor extension. The repository documents how to configure common editors.
- **A public, Rust-only syntax API in `plant-language`** (`plant_language::syntax`), which the server is built on:
  - Tokens carry start and end positions, byte ranges, and the comments and whitespace around them.
  - The lexer always makes progress after an error.
  - The parser builds a lossless syntax tree that reproduces the source text exactly. Clauses are in source order, and every term, variable, and section has a span.
  - The parser recovers at each clause and keeps a partly parsed clause in the tree.
  - `load` is rebuilt on the tree, as parse → tree → values. What it returns does not change.
- **Diagnostics.** Load errors appear as errors, with the same kind and position the loader reports. They come from the same parser the loader uses, so the first syntax error agrees with the loader by construction. Later syntax errors are reported too, from the parser's per-clause recovery. Once a file loads, the semantic errors are reported together, as the loader reports them.
- **Lints as warnings, each with a stable ID**:
  - `PLANT001`: a predicate is needed or queried but nothing supplies it.
  - `PLANT002`: an operator adds a predicate nothing reads.
  - `PLANT003`: an operator drops a predicate that is never true.
  - `PLANT004`: one predicate name is used with different arities.
  - `PLANT005`: an initial fact's predicate is never read.

  Lints never change whether a file loads, and the loader's results are unchanged.
- **Configuration through `.editorconfig`**, in the style .NET uses for analyzers:
  - `plant_diagnostic.<ID>.severity = none | suggestion | warning | error` sets a lint's severity for the files a section matches.
  - `plant_diagnostic.<ID>.excluded_predicates = name/arity, …` exempts predicates the host supplies or reads, such as a fact asserted at runtime or an effect a game engine reads.
- **Navigation:**
  - Document outline: facts, operators, and goals.
  - Go to definition and find references for predicates (keyed by name and arity) and for `?variables` (scoped to their operator or goal).
  - Hover: an operator's signature and cost, a predicate's suppliers and consumers, a variable's binding site.
  - Completion: keywords, the file's predicates, and in-scope variables.
- **Formatting.** Whole-document formatting to the canonical layout, clause by clause. It keeps the author's clause order and every comment, never changes the loaded document, and leaves canonical writer output unchanged. A file with a syntax error is not formatted.
- **Distribution.** Prebuilt binaries for Linux (x86-64 and ARM64) and Windows (x86-64) are attached to each Rust GitHub Release, with SHA-256 checksums. Two install scripts fetch and verify them: a `curl … | bash` script for Linux and an `irm … | iex` PowerShell script for Windows. The server crate is not published to any registry and is not attached as a `.crate` file.
- **ADR-0012** records the language server as a Rust-only tool shipped as a binary, and explains why that asymmetry with the .NET and TypeScript ports is deliberate. It also records that `plant_language::syntax` is a Rust-only tooling API outside the shared language contract, which the other ports need not provide.

## Capabilities

### New Capabilities

- `language-server`: the editor-facing behavior of the PlanT language server: protocol and position handling, diagnostics and their agreement with the loader, the lint rules and their IDs, `.editorconfig` configuration, navigation, hover, completion, formatting, its place in the Rust crate graph, and its installation.

### Modified Capabilities

- `release-automation`: adds a requirement that a Rust release attach the language-server binaries, their checksums, and the install scripts. The existing requirement "Rust release distributes crates without a registry" is unchanged, and the server crate is excluded from crate packaging.
- `rust-implementation`: adds three requirements for the Rust language layer: a lossless syntax tree for tooling, per-clause recovery, and a loader built on that tree whose results do not change. No existing requirement changes.

## Impact

- **Rust (`rust/`):**
  - A new workspace member, `crates/plant-language-server`. It is a binary crate above `plant-language`, marked `publish = false`, and nothing depends on it.
  - It brings the workspace's first third-party runtime dependencies: an LSP protocol library and an `.editorconfig` resolver. They belong to the server binary only. The layering test checks that no library crate gains them and that nothing depends on the server.
  - `plant-language`'s lexer and parser are reworked into the public `syntax` module, and `load` moves onto the tree. What the loader and the writer produce stays the same, and the conformance suite passes without edits. The crate still adds no third-party runtime dependency, so `domain-language`'s layering requirement still holds. Its public API grows, which is covered by the `feat` release.
- **Release (`.github/workflows/release.yml`, `tools/release/`):**
  - The Rust release job builds the server for three targets, attaches the binaries, `SHA256SUMS`, and the install scripts, and excludes the server from `cargo package`.
  - The release tool adds the new crate to its lockfile crate list, and `plant-language` to its exact-version sibling list.
- **CI (`rust-validation.yml`):** the existing Rust gates cover the new crate automatically. A Windows build job is added so the Windows binary is proven to build before a release needs it.
- **Docs:**
  - `docs/designs/language-server.md`: the authoritative design (lints, configuration keys, recovery, formatting rules).
  - ADR-0012.
  - A guide page for installation and editor setup.
  - A pointer from `docs/designs/language.md`.
- **Install scripts:** `rust/install/install.sh` and `rust/install/install.ps1`. They live in the Rust folder, per the repository layout, and are attached to each Rust release.
- **Release level:** a `feat`, so per ADR-0007 every language releases at the next shared minor.
- **ADRs:** relies on ADR-0004 (one repository, per-language folders; a language-only tool stays in its folder), ADR-0007 (shared minor versions), and ADR-0011 (the language is a shared contract the server must agree with, never redefine). Adds ADR-0012 and supersedes none.

## Out of Scope

- An editor extension (VS Code, JetBrains, or other), or any new root-level folder.
- A language server in the .NET or TypeScript ports.
- Publishing to crates.io, any package manager, or macOS binaries.
- Changes to what the loader and the writer produce, to the grammar, to the error kinds, or to the conformance suite.
- A syntax API in the .NET or TypeScript ports.
- Planning from the editor (running a goal, showing a plan), code actions and quick fixes, rename, semantic tokens, and multi-file workspaces. The language is file-scoped, so every feature works on one document at a time.
- In-file suppression comments. Configuration lives in `.editorconfig` only.

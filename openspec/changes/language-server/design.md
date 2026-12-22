# Design

## Context

See proposal.md (Why). These are the facts about the current code that shape the approach:

- `plant-language` exposes only `load`, `write`, `Document`, and the error types. Its lexer and parser are `pub(crate)`, and they need more than visibility changes to serve an editor:
  - **Lexer (`lexer.rs`):** a `Token` holds only its kind and start `position`, with no end or byte range. `skip_whitespace_and_comments` discards comments. `next_token` returns `Err` on a lexical error, and some error paths return before consuming the bad character, so resuming would loop. Token values are already decoded (escapes removed, numbers parsed).
  - **Parser (`parser.rs`):** a fail-fast recursive descent in which every rule returns `Result<_, LoadError>` through `?`. It builds planner values directly (`GroundFact`, `OperatorSchema`, `Goal`) into a `ParsedText` of three separate lists, `facts`, `operators` and `goals`, so the order of clauses across kinds is lost. Only an operator's name position and a goal's position survive. Argument positions are dropped in `term()`, and section keywords, section order, and variable occurrences are never recorded.
  - **Error order:** the reported error is the **first in parse order**, which is not always the earliest position. A fact's arguments are checked for groundness only after its period is read, so in `p(?x) q.` the error is `unexpectedToken` at `q`, not `nonGroundFact` at `?x`. The conformance suite pins these orders.
  - The crate's tests include a layering check, which reads the lower crates' manifests and asserts that `plant-language` has no third-party runtime dependency.
- Load errors carry a kind and a 1-based line and column, with columns counted in Unicode code points. A schema-registration error sits at its operator's name. The syntax phase stops at the first error, and the semantic phase collects every error (`docs/designs/language.md`, Loading).
- The canonical writer regroups and sorts. It writes facts first, in canonical condition order, then operators in schema-set order, then goals. So a formatter cannot just write the loaded document: it would drop comments and reorder the author's clauses.
- The Rust release job (`.github/workflows/release.yml`, `release-rust`) runs the gates on Linux, then runs `cargo package --workspace`. It checks that each of the four library crates was packaged at the release version, and attaches the `.crate` files to a release tagged `rust-v<version>`. A manual dispatch re-uploads the assets of an existing release. `rust-validation.yml` runs the same gates on Linux only.
- The release tool lists the workspace crates (`RUST_CRATES`), whose `Cargo.lock` versions it bumps, and the siblings that need an exact version requirement (`RUST_SIBLINGS`). Today neither list names a crate that depends on `plant-language`.
- The toolchain is pinned to 1.99.1 in `rust/rust-toolchain.toml`, and the workspace's `rust-version` is 1.85.

## Goals / Non-Goals

**Goals:**

- One parser. The loader and the server read a document through the same `plant_language::syntax` parser, so every syntax error the server reports agrees with the loader by construction.
- The loader's results are unchanged: every conformance case and every existing load and write test passes without edits.
- Analysis is pure, as everywhere else in PlanT: text and configuration in, diagnostics, symbols, locations, and edits out. Only the protocol loop and `.editorconfig` reading do IO.
- Responses stay interactive on realistic files (hundreds of clauses), without incremental parsing.

**Non-Goals:**

- A syntax API in the .NET or TypeScript ports, or any change to `docs/designs/language.md`'s contract.
- Incremental re-parsing, cross-file analysis, or background indexing.
- Async I/O. The server handles one document change at a time.

## Decisions

### 1. One binary crate above the language layer, with a functional core inside

The new crate is `rust/crates/plant-language-server`. It builds one binary of the same name and is marked `publish = false`. It depends on `plant-language` (the syntax tree and the loader's verdict), on `plant-planner` and `plant-unification` (the document's values, for hover), on the LSP protocol library, and on the `.editorconfig` resolver. It has no parser of its own. Its modules:

- `analysis`: pure. Diagnostics, lints, symbols, navigation, hover, and completion, all computed from a `plant_language::syntax` tree, the loader's result, and a `LintConfig`.
- `format`: pure. The formatter (decision 6).
- `config`: maps `.editorconfig` properties to a `LintConfig`. Parsing a property value is pure; finding and reading the files is the shell's job.
- `position`: a per-document line index that converts between code-point columns and the negotiated encoding (decision 4).
- `server`: the imperative shell. It runs the protocol loop, holds the open-document store and the configuration cache, and talks to the client.

The existing layering test gains two checks: no library crate's manifest names the server, and no library crate names a dependency outside the PlanT crates. So the server is the only crate with third-party runtime dependencies.

- *Alternative: put the server inside `plant-language` behind a feature flag.* Rejected. It would bring third-party dependencies into a published crate, which `domain-language`'s layering requirement forbids, and it would mix an IO shell into a pure layer.

### 2. One parser: `plant-language` gains a lossless, recovering syntax layer, and `load` is built on it

`plant-language` gains a public `syntax` module. Loading becomes **parse → tree → values**, and the server reads the same tree. The pieces:

- **Lexer.**
  - A token records its start and end `Position` and its byte range.
  - The comments and whitespace before a token are kept as its leading trivia, and the text after the last token as the tree's trailing trivia.
  - A lexical error becomes an error token that covers at least one code point. The lexer then continues, so it always makes progress.
  - Lexing stays on demand, driven by the parser. The rule that a lexical error later in the text can never preempt an earlier syntax error still holds.
- **Tree.** A `SyntaxTree` holds its `clauses` in source order. Each clause is a `Fact`, an `Operator` (name, optional parameter list, then its sections in **source** order, each with its keyword token and terms), a `Goal` (optional name, `?-`, conditions), or an `Unparsed` run of tokens for a clause the parser could not even classify. Every node has a span; every term has its functor, its arguments, and each argument's span; every variable occurrence has its span. A clause carries at most one `LoadError`: the first syntax error in it. A partly parsed clause keeps the nodes read before its error. Concatenating every token's trivia and text reproduces the input exactly.
- **Parser.**
  - The grammar rules keep their current order of checks, token by token: the same reads, the same peeks, and the same point at which each check fires. The only difference is that they build nodes and record an error on the clause instead of returning planner values.
  - So each clause's error is exactly the one today's parser would report for that clause, including the parse-order cases described in Context.
  - On an error, the parser keeps the partial clause, skips to the token after the next `Period` token (a period inside a quoted string is never a token), and starts the next clause.
- **Lowering.** A tree with no syntax error lowers to today's `ParsedText`, with the same `GroundFact`, `OperatorSchema` and `Goal` values and the same name and goal positions, which the semantic phase then consumes unchanged. Constructor errors, which today's parser maps to `unexpectedToken`, can only come from a clause whose syntax was valid. They are raised during tree building, in the same order as today, so lowering itself cannot fail.
- **Load.** `load(text)` parses into a tree. If any clause records an error, it returns `LoadErrors::syntax` with the **first** clause error. Otherwise it lowers the tree and runs the semantic phase as now.
- **API status.** `plant_language::syntax` is documented as a **Rust-only tooling API, outside the shared language contract** (ADR-0012). Its shape follows the crate's semver like any public API, but no other port has to provide it, and `docs/designs/language.md` doesn't describe it. It adds no dependency.

Agreement between the server and the loader is by construction: both read the same tree. Tests guard the refactor itself:

- the whole conformance suite and every existing load, write and property test, all unchanged;
- a lossless round-trip test (the tree's text equals the input) over every fixture source and over proptest-generated text;
- a no-panic, always-terminates property over arbitrary text;
- per-clause recovery fixtures;
- a test that, for texts with several broken clauses, `load`'s error equals the tree's first error.

- *Alternative: a separate tolerant parser inside the server (this change's first plan).* Rejected. The grammar would be implemented twice in Rust, drift between the two would be a permanent risk, and it would need its own agreement test and mutation corpus to stay in step. The one-time refactor is cheaper than maintaining two parsers forever.
- *Alternative: make only the current lexer and parser `pub`.* Rejected. They keep no spans or comments, cannot recover, and produce values rather than syntax, so visibility alone gives a server nothing it can use.
- *Alternative: report only the loader's first error.* Rejected. Recovery is the main reason to have a language server at all; `domain-language`'s design names multi-error reporting as this change's job.

### 3. The protocol library is `lsp-server` with `lsp-types`

This is the synchronous stdio transport rust-analyzer uses, a crossbeam-channel message loop with no async runtime, together with the protocol's type definitions. Documents are file-scoped and small, so analysis runs on the message thread, and a document is re-analyzed in full on every change. Text sync is full-document.

- *Alternative: `tower-lsp` or its community fork.* Rejected. It needs an async runtime (`tokio`) and `async-trait` handlers, which add weight and indirection and buy nothing for single-file analysis.
- Confirmed on crates.io (task 2.1, 2026-12-21): `lsp-server` 0.10.0 (MIT OR Apache-2.0) and `lsp-types` 0.97.0 (MIT). A scratch build with both on the pinned 1.99.1 toolchain succeeds. If the current `lsp-server` cannot build on the pinned 1.99.1 toolchain, the fallback is a hand-written JSON-RPC framing over `serde_json`, which the workspace already depends on. The protocol layer is small enough for that.

### 4. Positions use UTF-32 when the client offers it

The server picks `utf-32` from the client's `general.positionEncodings` when present, and `utf-16` otherwise, since UTF-16 is the protocol's mandatory default. Internally everything is in the language's code-point columns. `position` converts only at the protocol boundary, per line, so a conversion never crosses a line. A carriage return counts as one ordinary character, exactly as in the loader.

### 5. Lints are defined by predicate roles

A predicate is a functor together with its arity. Each occurrence is classified by where it appears:

- **supplied**: an initial fact, or an `adds` term;
- **read**: a `needs` term, or a goal condition;
- **dropped**: a `drops` term.

| ID | Name | Reported at | When |
|---|---|---|---|
| `PLANT001` | unsupplied predicate | each read occurrence | never supplied |
| `PLANT002` | unread effect | each `adds` occurrence | never read |
| `PLANT003` | pointless drop | each `drops` occurrence | never supplied |
| `PLANT004` | arity mismatch | each occurrence of a minority arity | functor used with two or more arities; majority arity wins, ties go to the first-seen arity |
| `PLANT005` | unread fact | each initial fact | never read |

Lints run whenever the document has no syntax error, including when it has semantic errors, because their structure is still sound. A lint's range covers the term, from its functor to its closing parenthesis. The IDs and these definitions go into `docs/designs/language-server.md` as stable, documented contract: a lint is never renumbered, and a retired ID is never reused.

### 6. Formatting is clause-local canonical layout over the lossless tree

The formatter walks the `plant_language::syntax` tree, not the loaded document. Each clause is emitted as the canonical writer emits a clause of its kind:

- head and sections in the order `needs`, `adds`, `drops`, each on its own line indented four spaces;
- lists separated by `, `;
- constants re-spelled as the writer spells them (`"oak"` becomes `oak`, `4.50` becomes `4.5`), so a spelling may change but a value never does.

Comment and blank-line rules:

- A comment on its own line keeps its own line, at the indentation of the next token's line: column 1 between clauses, four spaces inside an operator.
- A comment that follows a token on the same line stays at the end of that output line, after one space. The next token then starts a new line, at the section indentation for a section keyword or eight spaces for a list continuation.
- Blank lines between clauses are kept, with any run collapsed to one. Leading and trailing blank lines are removed. The text uses line feeds only and ends with exactly one.

The section order is the one exception. Sections are emitted in canonical order (`needs`, `adds`, `drops`) even when the author wrote them in another order, which is legal. That reorders nothing the loader distinguishes. A comment attached to a section moves with it.

Since the writer emits clauses in this same layout and separates groups and operators with exactly one blank line, writer output is a fixed point of the formatter. Property tests (proptest, already a workspace dev-dependency) check three invariants on generated and fixture-derived texts: meaning is preserved, formatting is idempotent, and writer output comes back unchanged.

- *Alternative: format by `write(load(text))`.* Rejected. It drops comments and regroups clauses, which is acceptable for a serializer but not for a formatter.

### 7. Configuration comes from `.editorconfig`, resolved per document path

The keys are `plant_diagnostic.<ID>.severity` and `plant_diagnostic.<ID>.excluded_predicates`. The `plant_diagnostic` prefix, the `<ID>`, and the `severity` values mirror .NET's `dotnet_diagnostic.<ID>.severity`, so the style is familiar. The `.NET` value `silent` is not offered, because LSP has no matching severity. `suggestion` maps to LSP Information.

Resolution follows the EditorConfig specification: nearest file wins, `root = true` stops the search, and sections are glob-matched against the document path. Only `file:` URIs resolve. Other schemes, such as untitled buffers, get the defaults. The resolver is the `ec4rs` crate, an EditorConfig core implementation. Confirmed in task 2.1: `ec4rs` 1.2.0 (Apache-2.0, MSRV 1.56), its newest stable release (2.0 is still a release candidate), builds on the pinned toolchain. EditorConfig keys are case-insensitive and `ec4rs` lowercases them, so the server looks up `plant_diagnostic.plant001.severity`, and an author may write the ID in either case. If it doesn't hold up, the fallback is an in-crate resolver tested against the EditorConfig core test suite's glob cases.

Configuration is cached per document. When the client supports dynamic registration, the server registers a watcher for `**/.editorconfig`, and a change event re-resolves every open document and republishes its diagnostics. Otherwise the server re-resolves on `didOpen` and on `didSave` of any document. A malformed value is ignored and logged through `window/logMessage`.

### 8. Navigation, hover and completion work on the lossless tree

- **Symbols**: one per clause. Facts are `SymbolKind::Constant`, operators `Function`, and goals `Event`. An operator's sections are its children.
- **Definition**:
  - for a predicate, its supplying occurrences;
  - for a variable, its first occurrence in the clause (an operator's parameter list counts first, when it lists the variable).
- **References**: same predicate key, or same variable name within the clause.
- **Hover**: rendered as Markdown. Operator data comes from the loaded schema when the document loads, and from the tree otherwise, so hover still works on a document with semantic errors.
- **Completion** is decided by the token before the cursor:
  - at a clause start: `operator`, `?-`, and the known predicates;
  - after an operator head: `cost`, `needs`, `adds`, and `drops` not yet used;
  - inside a section or goal: the known predicates;
  - after `?`: the clause's variables.

  Completion works on documents with syntax errors, because it uses the recovered tree.

### 9. Binaries are built per target in the release workflow, installed by scripts

The targets:

- `x86_64-unknown-linux-musl` on `ubuntu-latest`;
- `aarch64-unknown-linux-musl` on `ubuntu-24.04-arm`;
- `x86_64-pc-windows-msvc` on `windows-latest`.

musl gives static Linux binaries that run on any distribution. A matrix job `build-language-server` depends on `detect`, runs only when Rust is releasing, and uploads one workflow artifact per target. Asset names are `plant-language-server-<target>`, with `.exe` on Windows, so install scripts can build the URL from the version and the target.

`release-rust` gains `needs: build-language-server`. It downloads the binaries and writes `SHA256SUMS`, then creates the release with the crate files, the binaries, `SHA256SUMS`, `install.sh`, and `install.ps1`. Because of the `needs`, a failed target build creates no tag. The manual re-upload path uploads the same set with `--clobber`. `cargo package` gets `--exclude plant-language-server`, both here and in `rust-validation.yml`.

The install scripts live in `rust/install/`:

- **`install.sh`** (bash, Linux): maps `uname -m` to a target, chooses the release (`PLANT_LSP_VERSION` or `--version`, otherwise the newest `rust-v*` release from the GitHub releases API), downloads the binary and `SHA256SUMS`, verifies them with `sha256sum`, and installs to `${PLANT_INSTALL_DIR:-$HOME/.local/bin}`. It prints a PATH hint when that directory isn't on `PATH`.
- **`install.ps1`** (PowerShell 5.1 and 7): maps `$env:PROCESSOR_ARCHITECTURE`, verifies with `Get-FileHash`, installs to `$env:LOCALAPPDATA\Programs\plant-language-server`, and adds that directory to the user `PATH`.

Both honour `PLANT_LSP_BASE_URL`, a download-base override used only by their tests, and never need administrator rights. They're fetched from the release assets, or from `main` through `raw.githubusercontent.com`. Both work, because each script resolves the version itself.

- *Alternative: one script per OS, attached only to releases.* Rejected. A user couldn't find "the latest installer" without knowing the newest Rust version.

### 10. ADR-0012 records the asymmetry

The ADR states four things:

- The language server is a Rust-only tool.
- It reads the shared language contract but never extends it. Its lints and configuration are tooling contract, documented in `docs/designs/language-server.md`, not in `language.md`.
- `plant_language::syntax` is a Rust-only tooling API outside the shared language contract. The other ports need not provide one, and the conformance suite does not test it.
- The server ships as binaries, outside ADR-0007's registry scope.

The .NET and TypeScript ports are not expected to follow.

## Risks / Trade-offs

- [Rebuilding the parser breaks loader conformance, for example by moving an error that today's parse order produces] → The grammar rules keep their order of checks token by token (decision 2). The full conformance suite, the existing load, write, and property tests, and a `load`-equals-first-tree-error test all run unchanged. The refactor lands as its own task group, green before any server code depends on it.
- [`plant-language`'s public API grows] → The `syntax` module is documented as Rust-only tooling (ADR-0012). It ships in a `feat` release and adds no dependency.
- [Formatter bugs change meaning] → The meaning-preservation property is asserted on every fixture and on generated texts. Formatting is also refused on any document with a syntax error.
- [Third-party dependencies enter a dependency-free workspace] → They're confined to one unpublished binary crate, by a machine check. Versions are pinned in `Cargo.lock`, and the pinned-toolchain build proves MSRV on every CI run.
- [Release grows from one job to four, and adds an ARM runner] → Builds run in parallel, and `release-rust` waits on all of them, so a partial release is impossible. If the ARM runner is unavailable, that target can be dropped by editing the matrix, and the scripts report it as unsupported.
- [`curl | bash` is a trust exercise] → The scripts verify SHA-256 against the release's own `SHA256SUMS`, use HTTPS only, and install nothing on any failure. The docs show how to download and read the script before running it.
- [Windows builds break unnoticed between releases] → `rust-validation.yml` gains a Windows build-only job for the server crate.

## Migration Plan

This change is purely additive. No existing file format, API, or release asset changes. The first Rust release after it merges is the first to carry the binaries. Rolling back means reverting the merge: the next release then ships without the binaries, and earlier releases keep theirs.

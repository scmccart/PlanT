# Planter Language Server Design

**Document Type**: Design (Authoritative)  
**Last Updated**: 2026-12-29  
**Decision Record**: [ADR-0012](../adr/0012-language-server-is-a-rust-only-tool-shipped-as-binaries.md)

## Overview

The Planter language server gives editors support for `.plant` files: load errors and lint
warnings, an outline, navigation, hover, completion, and formatting. It is one executable,
`planter-language-server`, that speaks the Language Server Protocol (LSP) over standard input and
output. Any LSP-capable editor can start it. There is no editor extension.

The server is a **Rust-only tool** ([ADR-0012](../adr/0012-language-server-is-a-rust-only-tool-shipped-as-binaries.md)).
It lives in `rust/crates/planter-language-server` and ships as prebuilt binaries attached to each
Rust release. The .NET and TypeScript ports have no server and are not expected to add one.

The server reads the Planter language exactly as [language.md](language.md) defines it, and never
extends it. The language's grammar, error kinds, positions, and canonical layout belong to
`language.md` and its conformance cases. What this document defines is tooling contract: the
lints and their IDs, the `.editorconfig` keys, how diagnostics relate to load errors, and the
formatter's rules. Nothing here changes what a file means or whether it loads.

Every feature works on **one document at a time**. The language has no includes, so no feature
reads or depends on another file.

## Architecture

### Place in the crate graph

`planter-language-server` is a binary crate above `planter-language`, marked `publish = false`. It
depends on `planter-language` (the syntax tree and the loader), on `planter-planner` and
`planter-unification` (the loaded values), on `lsp-server` and `lsp-types` (the
protocol), and on `ec4rs` (the `.editorconfig` resolver). It has no parser of its own.

Nothing depends on the server. It is the only crate in the workspace with third-party runtime
dependencies. The Rust layering test checks both: it fails when a library crate's manifest names
the server, or names any runtime dependency outside the Planter crates.

### Functional core, imperative shell

Analysis is pure: text and configuration in, diagnostics, symbols, locations, and edits out. Only
the protocol loop and the reading of `.editorconfig` files do IO.

| Module | Kind | Job |
|---|---|---|
| `analysis` | pure | Diagnostics, lints, symbols, navigation, hover, and completion, computed from a syntax tree, the loader's result, and a `LintConfig` |
| `format` | pure | The formatter |
| `config` | pure | Maps `.editorconfig` property values to a `LintConfig` |
| `position` | pure | A per-document line index that converts columns between encodings |
| `server` | shell | The protocol loop, the open-document store, the configuration cache, and finding and reading `.editorconfig` files |

The protocol runs on `lsp-server`, a synchronous stdio transport with no async runtime. Text
sync is full-document. A document is re-analyzed in full on every change, on the message thread.
Files are small and file-scoped, so this stays interactive on realistic files (hundreds of
clauses) without incremental parsing.

## The Syntax Layer

The server and the loader read a document through **the same parser**: the public
`planter_language::syntax` module. So every syntax error the server reports agrees with the loader
by construction, not by a test that compares two parsers.

`planter_language::syntax` is a **Rust-only tooling API, outside the shared language contract**
(ADR-0012). Its shape follows the crate's semver like any public API. No other port has to
provide it, `language.md` does not describe it, and the conformance suite does not test it.

### Lossless tree

`syntax::parse(text)` turns any text into a `SyntaxTree`. It never fails and never panics.

- **Tokens.** Each token keeps its source text, its span (start and end position, and byte
  range), and the whitespace and comments before it as leading trivia. The text after the last
  token is the tree's trailing trivia. Concatenating every token's trivia and text reproduces the
  input byte for byte, including comments and line endings.
- **Clauses in source order.** A clause is a fact, a limit, an operator, a goal, or an unparsed run
  of tokens for a clause the parser could not classify. A limit holds its count, its key variables,
  and its patterns. An operator holds its name, its optional
  parameter list, and its sections in source order, each with its keyword token and terms. A `needs`
  section and a goal hold their comparisons in a list beside their terms, as the loaded values do.
  The spans tell in which order the two were written.
- **Spans everywhere.** Every node has a span. Every term has its functor, its arguments, and
  each argument's span. A sum and a comparison have each operand's span, and a comparison that of
  its sign. Every variable occurrence has its span.
- **The parser tells the lexer what an operand is.** Whether a `-` is a sign or begins a number
  depends on whether the token before it is an operand
  ([language.md, How each token begins](language.md#how-each-token-begins)), and only the parser
  knows that. After an error no token is an operand until the next clause.
- **Lexical errors are tokens.** A lexical error becomes an error token that covers at least one
  code point, and lexing continues, so it always reaches the end of the text.

### Recovery

A clause records at most one error: its first syntax error.

1. The grammar rules make the same checks, in the same order, as the loader's syntax phase
   ([language.md, Loading](language.md#the-syntax-phase-stops-at-the-first-error)). So a clause's
   error is exactly the one the loader would report for that clause, including the parse-order
   cases. For example, in `p(?x) q.` the error is `unexpectedToken` at `q`, not
   `nonGroundFact` at `?x`.
2. The partly parsed clause stays in the tree with the nodes read before its error.
3. Parsing resumes at the token after the next period. A period inside a quoted string is never a
   token, so it is never a resume point.

Example: `mature(?x).`, then `tree(oak).`, then `operator 3.` gives three clauses. The first
records `nonGroundFact` at `?x`, the second records nothing, and the third records
`unexpectedToken` at `3`.

### Loading on the tree

`load(text)` parses into a tree. If any clause records an error, loading fails with the **first**
clause error, and that error alone. This matches `language.md`'s rule that the syntax phase stops
at the first error: the recovery exists for tooling and never reaches a load result. Otherwise
the tree is lowered to facts, limits, operator schemas, and goals, and the semantic phase runs unchanged.
Every load and write result is the same as before the tree existed.

## Positions

The language counts columns in Unicode code points ([language.md, Characters and
positions](language.md#characters-and-positions)). LSP counts them in a negotiated encoding.

- The server chooses `utf-32` when the client lists it in `general.positionEncodings`, and
  `utf-16` otherwise, because UTF-16 is the protocol's mandatory default.
- Inside the server everything is in code-point columns. The `position` module converts only at
  the protocol boundary, one line at a time, so a conversion never crosses a line.
- A carriage return is an ordinary character, as in the loader.
- A position past the end of a line clamps to the end of that line.
- A leading byte order mark takes no column in Planter but is part of the client's text, so when
  the client keeps it, line-1 columns are one code unit further right on the protocol side.

So a position always denotes the same character on both sides. In `"🌲" x`, under UTF-16, the
tree counts as two code units before `x`, and under UTF-32 as one. Both point at `x`.

## Diagnostics

The server publishes diagnostics on `didOpen` and `didChange`.

| Diagnostic | Severity | Code | When |
|---|---|---|---|
| Syntax error | Error | the load error kind, such as `unexpectedToken` | Each clause's recorded error, in source order |
| Semantic error | Error | the load error kind, such as `unusedParameter` | The document has no syntax error. These are exactly the loader's semantic errors, reported together |
| Lint finding | Warning by default; configurable | the lint ID, such as `PLANT001` | The document has no syntax error |

- **Agreement with the loader.** When a document has a syntax error, the earliest error
  diagnostic is exactly the error the loader returns, with the same kind and start position.
  Later syntax errors come from per-clause recovery and never change the first. When there is no
  syntax error, the semantic errors are exactly the loader's.
- **Load errors are not configurable.** Only lint findings respond to `.editorconfig`.
- **Lints never change whether a file loads.** They run on a document with no syntax error,
  including one with semantic errors, because its structure is still sound. A document with a
  syntax error shows only error diagnostics.

## Lints

### Predicate roles

A **predicate** is a functor together with its arity: `mature/1` and `mature/0` are two
different predicates. Every term occurrence in a document has one role, decided by where it
appears:

| Role | Occurrences |
|---|---|
| **supplied** | an initial fact; a term in an `adds` section |
| **read** | a term in a `needs` section; a goal condition |
| **dropped** | a term in a `drops` section |
| **limited** | a pattern of a limit |

A limited occurrence neither supplies nor reads its predicate: a limit says what cannot be true
together, and nothing in a plan depends on the limit itself. A comparison has no predicate and no
role, and a sum counts as one argument.

### The lint table

| ID | Name | Reported at | When |
|---|---|---|---|
| `PLANT001` | unsupplied predicate | each read occurrence | the predicate is never supplied |
| `PLANT002` | unread effect | each `adds` occurrence | the predicate is never read |
| `PLANT003` | pointless drop | each `drops` occurrence | the predicate is never supplied |
| `PLANT004` | arity mismatch | each occurrence of a minority arity | the functor is used with two or more arities |
| `PLANT005` | unread fact | each initial fact | the predicate is never read |
| `PLANT006` | pointless limit | each limited occurrence | the predicate is never supplied |

- **`PLANT004`'s majority.** For each functor used with more than one arity, the arity with the
  most occurrences in the document is the majority. A tie goes to the arity that occurs first.
  Every occurrence with another arity is reported, in any role.
- **Range.** A finding's range covers the term, from its functor to its closing parenthesis, or
  the functor alone for a term with no arguments.
- **Lints are independent.** One occurrence can carry several findings. If `mature(oak)` and
  `mature(elm)` are facts and an operator needs `mature`, that `mature` gets `PLANT004` and also
  `PLANT001`, because `mature/0` is never supplied.
- **Default severity** is warning for every lint.

### Stability

The IDs are stable contract. A lint is never renumbered, and a retired ID is never reused. A new
lint takes the next unused number, and its definition is added to this table in the change that
introduces it.

### Why these are lints, not load errors

Each finding can be intentional. A host may assert a fact at runtime that no operator adds, or
read an effect that no operator needs (a game engine reacting to `felled(?tree)`).
[language.md](language.md#overview) has no predicate declarations: a predicate used once,
anywhere, is legal. The lints point at likely mistakes without making any file fail to load, and
`.editorconfig` lets a project tell the server which predicates its host supplies or reads.

## Configuration

Lints are configured through `.editorconfig`, in the style .NET uses for analyzers
(`dotnet_diagnostic.<ID>.severity`). There is no other configuration channel: no in-file
suppression comments and no LSP settings.

### Keys

| Key | Value | Meaning |
|---|---|---|
| `plant_diagnostic.<ID>.severity` | `none`, `suggestion`, `warning`, or `error` | The lint's severity for the files the section matches |
| `plant_diagnostic.<ID>.excluded_predicates` | a comma-separated list of `name/arity` entries | The lint is not reported for any listed predicate |

- **Severity mapping.** `none` suppresses the lint. `suggestion` is reported as LSP Information,
  `warning` as Warning, and `error` as Error. .NET's `silent` is not offered, because LSP has no
  matching severity.
- **Exclusions.** An entry is a functor, a `/`, and a non-negative decimal arity, such as
  `felled/1` or `raining/0`. Whitespace around an entry is ignored. A listed predicate is exempt
  from that lint only; the other lints still apply to it. For `PLANT004`, an entry exempts the
  occurrences with that name and arity.
- **Case.** EditorConfig keys are case-insensitive, so `PLANT001` and `plant001` are the same
  key.
- **Bad values.** An unrecognized severity leaves the default. A malformed exclusion entry (such
  as `felled` or `felled/x`) is skipped, and the other entries still apply. Either is logged
  through `window/logMessage`, never reported as a diagnostic.

Example:

```ini
root = true

[*.plant]
# Every domain: a misspelled precondition is an error.
plant_diagnostic.PLANT001.severity = error
# The game engine reads these effects, and asserts this fact at runtime.
plant_diagnostic.PLANT002.excluded_predicates = felled/1, playerNotified/0
plant_diagnostic.PLANT001.excluded_predicates = daylight/0

[host/*.plant]
# World files list every fact the host knows, used or not.
plant_diagnostic.PLANT005.severity = none
```

### Resolution

Configuration is resolved per document path, following the EditorConfig specification, through
the `ec4rs` crate:

- the nearest `.editorconfig` wins, and later sections in a file override earlier ones;
- `root = true` stops the search upward;
- section globs are matched against the document's path;
- only `file:` URIs resolve. Any other scheme, such as an untitled buffer, gets the defaults.

### Changes take effect without a restart

The resolved configuration is cached per document.

- When the client supports dynamic registration of file watchers, the server watches
  `**/.editorconfig`. A change re-resolves every open document and republishes its diagnostics.
- Otherwise, or when the client rejects the registration, the server re-resolves configuration
  on `didOpen` and on `didSave` of any document,
  so an `.editorconfig` edit takes effect the next time a `.plant` document is opened or saved.

## Navigation, Hover, and Completion

All of these work on the syntax tree, so they keep working on a document with errors.

- **Outline.** One document symbol per clause, spanning the clause, in source order. Facts are
  `Constant`, limits `Number`, operators `Function`, and goals `Event`. A limit is named by its
  text, such as `limit 1 at(?place)`. A goal is named after its name, or shown as anonymous. An
  operator's sections are its children.
- **Definition.**
  - For a predicate occurrence: every place that supplies the predicate (initial facts and
    `adds` occurrences).
  - For a `?variable`: its first occurrence in the enclosing limit, operator, or goal. An
    operator's parameter list, or a limit's key, counts first when it lists the variable.
- **References.**
  - For a predicate: every occurrence with the same name and arity, in any role.
  - For a variable: every occurrence of that name in the enclosing clause only. Variables are
    scoped to their limit, operator, or goal. An occurrence in a comparison or a sum is one like any
    other, for definitions too.
- **Hover**, rendered as Markdown:
  - an operator name: its signature (`ChopLog(?tree)`), its cost, and the items of its `needs`,
    `adds`, and `drops`, comparisons among them, read from the syntax tree, so hover works on a
    document with semantic errors and shows the items as written and in the order written;
  - the word `limit`: the limit in a plain sentence, such as "for each `?item` at most 1 fact
    matches `in(?item, ?room)` or `holding(?item)`". A limit with a syntax error has no hover;
  - a predicate: its name and arity, with the number of suppliers, readers, and droppers;
  - a variable: the clause it belongs to and where it first occurs.
- **Completion** is decided by the token before the cursor:
  - at the start of a clause: `operator`, `?-`, `limit`, and the document's predicates;
  - after an operator head, or after what can be the end of a section: whichever of `cost`, `needs`,
    `adds`, and `drops` the operator has not used yet. A variable or a number is such an end only
    as the cost or on the right side of a comparison;
  - after a limit's count: `per` and the document's predicates;
  - inside a section or a goal, or among a limit's patterns: the document's predicates, shown with
    their arity;
  - after `?` inside a limit, operator, or goal: the variables already used in that clause.

## Formatting

`textDocument/formatting` returns one edit that replaces the whole document. A document with a
syntax error is not formatted: the request returns no edits. A document with only semantic errors
is formatted.

The formatter walks the syntax tree, not the loaded document. Formatting by `write(load(text))`
would drop comments and regroup clauses, which is fine for a serializer and wrong for a
formatter.

### Clause layout

Each clause is emitted as the canonical writer emits a clause of its kind
([language.md, Canonical layout](language.md#canonical-layout)):

- the operator head on one line, then its sections in the order `needs`, `adds`, `drops`, each
  on its own line indented four spaces;
- a limit on one line, its count respelled without leading zeros;
- the items of every list separated by `, `;
- one space on either side of a comparison sign and of a `+` or `-` that joins operands;
- constants re-spelled as the writer spells them: `"oak"` becomes `oak`, and `4.50` becomes
  `4.5`. A spelling may change, a value never does.

**Clauses keep their source order.** The formatter does not group facts, limits, operators, and
goals or sort facts, as the writer does. The items of a list keep their order too, so a comparison
stays where it is written, although the writer puts it after the terms.

**Sections are the one reordering.** They are emitted in canonical order even when the author
wrote them in another order, which is legal. The loader does not distinguish section orders, so
the meaning is the same. A comment attached to a section moves with it.

### Comments and blank lines

- A comment on its own line keeps its own line, at the indentation of the next token's line:
  column 1 between clauses, four spaces inside an operator.
- A comment that follows a token on the same line stays at the end of that output line, after one
  space. The next token then starts a new line: at the section indentation for a section keyword,
  or at eight spaces for a list continuation. A period pushed onto a new line this way is
  indented four spaces.
- `cost 1` is dropped, as the writer drops it, unless a comment is attached to it.
- A leading byte order mark is kept.
- Blank lines between clauses are kept, and a run of them collapses to one. Leading and trailing
  blank lines are removed.
- The output uses line feeds only and ends with exactly one.

### Guarantees

For every document without a syntax error:

- **Meaning is preserved.** The formatted text loads to the same document, or to the same
  semantic errors, as the original.
- **Formatting is idempotent.** Formatting the formatted text changes nothing.
- **Writer output is a fixed point.** The writer emits clauses in this same layout and separates
  groups and operators with exactly one blank line, so a text the canonical writer produced comes
  back unchanged.

Property tests check all three over generated texts and every `fixtures/language/` case.

## Distribution

The server is not published to any registry, and no `.crate` file is attached for it. Each Rust
GitHub Release (`rust-v<version>`) carries the binaries instead.

| Platform | Target | Asset |
|---|---|---|
| Linux x86-64 | `x86_64-unknown-linux-musl` | `planter-language-server-x86_64-unknown-linux-musl` |
| Linux ARM64 | `aarch64-unknown-linux-musl` | `planter-language-server-aarch64-unknown-linux-musl` |
| Windows x86-64 | `x86_64-pc-windows-msvc` | `planter-language-server-x86_64-pc-windows-msvc.exe` |

- The Linux binaries are static (musl), so they run on any distribution.
- The release also attaches `SHA256SUMS`, covering the binaries, and the install scripts
  `install.sh` and `install.ps1`.
- The release workflow builds the three targets in parallel after the Rust gates pass. The release
  is created only when all three build, so a failed target means no tag and no release.
- macOS has no binary.

The server reports its version, the Rust workspace version it was built from, in two places:
`planter-language-server --version` and the `serverInfo` of its `initialize` response.

### Install scripts

The scripts live in `rust/install/`. Each one picks the binary for the machine's architecture,
chooses a release (a version the user names, otherwise the newest stable `rust-v*` release),
verifies the binary against that release's `SHA256SUMS`, and installs it into a user-writable
directory. Neither needs administrator rights. On any failure, including a checksum mismatch or an
unsupported architecture, a script exits non-zero and installs nothing. Releases below 0.4.0 carry the
server under its former name, `plant-language-server`, so a script refuses them and names the script at
that release's tag.

| | `install.sh` (Linux, bash) | `install.ps1` (Windows, PowerShell 5.1 and 7) |
|---|---|---|
| Run as | `curl -fsSL <url> \| bash` | `irm <url> \| iex` |
| Version | `--version X.Y.Z`, or `PLANTER_LSP_VERSION` | `-Version X.Y.Z`, or `PLANTER_LSP_VERSION` |
| Directory | `PLANTER_INSTALL_DIR`, default `$HOME/.local/bin` | `PLANTER_INSTALL_DIR`, default `$env:LOCALAPPDATA\Programs\planter-language-server` |
| PATH | prints a hint when the directory is not on `PATH` | adds the directory to the user `PATH` |

Each script resolves the version itself, so the same script works whether it is fetched from a
release's assets or from `main`. The user guide,
[docs/guide/language-server.md](../guide/language-server.md), gives the exact commands.

## Out of Scope

These are left out by decision. Each would arrive as a new change:

- an editor extension, for VS Code, JetBrains, or any other editor;
- a language server or a syntax API in the .NET or TypeScript ports;
- publishing to crates.io or any package manager, and macOS binaries;
- planning from the editor (running a goal, showing a plan), code actions and quick fixes,
  rename, semantic tokens, and multi-file workspaces;
- in-file suppression comments.

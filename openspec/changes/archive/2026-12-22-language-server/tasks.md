# Tasks

The scenario corpus does not change. No planning behavior changes. Behavior is pinned in two places:

- **Shared language fixtures (`fixtures/language/`)**, reused unchanged: for loader conformance through the refactor (group 1), for the lossless round trip (1.4), and for formatter round trips (7.3, 7.4).
- **Rust-only fixtures**: `.plant` texts with expected trees, diagnostics, symbols, locations, completions, or formatted output. They live under `rust/crates/plant-language/tests/syntax/` and `rust/crates/plant-language-server/tests/fixtures/`. They stay in the Rust folder because the syntax API and the server are Rust-only (ADR-0012), so they are not shared fixtures.

Unless a task says otherwise, every task leaves `cargo build --workspace --locked`, `cargo test --workspace --locked`, `cargo clippy --workspace --all-targets --locked -- -D warnings`, and `cargo fmt --all --check` green in `rust/`.

## 1. Syntax layer in `plant-language`

- [x] 1.1 Lexer: give each token an end `Position` and a byte range, and keep comments and whitespace as leading trivia, with trailing trivia at the end of the text. Turn each lexical error into an error token that covers at least one code point, and keep lexing. Lexing stays on demand. Verify:
  - the existing lexer unit tests pass, updated only for the new token shape;
  - new unit tests cover spans, trivia around comments, CRLF, and resuming after every lexical error kind;
  - the conformance suite passes unchanged.
- [x] 1.2 Parser and tree: add the public `plant_language::syntax` module (`SyntaxTree`, clause, section, term, and variable nodes with spans). Rewrite the grammar rules to build nodes while keeping their order of checks token by token. Record one error per clause, keep partial clauses, and recover after the next `Period` token. Verify:
  - unit tests per clause kind;
  - fixture `syntax/two-broken-clauses.plant` (`mature(?x).`, `tree(oak).`, `operator 3.`) yields three clauses, with errors on the first and third;
  - fixture `syntax/spans.plant` pins the spans of `operator ChopLog(?tree) needs mature(?tree).`.
- [x] 1.3 Lowering and load: lower an error-free tree to today's values, and rebuild `load` as parse → tree → (first clause error | lower → semantic phase). Remove the old fail-fast parser. Verify:
  - the full conformance suite passes with no case changed;
  - every existing `plant-language` test passes unchanged, including `properties.rs` and `loaded_document_plans.rs`;
  - a new test shows that for texts with several broken clauses, `load`'s single error equals the tree's first error.
- [x] 1.4 Properties: add proptest properties for the tree.
  - The tree's text equals the input, over every `fixtures/language/` source and over generated text.
  - Parsing never panics and always terminates on arbitrary text, including unterminated quotes, lone punctuation, astral characters, and text with no period.

  Document the module as Rust-only tooling, outside the shared contract, in rustdoc and in the crate docs' "What lives here". Verify: the tests pass, `cargo doc -p plant-language --no-deps` builds with no warnings, and the layering test still shows no third-party runtime dependency.

## 2. Server crate, protocol loop, and layering

- [x] 2.1 Check `lsp-server`, `lsp-types`, and `ec4rs` on crates.io: current version, MSRV, licence (MIT or Apache-2.0), and that each builds on the pinned 1.99.1 toolchain. Record the chosen versions in `design.md` decisions 3 and 7, or switch to the fallback each decision names. Verify: a scratch `cargo build` with the three dependencies succeeds on the pinned toolchain.
- [x] 2.2 Add `rust/crates/plant-language-server` (binary, `publish = false`, workspace version) to the workspace. Add `plant-language` to `[workspace.dependencies]` with an exact version. Implement `--version` and the `initialize`/`shutdown`/`exit` loop: it advertises no features yet, negotiates the position encoding, and reports `serverInfo`. Verify these integration tests pass, driving the server through an in-memory connection: `initialize_reports_server_info_and_utf32_when_offered`, `falls_back_to_utf16`, `shutdown_then_exit_exits_zero`. Also verify the CLI test `version_flag_prints_workspace_version`.
- [x] 2.3 Extend the layering test:
  - no library crate's manifest names `plant-language-server`;
  - no library crate has a runtime dependency outside the PlanT crates;
  - `plant-language`'s existing "only the three lower crates" check still holds.

  Verify: the tests pass, and fail when a dependency is temporarily added to `plant-planner` (checked by hand, then reverted).
- [x] 2.4 Add `--exclude plant-language-server` to `cargo package` in `.github/workflows/rust-validation.yml`. Add a `windows-latest` job that runs `cargo build -p plant-language-server --locked`. Verify: the workflow's YAML parses, and `cargo package --workspace --exclude plant-language-server --locked` succeeds locally.
- [x] 2.5 In `tools/release/src/core/declarations.ts`, add `plant-language-server` to `RUST_CRATES` and `plant-language` to `RUST_SIBLINGS`. Extend the declaration tests so a release bump rewrites the new lockfile entry and the new exact requirement. Verify: `npm run test` and `npm run lint` pass in `tools/release/`.

## 3. Positions and diagnostics

- [x] 3.1 Implement `position`: a line index that converts code-point columns to and from UTF-16 and UTF-32, and treats a carriage return as an ordinary character. Verify the unit tests: astral characters, CRLF lines, an empty last line, and positions past the end of a line, which clamp.
- [x] 3.2 Publish diagnostics on `didOpen` and `didChange` (full sync): every clause error the `plant_language::syntax` tree records, then, when there is none, the loader's semantic errors, each with the load error kind as its diagnostic code. Verify these integration tests pass:
  - `first_error_matches_loader_on_every_fixture`;
  - `semantic_errors_reported_together`, with fixture `diagnostics/unnamed-goal-and-unused-parameter.plant`;
  - `utf16_columns_for_astral_text`, with fixture `diagnostics/astral-before-error.plant`.

## 4. Lints and .editorconfig

- [x] 4.1 Implement the role classification and `PLANT001`–`PLANT005` in `analysis`, as pure functions over the tree. Verify one fixture per lint:
  - `lints/plant001-misspelled-precondition.plant`
  - `lints/plant002-unread-effect.plant`
  - `lints/plant003-pointless-drop.plant`
  - `lints/plant004-missing-argument.plant`
  - `lints/plant005-stray-fact.plant`

  Also verify the negative fixtures `lints/clean-woodcutter.plant`, which has no lints, and `lints/syntax-error-silences-lints.plant`.
- [x] 4.2 Implement `config`: the `severity` and `excluded_predicates` keys, the four severity values, and the parsing of malformed values, which are ignored with a log entry. Verify unit tests over property maps: `none` suppresses, `suggestion` maps to Information, an unknown value keeps the default, and a malformed `name/arity` entry is skipped while the other entries apply.
- [x] 4.3 Resolve `.editorconfig` per document path in the shell: the nearest file wins, `root = true` stops the search, and non-`file:` URIs get the defaults. Register the `**/.editorconfig` watcher when the client supports it; otherwise re-resolve on open and save. Verify integration tests that build a temporary directory tree:
  - `folder_section_disables_plant005`;
  - `raising_plant001_to_error`;
  - `excluded_predicate_skips_plant002`;
  - `editorconfig_change_republishes`, in both its watcher and no-watcher variants.

## 5. Outline and navigation

- [x] 5.1 Implement document symbols. Verify fixture `symbols/small-domain.plant`: two facts, `GetAxe`, `ChopLog`, and a goal named `warm`, in that order, with operator sections as children; and an anonymous goal shown as anonymous.
- [x] 5.2 Implement definition and references for predicates (by name and arity) and variables (scoped to their clause). Verify fixture `navigation/woodcutter.plant`:
  - definition from `needs hasAxe` lands on `GetAxe`'s `adds hasAxe`;
  - references on `mature(oak)` return no `mature/0` occurrence;
  - references on `?tree` stay inside `ChopLog`.

## 6. Hover and completion

- [x] 6.1 Implement hover for operator names, predicates, and variables, rendered as Markdown. Verify fixture `hover/woodcutter.plant`: the operator shows `ChopLog(?tree)`, cost 4, and its sections; the predicate shows supplier, reader, and dropper counts; and hover still works in `hover/semantic-error.plant`.
- [x] 6.2 Implement context-dependent completion. Verify fixture `completion/woodcutter.plant`:
  - after `needs ` it offers `hasAxe` and `mature` and not `operator`;
  - after `?` in `ChopLog(?tree, ?axe)` it offers `tree` and `axe`;
  - after an operator head it offers only the sections not yet written;
  - completion still works in `completion/after-syntax-error.plant`.

## 7. Formatting

- [x] 7.1 Implement the formatter: clause-local canonical layout, the constant spellings the writer uses, the comment-placement and blank-line rules in design decision 6, canonical section order, and refusal on a syntax error. Verify the fixture pairs `formatting/*.plant` → `formatting/*.formatted.plant`:
  - `leading-comment`
  - `comment-between-sections`
  - `trailing-comment-after-fact`
  - `trailing-comment-in-list`
  - `sections-out-of-order`
  - `quoted-identifier-unquoted`
  - `blank-line-runs`

  Also verify `formatting/syntax-error.plant`, which returns no edits.
- [x] 7.2 Serve `textDocument/formatting` as one whole-document edit. Verify integration test `formatting_returns_single_full_edit`, and `formatting_refused_on_syntax_error`.
- [x] 7.3 Add the meaning and stability tests over every `fixtures/language/` load case without a syntax error: the formatted text loads to the same document or the same semantic errors, and formatting it again changes nothing. Verify: the tests pass.
- [x] 7.4 Add a fixed-point test: the expected text of every `fixtures/language/` write case formats to itself. Add proptest properties over generated documents: meaning is preserved, formatting is idempotent, and `write` output is a fixed point. Verify: the tests pass at the workspace's default proptest case count.

## 8. Distribution

- [x] 8.1 Write `rust/install/install.sh` and `rust/install/install.ps1` as specified in design decision 9: target mapping, version selection, the newest `rust-v*` lookup, SHA-256 verification, a user install directory, and the `PLANT_LSP_BASE_URL` override. Add `rust/install/tests/`, which serves a fake release directory over `file://` or a local HTTP server. Verify, for both scripts (PowerShell under `pwsh` on Linux):
  - a happy-path install;
  - a pinned version;
  - a checksum mismatch, which installs nothing and exits non-zero;
  - an unsupported architecture.

  Run them from a new step in `rust-validation.yml`. `shellcheck` must be clean on `install.sh`.
- [x] 8.2 Add the `build-language-server` matrix job to `.github/workflows/release.yml` for the three targets, and make `release-rust` depend on it. `release-rust` downloads the binaries, writes `SHA256SUMS`, attaches the binaries, checksums, and both scripts on the create and re-upload paths, and excludes the server from `cargo package`. Verify:
  - the workflow's YAML parses;
  - the release tool's `release-tool-validation.yml` "Rehearse the release path" job still passes;
  - a dry run of the asset-assembly shell, against locally built Linux binaries, produces the expected file list and a `SHA256SUMS` that `sha256sum -c` accepts.

## 9. Documentation and ADR

- [x] 9.1 Write `docs/designs/language-server.md`, the authoritative design. It covers the lint table with stable IDs, the role definitions, the `.editorconfig` keys and values with examples, recovery, the formatting rules, the position encoding, and the supported targets. Add a pointer from `docs/designs/language.md` ("Evolution" or "Overview"). Verify that every repo-relative link resolves.
- [x] 9.2 Write ADR-0012, "The language server is a Rust-only tool shipped as binaries", per design decision 10. Add it to `docs/adr/` and to the CLAUDE.md documentation map. Verify that the links resolve.
- [x] 9.3 Write `docs/guide/language-server.md`: install on Linux and Windows (with how to inspect a script before running it), editor setup for VS Code (generic LSP client), Neovim, and Helix, and an `.editorconfig` example that silences host predicates. Link it from the README. Verify that every command shown matches the scripts' actual flags and environment variables.

## 10. Integration

- [x] 10.1 End-to-end check (`rust/install/tests/e2e.sh`, run by `rust-validation.yml`): build the release binary locally, install it with `install.sh` against a fake release directory, start it from a scripted LSP client session (initialize, didOpen of `navigation/woodcutter.plant`, then diagnostics, symbols, definition, hover, completion, formatting, shutdown), and assert every response. Verify: the scripted session passes. The full Rust gates, `npm run test` in `tools/release/`, and `openspec validate language-server --strict` all pass.

## Workflow follow-up

- Open the PR with the title `feat(rust): add the PlanT language server`. It's a `feat`, so every language releases at the next shared minor (ADR-0007). Merge once checks pass.
- Verify and archive the change.

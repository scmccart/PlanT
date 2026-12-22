# 12. The language server is a Rust-only tool shipped as binaries

Date: 2026-12-21

## Status

Accepted

## Context

The PlanT language ([ADR-0011](0011-plant-language-is-a-shared-contract.md)) made domains into
files, but writing one is blind work. The loader reports only the first syntax error, and it
accepts likely mistakes in silence: a misspelled predicate in a `needs` section, an effect that
nothing reads, a `drops` of a fact that is never true. Each can be intentional, so the language
correctly leaves them out of the loader. The `language-server` change adds editor tooling that
reports them: a language server with multi-error diagnostics, lints, navigation, and formatting.

PlanT has three implementations of one design
([ADR-0004](0004-multi-language-implementations-in-one-repository.md)). Until now every
capability has shipped in all three, held together by shared contracts (`planner.md`, the
scenario corpus, `language.md` and its conformance cases). A tool in one language only is an
asymmetry, and an asymmetry in this repository needs a recorded reason, or the next reader will
take it for an unfinished port.

The forces in play:

- **Editors start a command, not a library.** An LSP client spawns an executable and talks to it
  over stdio. What a user needs is one program that runs on their machine, not a package for
  their host language. One server serves every editor and every host language equally.
- **A runtime is a cost to the user.** A server written in .NET or TypeScript needs the user to
  install the .NET runtime or Node first. A Rust binary built for musl is static and runs on any
  Linux distribution with nothing else installed.
- **The language is a shared contract that the server must agree with, never redefine.**
  [`language.md`](../designs/language.md) deliberately has no error recovery: "Error recovery is
  where three parsers would diverge, so there is none." A server needs recovery to report more
  than one error.
- **One parser per implementation.** If the server had its own tolerant parser, the grammar
  would exist twice in Rust, and the two would drift. The server should read documents through
  the same parser the loader uses, which means the Rust language crate must expose a syntax tree
  it does not expose today.
- **Releases are registry-free** ([ADR-0007](0007-shared-minor-versions-with-per-language-patch-releases.md),
  point 7). Rust crates ship as `.crate` files attached to the Rust GitHub Release. A server is
  not a crate anyone depends on.

The alternatives considered:

1. **A language server in every port.** This matches the repository's usual symmetry, but it
   triples the work for no user benefit. An editor needs one server, and each port's server would
   need its own recovery, lints, and formatter kept in step with the others.
2. **A server in .NET or TypeScript.** Both can build one, and TypeScript is common for language
   servers. Either one makes every user install a runtime before the server starts.
3. **Put recovery and the syntax tree into the shared contract**, so every port provides them.
   This would make three recovering parsers agree on how they recover, which is exactly the
   divergence `language.md` avoids by having none. No current host needs a syntax tree.
4. **Publish the server to crates.io for `cargo install`.** This reaches only users who already
   have a Rust toolchain, and ADR-0007 keeps the project off official registries.

## Decision

We will build the PlanT language server in Rust only, and ship it as prebuilt binaries.

1. **The language server is a Rust-only tool.** It is the crate `rust/crates/plant-language-server`,
   a binary above `plant-language`. Nothing depends on it, and it is never published as a crate.
   The .NET and TypeScript ports are not expected to follow, and the absence of a server there is
   not a parity gap.
2. **It reads the shared language contract but never extends it.** It loads documents exactly as
   `language.md` defines, and its first error for any text is the loader's error. Its lints, their
   stable IDs (`PLANT001` onward), its `.editorconfig` keys, and its formatting rules are tooling
   contract, documented in [`docs/designs/language-server.md`](../designs/language-server.md) and
   not in `language.md`. They never change whether a file loads or what it means.
3. **`plant_language::syntax` is a Rust-only tooling API outside the shared language contract.**
   It is the lossless, recovering syntax tree that both the Rust loader and the server are built
   on. It follows the crate's semver like any public API. The other ports need not provide one,
   `language.md` does not describe it, and the conformance suite does not test it. The loader
   still stops at the first syntax error, so the shared contract is unchanged.
4. **The server ships as binaries, outside ADR-0007's registry scope.** Each Rust GitHub Release
   attaches binaries for Linux x86-64, Linux ARM64, and Windows x86-64, a `SHA256SUMS` file, and
   two install scripts (`curl … | bash` and `irm … | iex`). The binaries carry the Rust release
   version, so they follow ADR-0007's version policy. They are not a registry package, so
   ADR-0007's "GitHub Packages only" rule does not apply to them.

## Consequences

**Positive:**

- Every editor with an LSP client gets PlanT support from one executable, with no runtime to
  install and no extension to maintain.
- The server and the Rust loader share one parser, so they cannot disagree about a syntax error.
- The shared language contract stays small. The other ports carry no recovery, lint, or formatter
  work.
- Lint IDs and `.editorconfig` keys have one home, so a project's configuration means the same
  thing in every editor.

**Negative / risks:**

- **An intentional asymmetry.** A reader may see a Rust-only crate as a port that the others owe.
  Mitigation: this ADR, and the statement in `language-server.md` that the other ports are not
  expected to follow.
- **`plant-language`'s public API grows**, and the syntax tree is now under semver. Mitigation:
  it is documented as Rust-only tooling, and it adds no dependency to the crate.
- **Third-party dependencies enter the workspace.** The server is the first crate with them (an
  LSP protocol library and an `.editorconfig` resolver). Mitigation: they are confined to the one
  unpublished binary, and the Rust layering test fails if any library crate gains a dependency
  outside the PlanT crates.
- **The release grows.** It now builds three targets, including an ARM runner, and the Windows
  build must stay green between releases. Mitigation: the release is created only when every
  target builds, and Rust CI has a Windows build job for the server.
- **No macOS binary.** macOS users build from source until a later change adds a target.
- **`curl | bash` asks for trust.** Mitigation: the scripts use HTTPS only, verify SHA-256 against
  the release's own checksums, install nothing on any failure, and the guide shows how to read a
  script before running it.

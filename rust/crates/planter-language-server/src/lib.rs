//! The `Planter` language server: editor support for `.plant` files over the Language Server
//! Protocol.
//!
//! A **Rust-only tool** (ADR-0012). It reads the shared `Planter` language contract
//! (`docs/designs/language.md`) through the `planter-language` crate and never extends it: every
//! syntax error it reports comes from the same recovering parser the loader uses
//! ([`planter_language::syntax`]), and every semantic error from [`planter_language::load`] itself.
//! Its lints (`PLANT001` to `PLANT006`) and their `.editorconfig` keys are tooling contract,
//! documented in `docs/designs/language-server.md`.
//!
//! The crate sits above the language layer and nothing depends on it. It is the workspace's
//! only crate with third-party runtime dependencies, and it is never published to a registry.
//!
//! ## What lives here
//!
//! A functional core and an imperative shell (`docs/reference/imperative-shell-functional-core.md`):
//!
//! - [`analysis`] — pure: diagnostics, lints, the outline, navigation, hover, and completion,
//!   each a function of one document's text (and its lint configuration).
//! - [`format`](mod@format) — pure: the formatter, clause-local canonical layout that keeps comments.
//! - [`config`] — pure: `.editorconfig` property values in, a [`config::LintConfig`] out.
//! - [`position`] — pure: the language's code-point positions to and from the protocol's
//!   negotiated UTF-16 or UTF-32 positions.
//! - [`server`] — the shell: the protocol loop on a [`lsp_server::Connection`], the open
//!   documents, and `.editorconfig` resolution from the file system.

pub mod analysis;
pub mod config;
pub mod format;
pub mod position;
pub mod server;

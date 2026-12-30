//! The `Planter` language: a small declarative text format holding a planning domain and problem —
//! initial facts, limits, operator schemas, and goals — that loads into values and writes back.
//!
//! ```text
//! // facts
//! mature(oak3).
//! axeAvailable.
//!
//! // limits: a tree is mature or felled, never both
//! limit 1 per ?tree mature(?tree), felled(?tree).
//!
//! // operators
//! operator ChopLog(?tree) cost 4
//!     needs mature(?tree), hasAxe
//!     adds log(?tree), felled(?tree)
//!     drops mature(?tree).
//!
//! // goals
//! ?- hasFirewood.
//! ```
//!
//! The grammar, the lexical rules, the error kinds, and the canonical layout are
//! `docs/designs/language.md`, a contract every `Planter` implementation shares (ADR-0011) and that
//! the conformance suite under `fixtures/language/` pins as data.
//!
//! Per the layering contract (ADR-0001, ADR-0011, and `docs/designs/language.md`), this crate is
//! the layer **above** the planner: it depends on `planter-unification` (terms), `planter-fact-store`
//! (the initial state), and `planter-planner` (operator schemas, schema sets, goals, costs), and
//! nothing depends on it. It adds no third-party runtime dependency.
//!
//! ## What lives here
//!
//! - [`load`] — text in, a [`Document`] or [`LoadErrors`] out. The syntax phase stops at the
//!   first error; the semantic phase (goal naming and the registration of operators and limits)
//!   collects every error.
//!   Each [`LoadError`] carries a [`LoadErrorKind`] from the design's fixed list and a 1-based
//!   [`Position`] whose column counts Unicode code points.
//! - [`write`](fn@write) — a [`Document`] in, canonical text or a [`WriteError`] out. The text loads back to
//!   an equal document, and writing that document again gives the same text byte for byte.
//! - [`Document`] — the initial state, the validated schema set, and the goals, each goal a
//!   [`NamedGoal`]. Construction enforces the goal-naming rule ([`DocumentError`]), so a host can
//!   build a document from values and write it.
//!
//! - [`syntax`] — any text in, a lossless [`syntax::SyntaxTree`] out: every clause in source
//!   order with spans on every node, comments and whitespace kept, and per-clause error recovery.
//!   [`load`] is built on it. It is a **Rust-only tooling API, outside the shared language
//!   contract** (ADR-0012): other ports need not provide it, and `docs/designs/language.md` does
//!   not describe it.
//!
//! Both [`load`] and [`write`](fn@write) are pure: no IO, and no panic on any input. Expected failures are
//! values.
//!
//! ## Example
//!
//! ```
//! use planter_language::{load, write};
//! use planter_planner::{PlannerOptions, plan};
//!
//! let text = "axeAvailable.\n\noperator GetAxe\n    needs axeAvailable\n    adds hasAxe.\n\n?- hasAxe.\n";
//! let document = load(text).unwrap();
//!
//! // A loaded document holds exactly what the planner takes.
//! let goal = document.goals()[0].goal();
//! let outcome = plan(document.state(), document.schemas(), goal, &PlannerOptions::default());
//! assert_eq!(outcome.unwrap().plan().steps().len(), 1);
//!
//! // The text is already canonical, so writing the document gives it back.
//! assert_eq!(write(&document).unwrap(), text);
//! ```
//!
//! ## Display form and language form
//!
//! A fact's `Display` (its display form, used in plans and diagnostics) never quotes a string, so
//! it is lossy for a string such as `0042` or `Old Tom`. The writer's language form quotes it and
//! reads back as the same value. Use the display form for people and the language form for
//! anything a program reads back.

mod document;
mod error;
mod load;
pub mod syntax;
mod writer;

pub use document::{Document, DocumentError, NamedGoal};
pub use error::{LoadError, LoadErrorKind, LoadErrors, LoadPhase, Position};
pub use load::load;
pub use syntax::lexer::RESERVED_WORDS;
pub use writer::{WriteError, WriteErrorKind, write};

#[cfg(test)]
mod send_sync_tests {
    use super::*;

    fn assert_send_sync<T: Send + Sync>() {}

    #[test]
    fn every_public_type_is_send_and_sync() {
        assert_send_sync::<Document>();
        assert_send_sync::<DocumentError>();
        assert_send_sync::<NamedGoal>();
        assert_send_sync::<LoadError>();
        assert_send_sync::<LoadErrorKind>();
        assert_send_sync::<LoadErrors>();
        assert_send_sync::<LoadPhase>();
        assert_send_sync::<Position>();
        assert_send_sync::<WriteError>();
        assert_send_sync::<WriteErrorKind>();
        assert_send_sync::<syntax::SyntaxTree>();
        assert_send_sync::<syntax::Token>();
    }
}

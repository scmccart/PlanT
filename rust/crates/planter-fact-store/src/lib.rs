//! The Prolog-style fact store: immutable, functor/arity-indexed states over ground facts.
//!
//! Depends structurally on `planter-unification` only, per the layering contract in ADR-0001 and
//! `docs/designs/planner.md`. A [`State`] is the store: an immutable, copy-on-write value with
//! no separate mutable database object. Queries ([`State::matches`]) reuse the unifier that
//! `planter-unification` provides rather than reimplementing pattern matching.

mod ordering;
mod query_match;
mod state;

pub use ordering::CandidateOrdering;
pub use query_match::QueryMatch;
pub use state::State;

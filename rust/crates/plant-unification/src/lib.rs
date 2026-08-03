//! The unification engine: `PlanT`'s term model, substitutions, most-general-unifier
//! computation, and standardize-apart renaming.
//!
//! Per the layering contract (ADR-0001 and `docs/designs/planner.md`), this crate has no
//! dependencies on the other `PlanT` crates: the fact store depends on it, and the planner
//! depends on both. Facts are **flat** — a term never nests another term or compound — so the
//! unifier needs no occurs check; see `docs/designs/planner.md` for the term model this crate
//! realizes.

pub mod fact;
pub mod rename;
pub mod substitution;
pub mod term;
pub mod unify;

pub use fact::{Fact, GroundFact};
pub use rename::Renaming;
pub use substitution::Substitution;
pub use term::{Constant, Symbol, Term, TermError, Variable};
pub use unify::{unify_facts, unify_terms};

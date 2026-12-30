//! The unification engine: `Planter`'s term model, substitutions, most-general-unifier
//! computation, and standardize-apart renaming.
//!
//! Per the layering contract (ADR-0001 and `docs/designs/planner.md`), this crate has **no
//! dependencies on the other `Planter` crates**: the fact store depends on it, and the planner
//! depends on both. It is the bottom of the stack.
//!
//! ## What lives here
//!
//! - [`term`] — the flat term model: [`Symbol`] (validated, `Arc`-shared names), [`Constant`]
//!   (ground values: string/integer/float/bool, never cross-variant equal), [`Variable`]
//!   (identified by `(name, generation)`), and [`Term`], the constant-or-variable union.
//! - [`fact`] — [`Fact`] (a functor applied to `Term` arguments) and [`GroundFact`] (the
//!   type-level guarantee that every argument is a constant), plus the cross-type equality
//!   between them.
//! - [`substitution`] — [`Substitution`], a persistent `Variable ↦ Term` binding chain: extending
//!   it allocates a new frame and returns a new value, leaving every existing reference (and
//!   anything sharing structure with it) valid and unchanged.
//! - [`unify`] — [`unify_terms`] and [`unify_facts`], Robinson's algorithm minus the occurs
//!   check: facts are flat, so a variable can never occur inside one of its own candidate
//!   bindings, and the check is provably unnecessary rather than merely skipped for speed.
//! - [`rename`] — [`Renaming`], standardize-apart renaming: mints process-wide-fresh variable
//!   generations so two instantiations of the same schema never share a variable.
//!
//! Facts are **flat** — a term never nests another term or compound — which is what makes the
//! unifier's occurs check unnecessary by construction; see `docs/designs/planner.md` for the
//! term model this crate realizes.

pub mod fact;
pub mod rename;
pub mod substitution;
pub mod term;
pub mod unify;

pub use fact::{Fact, GroundFact};
pub use rename::Renaming;
pub use substitution::Substitution;
pub use term::{Constant, FiniteDouble, Symbol, Term, TermError, Variable, fmt_double};
pub use unify::{unify_facts, unify_terms};

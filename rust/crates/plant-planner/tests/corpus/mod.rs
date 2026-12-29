//! Corpus loading: the term parser, the serde DTOs / domain model, and scenario validation for
//! `corpus/**/*.json` per `corpus/FORMAT.md`.
//!
//! Shared by two integration test targets: `corpus_model.rs` (this task's parser/validation unit
//! tests) and the Task 16 harness (`[[test]] harness = false`), which reuses these same modules to
//! walk the real corpus and check expectations. Test-only code (`tests/`), so it is not part of
//! the crate's public API and is exempt from `missing_docs`/`clippy::pedantic` at the same
//! strictness as `src/`.
#![allow(dead_code)] // some helpers here are consumed only by the Task 16 harness, not this crate's own tests.

pub mod backward;
pub mod costs;
pub mod error;
pub mod files;
pub mod model;
pub mod ordering;
pub mod terms;
pub mod validate;

//! The regressive A* planner layer: costs, operator schemas, and (in later tasks) the fact-store
//! goal, plan, and search machinery built on top of them.
//!
//! Depends structurally on both `plant-unification` and `plant-fact-store`, per the layering
//! contract in ADR-0001 and `docs/designs/planner.md`.
//!
//! ## What lives here
//!
//! - [`cost`] — [`cost::Cost`], a validated finite non-negative cost amount.
//! - [`schema`] — [`schema::ActionCost`] (static or host-computed cost, under a documented
//!   two-phase evaluation contract) and [`schema::OperatorSchema`] (one lifted STRIPS action
//!   definition: name, parameters, preconditions, add/delete lists, and cost).
//! - [`schema_set`] — [`schema_set::SchemaSet`], the proof-carrying, cross-schema-validated
//!   registration of [`schema::OperatorSchema`]s, plus its collect-all validation error types.
//! - [`goal`] — [`goal::Goal`], an existential conjunction of facts checked against a fact-store
//!   state (lazy backtracking enumeration of satisfying substitutions).
//! - [`plan`] — [`plan::PlanStep`]/[`plan::Plan`] (plan values), [`plan::SimulationTrace`]/
//!   [`plan::SimulationFailure`] (the [`plan::Plan::simulate`] outcome), and
//!   [`plan::PlanValidity`] (the [`plan::Plan::validate`] outcome).

pub mod cost;
pub mod goal;
pub mod plan;
pub mod schema;
pub mod schema_set;

pub use cost::{Cost, CostError};
pub use goal::Goal;
pub use plan::{Plan, PlanStep, PlanValidity, SimulationFailure, SimulationTrace};
pub use schema::{ActionCost, OperatorSchema, SchemaShapeError};
pub use schema_set::{
    SchemaSet, SchemaValidationError, SchemaValidationErrorKind, SchemaValidationErrors,
};

//! The regressive A* planner layer: costs, operator schemas, goals, plan values, and the
//! regressive search machinery built on top of them.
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
//! - [`heuristics`] — pluggable search-ordering heuristics, including the documented default
//!   [`heuristics::unsatisfied_condition_count`].
//! - [`options`] — [`options::PlannerOptions`] (per-call bounds/heuristic/ordering/clock),
//!   [`options::Clock`]/[`options::SystemClock`], and [`options::CancellationToken`].
//! - [`planner`] — [`planner::plan`], the regressive A* search itself, plus its outcome types
//!   ([`planner::PlanningSuccess`], [`planner::PlanningFailure`], [`planner::PlanningDiagnostics`],
//!   [`planner::PlanningFailureKind`]).
//! - [`search_event`] — [`search_event::SearchObserver`], which watches a call's search, and the
//!   [`search_event::SearchEvent`]s it receives.

pub mod cost;
pub mod goal;
pub mod heuristics;
pub mod options;
pub mod plan;
pub mod planner;
pub mod schema;
pub mod schema_set;
pub mod search_event;

pub use cost::{Cost, CostError};
pub use goal::Goal;
pub use options::{CancellationToken, Clock, PlannerOptions, PlanningHeuristic, SystemClock};
pub use plan::{Plan, PlanStep, PlanValidity, SimulationFailure, SimulationTrace};
pub use planner::{
    PlanningDiagnostics, PlanningFailure, PlanningFailureKind, PlanningSuccess, UngroundedStep,
    plan,
};
pub use schema::{ActionCost, OperatorSchema, SchemaShapeError};
pub use schema_set::{
    SchemaSet, SchemaValidationError, SchemaValidationErrorKind, SchemaValidationErrors,
};
pub use search_event::{RejectionReason, SearchCandidate, SearchEvent, SearchMove, SearchObserver};

#[cfg(test)]
mod send_sync_tests {
    // One comprehensive `Send + Sync` check across every public type this crate exports —
    // concurrent hosts (e.g. a server fielding planning calls from multiple worker threads) need
    // every value the crate hands back, and every value they can construct to hand in, to cross
    // thread boundaries freely. Individual modules also assert `Send + Sync` locally for the
    // types they own (`Goal` in `goal.rs`, the `planner`/`options` outcome and config types); this
    // test is the crate-wide net that catches a type added or changed without that check.
    use super::*;

    fn assert_send_sync<T: Send + Sync>() {}

    #[test]
    fn every_public_type_is_send_and_sync() {
        assert_send_sync::<Cost>();
        assert_send_sync::<CostError>();
        assert_send_sync::<ActionCost>();
        assert_send_sync::<OperatorSchema>();
        assert_send_sync::<SchemaShapeError>();
        assert_send_sync::<SchemaValidationError>();
        assert_send_sync::<SchemaValidationErrorKind>();
        assert_send_sync::<SchemaValidationErrors>();
        assert_send_sync::<SchemaSet>();
        assert_send_sync::<Goal>();
        assert_send_sync::<Plan>();
        assert_send_sync::<PlanStep>();
        assert_send_sync::<PlanValidity>();
        assert_send_sync::<SimulationTrace>();
        assert_send_sync::<SimulationFailure>();
        assert_send_sync::<PlannerOptions>();
        assert_send_sync::<CancellationToken>();
        assert_send_sync::<SystemClock>();
        assert_send_sync::<PlanningHeuristic>();
        assert_send_sync::<PlanningSuccess>();
        assert_send_sync::<PlanningFailure>();
        assert_send_sync::<PlanningDiagnostics>();
        assert_send_sync::<PlanningFailureKind>();
        assert_send_sync::<UngroundedStep>();
        assert_send_sync::<SearchObserver>();
        assert_send_sync::<SearchEvent>();
        assert_send_sync::<SearchMove>();
        assert_send_sync::<SearchCandidate>();
        assert_send_sync::<RejectionReason>();
    }
}

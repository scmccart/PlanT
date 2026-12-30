//! What a planning call tells an observer about its search: [`SearchEvent`] and the values it
//! carries. See "Search Observation" in `docs/designs/planner.md`.
//!
//! Supply a [`SearchObserver`] with [`PlannerOptions::with_observer`].
//!
//! [`PlannerOptions::with_observer`]: crate::options::PlannerOptions::with_observer

use std::sync::Arc;

use planter_unification::{Fact, GroundFact, Term};

use crate::limit::Limit;
use crate::planner::UngroundedStep;

/// Watches a planning call. [`crate::planner::plan`] calls it synchronously with each
/// [`SearchEvent`], in order, before returning.
///
/// The host contract:
///
/// - Observing never changes the outcome, the node counts, or the order of the search. To stop a
///   search from inside an observer, cancel the call's own
///   [`CancellationToken`](crate::options::CancellationToken); the next bound check honours it.
/// - The observer runs inside the call, so its time counts toward
///   [`PlannerOptions::timeout`](crate::options::PlannerOptions::timeout).
/// - A panic in the observer is a host fault. It unwinds out of `plan` as it would from a
///   heuristic, and never becomes a [`PlanningFailure`](crate::planner::PlanningFailure).
/// - Calls that share an observer call it concurrently. Synchronizing it is the host's job.
/// - Only the [`Backward`](crate::strategy::PlanningStrategy::Backward) strategy reports events. A
///   forward strategy gives none.
/// - A goal that already holds, or that breaks a [`Limit`], is not searched for, so it gives no
///   events. Neither does a call whose start facts break one.
/// - Later versions may add event kinds and rejection reasons. Ignore those you do not know.
///
/// ```
/// use std::sync::{Arc, Mutex};
///
/// use planter_fact_store::State;
/// use planter_planner::{Goal, PlannerOptions, PlanningStrategy, SchemaSet, SearchEvent, plan};
/// use planter_unification::Fact;
///
/// let expanded = Arc::new(Mutex::new(Vec::new()));
/// let seen = Arc::clone(&expanded);
/// let options = PlannerOptions::default()
///     .with_strategy(PlanningStrategy::backward())
///     .with_observer(Some(Arc::new(move |event| {
///         if let SearchEvent::NodeExpanded { node } = event {
///             seen.lock().unwrap().push(*node);
///         }
///     })));
///
/// let goal = Goal::of([Fact::new("hasFirewood", []).unwrap()]);
/// let schemas = SchemaSet::create([]).unwrap();
/// assert!(plan(&State::empty(), &schemas, &goal, &options).is_err());
/// assert_eq!(*expanded.lock().unwrap(), [0]);
/// ```
pub type SearchObserver = Arc<dyn Fn(&SearchEvent) + Send + Sync>;

/// One thing the search did.
///
/// A `node` or `parent` is an identifier unique within the call; the first root is 0. Later
/// versions may add kinds, so ignore those you do not know.
#[derive(Clone, Debug, PartialEq)]
#[non_exhaustive]
pub enum SearchEvent {
    /// The search starts again from the goal, in a pass that may revisit more selections. The
    /// pass's root follows. The first pass is not announced.
    PassStarted {
        /// The most alternatives a path may take in this pass; `None` for no limit.
        max_revisits: Option<u64>,
        /// The most nodes this pass may expand; `None` for no limit.
        iterations: Option<u64>,
    },
    /// A node joined the open list.
    NodeCreated {
        /// The new node.
        node: u64,
        /// The node it was reached from; `None` only for a pass's root.
        parent: Option<u64>,
        /// How it was reached; `None` only for a pass's root.
        r#move: Option<SearchMove>,
        /// The conditions still open, under the node's bindings and in its own order.
        open: Vec<Fact>,
        /// The cost of the partial plan.
        g: f64,
        /// The heuristic's estimate for the node, whose priority is `g + h`.
        h: f64,
        /// The number of steps in the partial plan.
        plan_length: usize,
    },
    /// A node was taken from the open list.
    NodeExpanded {
        /// The expanded node.
        node: u64,
    },
    /// A condition was chosen to work on. The nodes created and the candidates rejected for it
    /// follow; if none do, nothing could supply it.
    ConditionSelected {
        /// The node being expanded.
        node: u64,
        /// The chosen condition, under the node's bindings.
        condition: Fact,
        /// Whether this is an alternative to the preferred condition. Only operators can supply an
        /// alternative.
        alternative: bool,
    },
    /// A fact or operator matched the condition but was discarded before it became a node.
    CandidateRejected {
        /// The node being expanded.
        node: u64,
        /// The condition being worked on, under the node's bindings.
        condition: Fact,
        /// What was discarded.
        candidate: SearchCandidate,
        /// Why it was discarded.
        reason: RejectionReason,
    },
    /// The node has no open conditions, and its plan is about to be returned.
    SolutionAccepted {
        /// The solution node.
        node: u64,
    },
    /// The node has no open conditions, but a step of its plan is not ground. The search
    /// continues.
    SolutionSkipped {
        /// The skipped node.
        node: u64,
        /// The operator and symbol that could not be grounded.
        ungrounded: UngroundedStep,
    },
}

/// How a node was reached from its parent.
#[derive(Clone, Debug, PartialEq, Eq)]
#[non_exhaustive]
pub enum SearchMove {
    /// The condition was satisfied by a fact of the initial state.
    Resolved {
        /// The condition worked on, under the parent's bindings.
        condition: Fact,
        /// The initial fact that satisfied it.
        fact: GroundFact,
    },
    /// An operator that adds the condition was applied backward.
    Regressed {
        /// The condition worked on, under the parent's bindings.
        condition: Fact,
        /// The operator's name.
        operator_name: String,
        /// The operator's arguments, in parameter order, under the new node's bindings.
        operator_arguments: Vec<Term>,
        /// The other conditions the same instance supplies, under the new node's bindings: open
        /// ones in canonical order, then protected ones in canonical order.
        supplied: Vec<Fact>,
    },
}

/// What was rejected: a stored fact, or one way of applying an operator.
#[derive(Clone, Debug, PartialEq, Eq)]
#[non_exhaustive]
pub enum SearchCandidate {
    /// A fact of the initial state.
    Fact {
        /// The fact.
        fact: GroundFact,
    },
    /// An operator, applied in one particular way, or in several ways that were ruled out
    /// together. One operator can be rejected several times for
    /// the same condition.
    Operator {
        /// The operator's name.
        operator_name: String,
    },
}

/// Why a candidate was discarded before it became a node. Later versions may add reasons, so
/// ignore those you do not know.
#[derive(Clone, Debug, PartialEq, Eq)]
#[non_exhaustive]
pub enum RejectionReason {
    /// Applying the operator would delete a fact the plan still needs.
    DeletesNeeded {
        /// The fact that is both deleted and needed, under the rejected candidate's bindings.
        fact: Fact,
    },
    /// A delete that was harmless when it was accepted would now remove a needed fact.
    ViolatesConstraint {
        /// The fact that is both deleted and needed, under the rejected candidate's bindings.
        fact: Fact,
    },
    /// The conditions left to satisfy could hold together in no state, by a limit the model states.
    BreaksLimit {
        /// The first limit they break, in registration order.
        limit: Limit,
        /// The conditions that break it, under the rejected candidate's bindings.
        conditions: Vec<Fact>,
    },
    /// The plan would exceed
    /// [`PlannerOptions::max_plan_length`](crate::options::PlannerOptions::max_plan_length).
    PlanLengthLimit,
}

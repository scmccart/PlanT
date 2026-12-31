//! The planner: [`plan`] is the single entry point for every strategy, and this module holds its
//! outcome types and the search behind [`PlanningStrategy::Backward`]. That search goes backward from
//! a goal toward the initial state exactly as "Backward Regression" in `docs/designs/planner.md`
//! describes — resolve against the initial state, regress through standardized-apart operator
//! schemas, prepending each instantiated step so the final plan is already in execution order. Every
//! piece of search state (the open list, the node sequence counter, the elapsed-time clock) is
//! local to one call, so concurrent calls need no locking.

use std::borrow::Cow;
use std::cell::OnceCell;
use std::cmp::Reverse;
use std::collections::BinaryHeap;
use std::collections::{HashMap, HashSet};
use std::fmt;
use std::time::{Duration, Instant};

use planter_fact_store::State;
use planter_unification::{Constant, Fact, GroundFact, Substitution, Term, Variable, unify_facts};

use crate::cost::Cost;
use crate::forward::{self, Estimate};
use crate::goal::Goal;
use crate::limit::{Limit, LimitBreach, conditions_breach, plan_breach, start_breach};
use crate::options::PlannerOptions;
use crate::plan::{Plan, PlanStep};
use crate::schema::OperatorSchema;
use crate::schema_set::SchemaSet;
use crate::search_event::{RejectionReason, SearchCandidate, SearchEvent, SearchMove};
use crate::strategy::{BackwardSettings, PlanningStrategy, StrategyName};

/// How a bounded planning call ended without producing a plan. Every kind is paired with
/// [`PlanningDiagnostics`] in [`PlanningFailure`] describing how far the search got.
///
/// Exhaustive by design: this is a closed, ADR-governed contract (ADR-0002, ADR-0005); hosts must
/// be able to match completely.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum PlanningFailureKind {
    /// The search finished without reaching a solution node, not even an unground one (see
    /// [`Self::UngroundPlanStep`]).
    ///
    /// Under [`PlanningStrategy::Forward`] and [`PlanningStrategy::ForwardFast`] (ADR-0016), and
    /// under [`PlanningStrategy::Backward`] with
    /// [`BackwardSettings::max_selection_revisits`] unbounded, its default (ADR-0020), the goal has
    /// no plan within [`PlannerOptions::max_plan_length`]. Each record proves its claim.
    /// [`PlanningDiagnostics::plan_length_bound_pruned`] says whether the length limit cut
    /// anything. With `max_selection_revisits` set, it means only that this search found no plan:
    /// one may exist whose last step achieves a condition the search did not try
    /// (docs/designs/planner.md, "Completeness Boundary").
    ///
    /// When the goal's own conditions break a [`Limit`], every strategy answers this at once,
    /// without a search, and [`PlanningFailure::impossible_by`] names the limit. All of this holds
    /// for a model whose limits are true.
    SearchExhausted,
    /// A limit the model states is false: the start facts break it, or a state that the plan found
    /// passes through does. [`PlanningFailure::breach`] says which limit, where, and by which
    /// facts. The plan is not returned, and the search does not go on. Remedy: correct the limit,
    /// the start facts or the operators.
    LimitBroken,
    /// The strategy cannot search this model. [`PlanningFailure::refusal`] names the strategy, the
    /// operator and the reason. No node was created, and a plan may exist.
    ///
    /// A forward strategy refuses an operator with a parameter that none of its preconditions
    /// mentions. Remedy: bind the parameter with a precondition, or name
    /// [`PlanningStrategy::Backward`], which refuses no model.
    StrategyCannotHandleModel,
    /// A forward strategy needed to list one more ground step than
    /// [`PlannerOptions::max_ground_steps`] allows. No node was created, and a plan may exist.
    /// Remedy: raise the limit, model with fewer objects, or name [`PlanningStrategy::Backward`],
    /// which lists no steps.
    GroundStepLimitReached,
    /// [`PlannerOptions::max_iterations`] was reached before a solution node was found.
    IterationLimitReached,
    /// The search needed to create one more node than [`PlannerOptions::max_nodes_created`]
    /// allows. The iteration limit caps the nodes popped and this caps the nodes pushed: a node
    /// that had passed every other check could not be pushed, so
    /// [`PlanningDiagnostics::nodes_created`] equals the limit. The search stops there, inside the
    /// expansion, and does not look through the nodes already created for a solution. Remedy:
    /// raise the limit or remove it for the call, or shrink the search (ADR-0019).
    NodeLimitReached,
    /// [`PlannerOptions::timeout`] elapsed before a solution node was found.
    TimeoutReached,
    /// The caller's [`crate::options::CancellationToken`] was signaled before a solution node was
    /// found. Per ADR-0002, cancellation of a bounded search is an expected outcome, not a
    /// defect: it exits through this failure value like every other bound.
    Cancelled,
    /// The open list emptied with no groundable solution, but at least one solution node was
    /// reached whose steps could not be fully grounded under its final substitution: some
    /// parameter still resolved to a variable rather than a constant. Such a node is skipped like
    /// a pruned branch and the search continues, so a groundable solution found later is still
    /// returned as the plan; this kind is reported only once the search is exhausted.
    /// [`PlanningFailure::ungrounded`] names the schema and offending symbol from the *first*
    /// skipped solution node (lowest `f`, then insertion order). A tripped bound reports its own
    /// kind with no payload, even if a solution node had already been skipped. Its diagnostics
    /// carry the exhaustion-time counters, with that first skipped solution as the closest node:
    /// an empty closest goal set and the solution's own plan length.
    ///
    /// Remedy: pass a ground goal, or give the schema a precondition that binds the parameter
    /// against a state fact.
    ///
    /// Per ADR-0005, this is a residual, caller-reachable outcome of the search — not a defect.
    /// `SchemaSet::create`'s bindable-parameter rule (also ADR-0005) rejects the class of schema
    /// that can *never* ground, but it cannot see the goal a schema is eventually planned
    /// against: a schema that is well-formed under that rule can still resolve a goal condition
    /// to one of the goal's own variables, which nothing then pins to a constant. That residual
    /// case exits through this failure value on the same footing as [`Self::SearchExhausted`] or
    /// a tripped bound, exactly as ADR-0002 requires for every other bounded-search exit.
    UngroundPlanStep,
}

impl fmt::Display for PlanningFailureKind {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        let text = match self {
            Self::SearchExhausted => "search exhausted: no plan found within the given bounds",
            Self::LimitBroken => "a limit the model states is false",
            Self::StrategyCannotHandleModel => "the strategy cannot handle this model",
            Self::GroundStepLimitReached => "ground-step limit reached before the search began",
            Self::IterationLimitReached => "iteration limit reached before a plan was found",
            Self::NodeLimitReached => "created-node limit reached before a plan was found",
            Self::TimeoutReached => "timeout reached before a plan was found",
            Self::Cancelled => "cancelled before a plan was found",
            Self::UngroundPlanStep => {
                "a solution step could not be fully grounded under the final substitution"
            }
        };
        write!(f, "{text}")
    }
}

/// Names the schema and the first offending symbol from a [`PlanningFailureKind::UngroundPlanStep`]
/// failure: in practice always a parameter's display form (e.g. `?to`). The earliest unground
/// step's preconditions are always ground and parameters are checked first, so a fact form (e.g.
/// `visited(?to)`) is unreachable. Private fields plus accessors, matching
/// `schema_set::SchemaValidationError`'s pattern.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct UngroundedStep {
    schema_name: String,
    offending_symbol: String,
}

impl UngroundedStep {
    fn new(schema_name: impl Into<String>, offending_symbol: impl Into<String>) -> Self {
        Self {
            schema_name: schema_name.into(),
            offending_symbol: offending_symbol.into(),
        }
    }

    /// The name of the schema whose step could not be fully grounded.
    #[must_use]
    pub fn schema_name(&self) -> &str {
        &self.schema_name
    }

    /// The display form of the first offending parameter or fact.
    #[must_use]
    pub fn offending_symbol(&self) -> &str {
        &self.offending_symbol
    }
}

/// Why a strategy refused a model ([`PlanningFailureKind::StrategyCannotHandleModel`]): the
/// strategy, the first operator in registration order that it cannot handle, and the reason.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct StrategyRefusal {
    pub(crate) strategy: StrategyName,
    pub(crate) operator: Option<String>,
    pub(crate) reason: RefusalReason,
}

impl StrategyRefusal {
    /// The strategy that refused the model.
    #[must_use]
    pub fn strategy(&self) -> StrategyName {
        self.strategy
    }

    /// The name of the operator the strategy cannot handle, or `None` when it is the goal.
    #[must_use]
    pub fn operator(&self) -> Option<&str> {
        self.operator.as_deref()
    }

    /// What about the operator or the goal the strategy cannot handle.
    #[must_use]
    pub fn reason(&self) -> &RefusalReason {
        &self.reason
    }
}

impl fmt::Display for StrategyRefusal {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "strategy '{}', ", self.strategy)?;
        match &self.operator {
            Some(operator) => write!(f, "operator '{operator}'")?,
            None => f.write_str("the goal")?,
        }
        write!(f, ": {}", self.reason)
    }
}

/// What about an operator or a goal a strategy cannot handle. Later versions may add reasons.
#[derive(Clone, Debug, PartialEq, Eq)]
#[non_exhaustive]
pub enum RefusalReason {
    /// No precondition mentions this parameter, so nothing says which constants a forward search
    /// should try for it. The operator's first such parameter.
    UnboundParameter {
        /// The parameter.
        parameter: Variable,
    },
    /// It compares or computes numbers, which a backward search would have to do before it knows
    /// them.
    Numbers,
}

impl fmt::Display for RefusalReason {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Numbers => f.write_str("it compares or computes numbers"),
            Self::UnboundParameter { parameter } => {
                write!(f, "no precondition binds parameter '{parameter}'")
            }
        }
    }
}

/// Search effort and progress from one planning call, attached to both [`PlanningSuccess`] and
/// [`PlanningFailure`] — nodes-expanded is needed in machine-readable form for successful calls
/// too, not only failed ones.
#[derive(Clone, Debug, PartialEq)]
pub struct PlanningDiagnostics {
    pub(crate) nodes_expanded: u64,
    pub(crate) nodes_created: u64,
    pub(crate) ground_steps: u64,
    pub(crate) elapsed: Duration,
    pub(crate) closest_goal_set: Vec<Fact>,
    pub(crate) closest_partial_plan_length: usize,
    pub(crate) plan_length_bound_pruned: bool,
}

impl PlanningDiagnostics {
    /// How many search nodes were expanded: popped from the open list under the backward strategy,
    /// or had their steps tried under a forward one. A forward strategy does not count a dead end,
    /// a goal state, or a state it reached by a better route.
    #[must_use]
    pub fn nodes_expanded(&self) -> u64 {
        self.nodes_expanded
    }

    /// How many search nodes were pushed onto the open list, the root included. It is at least
    /// [`Self::nodes_expanded`], under the backward strategy it equals the number of
    /// [`SearchEvent::NodeCreated`] events an observer receives, and it never exceeds
    /// [`PlannerOptions::max_nodes_created`]. Zero when the goal already held, because no search
    /// ran, and when a forward strategy failed before it searched.
    #[must_use]
    pub fn nodes_created(&self) -> u64 {
        self.nodes_created
    }

    /// How many ground steps a forward strategy found that could ever apply, which is the number
    /// [`PlannerOptions::max_ground_steps`] limits. The search then leaves out those that cannot
    /// contribute to the goal. Zero under the backward strategy, when the goal already held, and
    /// when the strategy refused the model.
    #[must_use]
    pub fn ground_steps(&self) -> u64 {
        self.ground_steps
    }

    /// Wall-clock time spent in the search loop, measured via the call's configured
    /// [`crate::options::Clock`].
    #[must_use]
    pub fn elapsed(&self) -> Duration {
        self.elapsed
    }

    /// What was still missing where the search came closest. Empty on success; on failure, the
    /// closer this is to the original goal's conditions, the less progress the search made.
    ///
    /// Under the backward strategy it is the open (not-yet-accounted-for) condition set of the best
    /// node seen — lowest heuristic estimate, ties broken by lowest total cost so far. Under a
    /// forward strategy it is the goal conditions that no fact of the closest state matches, each
    /// taken on its own; it can then be empty on a failure, when every condition matches a fact and
    /// no one binding serves them all. The closest state is the expanded one with the fewest such
    /// conditions, the earliest on a tie, or the start state when none was expanded. Reported in the canonical condition
    /// order (see `compare_conditions`), so two goal orders' diagnostics compare identical even
    /// though the returned plan and cost already did.
    #[must_use]
    pub fn closest_goal_set(&self) -> &[Fact] {
        &self.closest_goal_set
    }

    /// The number of steps in the partial plan built for the node [`Self::closest_goal_set`] was
    /// taken from. On success, [`Self::closest_goal_set`] is empty (the solution node's open set
    /// is empty by definition) and this instead reports the returned plan's own step count — the
    /// solution node is, trivially, the best node the search reached.
    #[must_use]
    pub fn closest_partial_plan_length(&self) -> usize {
        self.closest_partial_plan_length
    }

    /// Whether any search branch was cut short by [`PlannerOptions::max_plan_length`]. When
    /// `true` alongside [`PlanningFailureKind::SearchExhausted`], exhaustion may be an artifact of
    /// the length cap rather than of the search space itself.
    #[must_use]
    pub fn plan_length_bound_pruned(&self) -> bool {
        self.plan_length_bound_pruned
    }
}

/// The failure side of a planning call: which [`PlanningFailureKind`] ended the search without a
/// plan, plus [`PlanningDiagnostics`] describing how far it got.
#[derive(Clone, Debug, PartialEq)]
pub struct PlanningFailure {
    pub(crate) kind: PlanningFailureKind,
    pub(crate) diagnostics: PlanningDiagnostics,
    // Populated only for `PlanningFailureKind::UngroundPlanStep`; `None` for every other kind.
    // Boxed because it is present for one failure kind only, and unboxed it would make every
    // `Result` that `plan` returns as large as its largest failure.
    pub(crate) ungrounded: Option<Box<UngroundedStep>>,
    // The same, for `PlanningFailureKind::StrategyCannotHandleModel`.
    pub(crate) refusal: Option<Box<StrategyRefusal>>,
    // The same, for `PlanningFailureKind::LimitBroken`.
    pub(crate) breach: Option<Box<LimitBreach>>,
    // The limit a goal breaks, for a `PlanningFailureKind::SearchExhausted` that ran no search.
    pub(crate) impossible_by: Option<Box<Limit>>,
}

impl PlanningFailure {
    pub(crate) fn new(kind: PlanningFailureKind, diagnostics: PlanningDiagnostics) -> Self {
        Self {
            kind,
            diagnostics,
            ungrounded: None,
            refusal: None,
            breach: None,
            impossible_by: None,
        }
    }

    // A failure of a call that ran no search: the start state is the closest one, and what it lacks
    // is each goal condition that no fact of it matches.
    pub(crate) fn before_search(
        kind: PlanningFailureKind,
        initial_state: &State,
        goal: &Goal,
        ground_steps: u64,
        options: &PlannerOptions,
        start: Instant,
    ) -> Self {
        let mut closest_goal_set: Vec<Fact> =
            goal.unmet_conditions(initial_state).cloned().collect();
        closest_goal_set.sort_by(compare_conditions);
        Self::new(
            kind,
            PlanningDiagnostics {
                nodes_expanded: 0,
                nodes_created: 0,
                ground_steps,
                elapsed: options.clock().now().duration_since(start),
                closest_goal_set,
                closest_partial_plan_length: 0,
                plan_length_bound_pruned: false,
            },
        )
    }

    /// Which kind of failure ended the search.
    #[must_use]
    pub fn kind(&self) -> PlanningFailureKind {
        self.kind
    }

    /// How far the search got before failing.
    #[must_use]
    pub fn diagnostics(&self) -> &PlanningDiagnostics {
        &self.diagnostics
    }

    /// The schema and symbol that failed to ground, when [`Self::kind`] is
    /// [`PlanningFailureKind::UngroundPlanStep`]. `None` for every other kind.
    #[must_use]
    pub fn ungrounded(&self) -> Option<&UngroundedStep> {
        self.ungrounded.as_deref()
    }

    /// Why the strategy refused the model, when [`Self::kind`] is
    /// [`PlanningFailureKind::StrategyCannotHandleModel`]. `None` for every other kind.
    #[must_use]
    pub fn refusal(&self) -> Option<&StrategyRefusal> {
        self.refusal.as_deref()
    }

    /// The limit that turned out to be false, and where, when [`Self::kind`] is
    /// [`PlanningFailureKind::LimitBroken`]. `None` for every other kind.
    #[must_use]
    pub fn breach(&self) -> Option<&LimitBreach> {
        self.breach.as_deref()
    }

    /// The limit that the goal's own conditions break, when that is why [`Self::kind`] is
    /// [`PlanningFailureKind::SearchExhausted`]. `None` when a search gave that answer, and for
    /// every other kind.
    #[must_use]
    pub fn impossible_by(&self) -> Option<&Limit> {
        self.impossible_by.as_deref()
    }
}

impl fmt::Display for PlanningFailure {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(
            f,
            "{} (nodes expanded: {})",
            self.kind, self.diagnostics.nodes_expanded
        )?;
        if let Some(ungrounded) = &self.ungrounded {
            write!(
                f,
                " [schema '{}', symbol '{}']",
                ungrounded.schema_name(),
                ungrounded.offending_symbol()
            )?;
        }
        if let Some(refusal) = &self.refusal {
            write!(f, " [{refusal}]")?;
        }
        if let Some(breach) = &self.breach {
            write!(f, " [{breach}]")?;
        }
        if let Some(limit) = &self.impossible_by {
            write!(f, " [the goal breaks '{limit}']")?;
        }
        Ok(())
    }
}

impl std::error::Error for PlanningFailure {}

/// The success side of a planning call: the ground [`Plan`] found, plus [`PlanningDiagnostics`]
/// describing how much search it took to find it. Diagnostics travel alongside the plan rather
/// than on it, keeping [`Plan`]'s structural equality about the plan itself — same steps, same
/// goal, same cost — untainted by how hard the search worked to produce it.
#[derive(Clone, Debug, PartialEq)]
pub struct PlanningSuccess {
    pub(crate) plan: Plan,
    pub(crate) diagnostics: PlanningDiagnostics,
}

impl PlanningSuccess {
    /// The ground plan found.
    #[must_use]
    pub fn plan(&self) -> &Plan {
        &self.plan
    }

    /// How much search it took to find [`Self::plan`].
    #[must_use]
    pub fn diagnostics(&self) -> &PlanningDiagnostics {
        &self.diagnostics
    }
}

// --- internal search machinery (openspec/changes/archive/2026-08-03-rust-port/design.md, "Internal search machinery") ---

// The options of a call that runs the backward strategy, with that strategy's settings beside them.
// Only `plan` builds one, from the strategy it matched on, so the search never has to ask which
// strategy it is running. It stands in for the options wherever only those are needed.
#[derive(Clone, Copy)]
struct BackwardOptions<'a> {
    call: &'a PlannerOptions,
    settings: &'a BackwardSettings,
}

impl std::ops::Deref for BackwardOptions<'_> {
    type Target = PlannerOptions;

    fn deref(&self) -> &PlannerOptions {
        self.call
    }
}

// One node in the regressive A* search: the conditions not yet accounted for (`open`), the
// conditions already resolved directly against the initial state (`protected`), the substitution
// accumulated so far, the pending plan of standardized-apart operator instances in execution
// order, the accumulated cost `g`, and a FIFO sequence number.
//
// `open` and `protected` hold conditions unsubstituted — θ is applied at match/clobber-check time,
// not stored into the condition itself. `plan` holds each regress move's standardized-apart
// `OperatorSchema` directly: it already carries everything a step needs short of the final
// grounding solution extraction performs. `sequence` breaks ties between nodes with equal
// `f = g + h` in the open list, making search order — and therefore the returned plan —
// deterministic for identical inputs.
//
// Deliberately, this struct carries no `Nogood` field. A branch's
// pending nogoods (ADR-0009; docs/designs/planner.md's "The Clobber Check") live instead in
// `Search::nogood_ledger`, an O(1) side table keyed by `sequence` — see that field's doc comment
// for the lookup cost and for why the ledger exists at all. `SearchNode` is moved by value on
// every `BinaryHeap` sift (it sits inline inside every `HeapEntry` the heap reorders), so its own
// size multiplies by however many nodes are live on the heap at once. A plain 24-byte `Vec<Nogood>`
// field here measurably slowed no-constraint workloads; smaller inline representations gave
// inconclusive results under this environment's measurement drift (see ADR-0009 for the figures).
// Keeping the nogoods out of `SearchNode` removes the question rather than resolving it, which is
// why no `Nogood`-carrying field lives here at all, regardless of how compactly it could be
// represented.
#[derive(Clone)]
struct SearchNode {
    open: Vec<Fact>,
    protected: Vec<Fact>,
    theta: Substitution,
    plan: Vec<OperatorSchema>,
    g: f64,
    sequence: u64,
    // How many moves on the path from the root were made for an alternative (ADR-0020).
    revisits: u64,
}

// `f` and `sequence` alone, so the heap can order without cloning/inspecting the whole node.
#[derive(Clone, Copy, Debug)]
struct HeapKey {
    f: f64,
    sequence: u64,
}

impl PartialEq for HeapKey {
    fn eq(&self, other: &Self) -> bool {
        self.f.total_cmp(&other.f) == std::cmp::Ordering::Equal && self.sequence == other.sequence
    }
}

impl Eq for HeapKey {}

impl PartialOrd for HeapKey {
    fn partial_cmp(&self, other: &Self) -> Option<std::cmp::Ordering> {
        Some(self.cmp(other))
    }
}

impl Ord for HeapKey {
    // Min by `f` (via `total_cmp`, since search costs are never `NaN`), FIFO among equal `f` via
    // `sequence` — matching the .NET `PriorityQueue<SearchNode, (double F, long Sequence)>` tuple
    // comparison exactly.
    fn cmp(&self, other: &Self) -> std::cmp::Ordering {
        self.f
            .total_cmp(&other.f)
            .then(self.sequence.cmp(&other.sequence))
    }
}

// Bundles a node with its heap key so `BinaryHeap<Reverse<HeapEntry>>` (a min-heap over `HeapKey`)
// can carry the node payload along without a separate lookup table.
struct HeapEntry {
    key: HeapKey,
    node: SearchNode,
}

impl PartialEq for HeapEntry {
    fn eq(&self, other: &Self) -> bool {
        self.key == other.key
    }
}

impl Eq for HeapEntry {}

impl PartialOrd for HeapEntry {
    fn partial_cmp(&self, other: &Self) -> Option<std::cmp::Ordering> {
        Some(self.cmp(other))
    }
}

impl Ord for HeapEntry {
    fn cmp(&self, other: &Self) -> std::cmp::Ordering {
        self.key.cmp(&other.key)
    }
}

// Where a pushed node came from, for the observer. Built only when there is one.
struct Origin {
    parent: u64,
    r#move: SearchMove,
}

// Every piece of mutable search state threaded through the loop, gathered so `consider` (called
// from both the resolve and regress branches) has one thing to update.
struct Search {
    heap: BinaryHeap<Reverse<HeapEntry>>,
    sequence: u64,
    nodes_expanded: u64,
    plan_length_bound_pruned: bool,
    // Diagnostics track the best node seen so far — lowest heuristic estimate, ties broken by
    // lowest f — across every node ever pushed, root included, so a bound trip still reports how
    // close the search got.
    best_open: Vec<Fact>,
    best_plan_length: usize,
    best_h: f64,
    best_f: f64,
    // ADR-0009's `Nogood`s, keyed by the `SearchNode::sequence` that carries them, rather than a
    // field on `SearchNode` itself (see that struct's doc comment for the measured reason).
    // `HashMap`, not a flat `Vec`, so a lookup is O(1) rather than O(ledger size): a linear scan
    // would make every expansion on a constraint-recording search cost O(nodes ever pushed with a
    // pending nogood), quadratic overall as that count grows — measured as a real cost, not a
    // theoretical one (the release differential-fuzz run visibly slowed with the `Vec` version).
    // `HashMap::new()` does not allocate, so the overwhelmingly common case (rule 6, "no
    // constraint, no change") leaves this at its empty, zero-allocation state for the whole
    // search. `take_nogoods` removes an entry the one time its node is popped from the open list
    // (a node is popped exactly once — the main loop either extracts it as a solution or expands
    // it, never both, and never twice), which keeps the map's live size bounded by nodes currently
    // ON the heap with a pending nogood, not every node ever pushed. `nogoods_for` (a
    // non-removing, read-only lookup) exists only for tests that need to inspect what a move
    // recorded without consuming it.
    nogood_ledger: HashMap<u64, Vec<Nogood>>,
    // The running pass's limit on `SearchNode::revisits`; `None` means no limit.
    revisit_limit: Option<u64>,
    // Whether that limit has kept the running pass from trying an alternative.
    withheld: bool,
}

// One pass of the search (design "Preferred Conditions and Alternatives").
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
struct Pass {
    revisit_limit: Option<u64>,
    // The iterations the pass may use; `None`, for the last pass only, means all that are left.
    share: Option<u64>,
}

// How a pass ended.
enum PassEnd {
    // With the call's result: a plan, or a bound that spans the call.
    Returned(Box<Result<PlanningSuccess, PlanningFailure>>),
    // Its open list is empty.
    Emptied,
    // It has used its share, and its open list is not empty.
    OutOfShare,
}

// The first pass's least share, unless the whole cap is smaller. It makes certain that a call with
// a cap of this or less gives the first pass every iteration it would have had alone.
const FIRST_PASS_MINIMUM: u64 = 1_000;

// The iteration cap that a call without one divides between its early passes. Without it, a first
// pass that never ends would keep the others from starting.
const SHARED_CAP_WHEN_UNBOUNDED: u64 = 20_000;

// The passes of a call, in order.
fn passes(options: &BackwardOptions) -> Vec<Pass> {
    let cap = options
        .max_iterations()
        .unwrap_or(SHARED_CAP_WHEN_UNBOUNDED);
    let quarter = cap / 4;
    let last = options.settings.max_selection_revisits();
    let mut passes: Vec<Pass> = [
        (0, quarter.max(FIRST_PASS_MINIMUM.min(cap))),
        (1, quarter),
        (2, quarter),
    ]
    .into_iter()
    .filter(|&(limit, share)| last.is_none_or(|last| limit < last) && (limit == 0 || share > 0))
    .map(|(limit, share)| Pass {
        revisit_limit: Some(limit),
        share: Some(share),
    })
    .collect();
    passes.push(Pass {
        revisit_limit: last,
        share: None,
    });
    passes
}

impl Search {
    fn next_sequence(&mut self) -> u64 {
        let sequence = self.sequence;
        self.sequence += 1;
        sequence
    }

    // The push checkpoint (design "Performance Controls"): run before every push, the root's
    // included, and only once the node has passed every other check. `sequence` is the number of
    // nodes created so far, so the count never exceeds the limit and a rejected candidate never
    // trips it.
    fn check_node_limit(&self, options: &PlannerOptions) -> Result<(), PlanningFailureKind> {
        match options.max_nodes_created() {
            Some(limit) if self.sequence >= limit => Err(PlanningFailureKind::NodeLimitReached),
            _ => Ok(()),
        }
    }

    // Records `sequence`'s pending nogoods, if any — a no-op for the empty case, so a problem that
    // never records a constraint never inserts into the map at all (rule 6).
    fn record_nogoods(&mut self, sequence: u64, nogoods: Vec<Nogood>) {
        if !nogoods.is_empty() {
            self.nogood_ledger.insert(sequence, nogoods);
        }
    }

    // Removes and returns the nogoods carried by the node with this sequence number, or an empty
    // `Vec` if it never recorded any — which is every node's answer on a problem that never
    // records a constraint, making this a single `HashMap` probe that finds nothing in the
    // overwhelmingly common case. Called exactly once per node, at the point the main loop pops it
    // (whether it is then extracted as a solution or expanded) — see the field's doc comment for
    // why removing here keeps the map's live size bounded.
    fn take_nogoods(&mut self, sequence: u64) -> Vec<Nogood> {
        self.nogood_ledger.remove(&sequence).unwrap_or_default()
    }

    // A non-removing, read-only lookup for tests that need to inspect what a move recorded on a
    // child without consuming the entry the way `take_nogoods` does. Production code never calls
    // this — every node's nogoods are read exactly once, via `take_nogoods`, when it is popped.
    #[cfg(test)]
    fn nogoods_for(&self, sequence: u64) -> &[Nogood] {
        self.nogood_ledger.get(&sequence).map_or(&[], Vec::as_slice)
    }

    // Pushes `node`, then tells the observer, if any. `origin` is `None` for the root and whenever
    // nothing observes the search.
    #[allow(clippy::float_cmp)] // mirrors the C# `h == bestH` tie-break exactly; heuristics never
    // produce NaN (documented host contract), so exact comparison is meaningful here.
    fn consider(
        &mut self,
        node: SearchNode,
        options: &BackwardOptions,
        initial_state: &State,
        origin: Option<Origin>,
    ) {
        let h = options.settings.heuristic()(&node.open, &node.theta, initial_state);
        let f = node.g + h;

        if h < self.best_h || (h == self.best_h && f < self.best_f) {
            self.best_h = h;
            self.best_f = f;
            self.best_open.clone_from(&node.open);
            self.best_plan_length = node.plan.len();
        }

        let key = HeapKey {
            f,
            sequence: node.sequence,
        };
        // The push takes the node, so its event is built first and delivered after.
        let created = options.observer().map(|observer| {
            let (parent, r#move) = origin.map(|o| (o.parent, o.r#move)).unzip();
            let event = SearchEvent::NodeCreated {
                node: node.sequence,
                parent,
                r#move,
                open: apply_all(&node.open, &node.theta),
                g: node.g,
                h,
                plan_length: node.plan.len(),
            };
            (observer, event)
        });
        self.heap.push(Reverse(HeapEntry { key, node }));
        if let Some((observer, event)) = created {
            observer(&event);
        }
    }

    fn diagnostics(&self, elapsed: Duration) -> PlanningDiagnostics {
        // Design "Diagnostics do not leak goal order": sorted into the canonical order at the
        // one reporting boundary, so two goal orders' `closest_goal_set` compare
        // element-for-element identical even though `best_open` was recorded unsorted.
        let mut closest_goal_set = self.best_open.clone();
        closest_goal_set.sort_by(compare_conditions);

        PlanningDiagnostics {
            nodes_expanded: self.nodes_expanded,
            nodes_created: self.sequence,
            ground_steps: 0,
            elapsed,
            closest_goal_set,
            closest_partial_plan_length: self.best_plan_length,
            plan_length_bound_pruned: self.plan_length_bound_pruned,
        }
    }
}

// Builds and delivers one event, only when there is an observer: `event` is never called otherwise,
// so an unobserved search applies no substitution and allocates nothing for events.
fn observe(options: &PlannerOptions, event: impl FnOnce() -> SearchEvent) {
    if let Some(observer) = options.observer() {
        observer(&event());
    }
}

fn apply_all<'a>(facts: impl IntoIterator<Item = &'a Fact>, theta: &Substitution) -> Vec<Fact> {
    facts
        .into_iter()
        .map(|fact| theta.apply_fact(fact))
        .collect()
}

/// Searches for a plan achieving `goal` from `initial_state` using `schemas`. Returns a
/// `Result` whose success side carries the ground [`Plan`] plus [`PlanningDiagnostics`], and
/// whose failure side carries the [`PlanningFailureKind`] plus the same diagnostics shape.
/// "No plan found" is always a returned value, never a panic.
///
/// A free function: every piece of search state is local to this call, so concurrent calls need
/// no locking.
///
/// [`PlannerOptions::observer`], when set, receives an event for each thing the search does.
///
/// # Errors
///
/// Returns [`PlanningFailure`] when the search is cancelled ([`PlanningFailureKind::Cancelled`]),
/// exceeds [`PlannerOptions::max_iterations`]
/// ([`PlanningFailureKind::IterationLimitReached`]), exceeds [`PlannerOptions::timeout`]
/// ([`PlanningFailureKind::TimeoutReached`]), or exhausts the open list with no solution found
/// ([`PlanningFailureKind::SearchExhausted`]) or with only unground solutions found
/// ([`PlanningFailureKind::UngroundPlanStep`]). A model that states a false limit can end in
/// [`PlanningFailureKind::LimitBroken`].
#[must_use = "a planning call's result must be inspected: a failure is a normal, silent-by-default outcome"]
pub fn plan(
    initial_state: &State,
    schemas: &SchemaSet,
    goal: &Goal,
    options: &PlannerOptions,
) -> Result<PlanningSuccess, PlanningFailure> {
    let start = options.clock().now();
    let limits = schemas.limits();
    let unsearched =
        |kind| PlanningFailure::before_search(kind, initial_state, goal, 0, options, start);

    // Before the goal, so that a false limit is not passed over because the goal happens to hold.
    if let Some(breach) = start_breach(limits, initial_state) {
        let mut failure = unsearched(PlanningFailureKind::LimitBroken);
        failure.breach = Some(Box::new(breach));
        return Err(failure);
    }

    // Goal-already-satisfied fast path: an empty plan, trivially.
    if goal.is_satisfied_by(initial_state).is_some() {
        let diagnostics = PlanningDiagnostics {
            nodes_expanded: 0,
            nodes_created: 0,
            ground_steps: 0,
            elapsed: options.clock().now().duration_since(start),
            closest_goal_set: Vec::new(),
            closest_partial_plan_length: 0,
            plan_length_bound_pruned: false,
        };
        return Ok(PlanningSuccess {
            plan: Plan::new(Vec::new(), goal.clone(), Cost::ZERO),
            diagnostics,
        });
    }

    if let Some((limit, _)) =
        conditions_breach(limits, goal.conditions().iter(), &Substitution::EMPTY)
    {
        let mut failure = unsearched(PlanningFailureKind::SearchExhausted);
        failure.impossible_by = Some(Box::new(limit.clone()));
        return Err(failure);
    }

    let success = match options.strategy() {
        PlanningStrategy::Forward => {
            forward::plan(initial_state, schemas, goal, options, Estimate::Max, start)
        }
        PlanningStrategy::ForwardFast => {
            forward::plan(initial_state, schemas, goal, options, Estimate::Sum, start)
        }
        PlanningStrategy::Backward(settings) => {
            let options = BackwardOptions {
                call: options,
                settings,
            };
            plan_backward(initial_state, schemas, goal, &options, start)
        }
    }?;

    // A plan that breaks a limit shows the limit to be false, so the model contradicts itself. The
    // host is told, and nothing is returned.
    match plan_breach(limits, initial_state, success.plan.steps()) {
        None => Ok(success),
        Some(breach) => {
            let mut failure =
                PlanningFailure::new(PlanningFailureKind::LimitBroken, success.diagnostics);
            failure.breach = Some(Box::new(breach));
            Err(failure)
        }
    }
}

// The first operator in registration order that compares or computes numbers, or else the goal when
// it compares them.
pub(crate) fn refuse_numbers(
    schemas: &[OperatorSchema],
    goal: &Goal,
    strategy: StrategyName,
) -> Option<StrategyRefusal> {
    let operator = schemas
        .iter()
        .find(|schema| schema.computes() || !schema.comparisons().is_empty())
        .map(|schema| schema.name().to_string());
    (operator.is_some() || !goal.comparisons().is_empty()).then_some(StrategyRefusal {
        strategy,
        operator,
        reason: RefusalReason::Numbers,
    })
}

// The search of the backward strategy, from the goal, for a goal that does not already hold.
fn plan_backward(
    initial_state: &State,
    schemas: &SchemaSet,
    goal: &Goal,
    options: &BackwardOptions,
    start: Instant,
) -> Result<PlanningSuccess, PlanningFailure> {
    if let Some(refusal) = refuse_numbers(schemas.schemas(), goal, StrategyName::Backward) {
        let kind = PlanningFailureKind::StrategyCannotHandleModel;
        let mut failure =
            PlanningFailure::before_search(kind, initial_state, goal, 0, options.call, start);
        failure.refusal = Some(Box::new(refusal));
        return Err(failure);
    }

    // The candidate-count buckets are one O(n) pass each, computed once for the whole search:
    // fewest-candidates-first condition selection is an upper-bound estimate, not an exact
    // unification count. `SelectionTables` additionally carries the `needs`/`supplies`/
    // `destroys` relations the consumer-first and destroyers-first tie-breaks read — built
    // lazily, at most once per call, the first time a tie-break actually needs them (see
    // `SelectionTables`'s doc comment).
    let tables = build_selection_tables(initial_state, schemas);

    let mut search = Search {
        heap: BinaryHeap::new(),
        sequence: 0,
        nodes_expanded: 0,
        plan_length_bound_pruned: false,
        best_open: goal.conditions().to_vec(),
        best_plan_length: 0,
        best_h: f64::INFINITY,
        best_f: f64::INFINITY,
        nogood_ledger: HashMap::new(),
        revisit_limit: None,
        withheld: false,
    };
    // The first solution node that failed to ground, with its plan length, reported only if the
    // search exhausts.
    let mut first_ungrounded: Option<(UngroundedStep, usize)> = None;

    for (index, pass) in passes(options).into_iter().enumerate() {
        let end = run_pass(
            pass,
            index > 0,
            initial_state,
            schemas,
            goal,
            options,
            &tables,
            &mut search,
            &mut first_ungrounded,
            start,
        );
        match end {
            PassEnd::Returned(outcome) => return *outcome,
            // It withheld nothing, so a wider pass would only repeat it.
            PassEnd::Emptied if !search.withheld => break,
            PassEnd::Emptied | PassEnd::OutOfShare => {}
        }
    }

    // Exhaustion. The last pass has no share to run out of, so the open list is empty.
    Err(match first_ungrounded {
        // Exhaustion's counters, but the closest node is the skipped solution itself: an empty
        // goal set and that solution's own plan length.
        Some((ungrounded, plan_length)) => {
            let mut failure = make_failure(
                PlanningFailureKind::UngroundPlanStep,
                &search,
                options,
                start,
            );
            failure.diagnostics.closest_goal_set = Vec::new();
            failure.diagnostics.closest_partial_plan_length = plan_length;
            failure.ungrounded = Some(Box::new(ungrounded));
            failure
        }
        None => make_failure(
            PlanningFailureKind::SearchExhausted,
            &search,
            options,
            start,
        ),
    })
}

// One pass: a search from a new root with an empty open list. The counts, the sequence numbers and
// the best node in `search`, and `first_ungrounded`, carry on from the pass before.
#[allow(clippy::too_many_arguments)] // see `regress_move`'s identical justification.
#[allow(clippy::too_many_lines)] // one loop, read top to bottom: the order of its steps and events
// is the contract.
fn run_pass(
    pass: Pass,
    announce: bool,
    initial_state: &State,
    schemas: &SchemaSet,
    goal: &Goal,
    options: &BackwardOptions,
    tables: &SelectionTables,
    search: &mut Search,
    first_ungrounded: &mut Option<(UngroundedStep, usize)>,
    start: Instant,
) -> PassEnd {
    let returned = |outcome| PassEnd::Returned(Box::new(outcome));
    search.heap.clear();
    search.nogood_ledger.clear();
    search.revisit_limit = pass.revisit_limit;
    search.withheld = false;
    let started_at = search.nodes_expanded;

    // The push checkpoint covers the root too: a limit of zero fails here, before any event and
    // before the first bound check, so it is reported even when the call is already cancelled.
    if let Err(kind) = search.check_node_limit(options) {
        return returned(Err(make_failure(kind, search, options, start)));
    }
    if announce {
        observe(options, || {
            let left = options.max_iterations().map(|cap| cap - started_at);
            SearchEvent::PassStarted {
                max_revisits: pass.revisit_limit,
                iterations: match (pass.share, left) {
                    (Some(share), Some(left)) => Some(share.min(left)),
                    (share, left) => share.or(left),
                },
            }
        });
    }
    let root = SearchNode {
        open: goal.conditions().to_vec(),
        protected: Vec::new(),
        theta: Substitution::EMPTY,
        plan: Vec::new(),
        g: 0.0,
        sequence: search.next_sequence(),
        revisits: 0,
    };
    search.consider(root, options, initial_state, None);

    loop {
        // Bound checkpoints at the top of every iteration, pinned order: cancellation →
        // iterations → timeout (clock consulted only when a timeout is set) → an empty open list →
        // the pass's share.
        if let Some(failure) = check_bounds(search, options, start) {
            return returned(Err(failure));
        }
        let share_used = pass
            .share
            .is_some_and(|share| search.nodes_expanded - started_at >= share);
        if share_used && !search.heap.is_empty() {
            return PassEnd::OutOfShare;
        }
        let Some(Reverse(entry)) = search.heap.pop() else {
            return PassEnd::Emptied;
        };
        let node = entry.node;
        search.nodes_expanded += 1;
        let id = node.sequence;
        observe(options, || SearchEvent::NodeExpanded { node: id });
        // A node is popped exactly once — this is the single point that reads (and removes) its
        // nogoods, whichever way it is about to be processed below.
        let node_nogoods = search.take_nogoods(node.sequence);

        if node.open.is_empty() {
            match extract_solution(&node, goal, initial_state, &node_nogoods) {
                Ok(solution) => {
                    observe(options, || SearchEvent::SolutionAccepted { node: id });
                    // A solution node's own diagnostics: the open (goal) set is empty by
                    // definition, and the closest partial plan length is the solution's own step
                    // count.
                    let diagnostics = PlanningDiagnostics {
                        nodes_expanded: search.nodes_expanded,
                        nodes_created: search.sequence,
                        ground_steps: 0,
                        elapsed: options.clock().now().duration_since(start),
                        closest_goal_set: Vec::new(),
                        closest_partial_plan_length: node.plan.len(),
                        plan_length_bound_pruned: search.plan_length_bound_pruned,
                    };
                    return returned(Ok(PlanningSuccess {
                        plan: solution,
                        diagnostics,
                    }));
                }
                // Per ADR-0005's amended Decision 2, an unground solution is skipped like a
                // pruned branch: a groundable solution may still follow. Only the first is kept
                // (lowest f, then insertion order), for reporting if the search exhausts.
                Err(ungrounded) => {
                    observe(options, || SearchEvent::SolutionSkipped {
                        node: id,
                        ungrounded: ungrounded.clone(),
                    });
                    first_ungrounded.get_or_insert((ungrounded, node.plan.len()));
                    continue;
                }
            }
        }

        // A bound that trips inside the expansion ends the call there. The node being expanded
        // is already counted, the nodes created so far stay counted, and the open list is not
        // searched for a solution node.
        if let Err(kind) = expand_node(
            &node,
            initial_state,
            schemas,
            options,
            tables,
            search,
            &node_nogoods,
            start,
        ) {
            return returned(Err(make_failure(kind, search, options, start)));
        }
    }
}

// The checkpoint inside an expansion (design "Performance Controls"): cancellation, then the
// timeout, with the clock read only when a timeout is set. It runs before each condition is
// selected and before each candidate is examined, so a tripped bound ends the call within the work
// of one candidate and no event follows it. The iteration cap is not rechecked here, because the
// count of pops cannot change inside an expansion.
pub(crate) fn check_candidate(
    options: &PlannerOptions,
    start: Instant,
) -> Result<(), PlanningFailureKind> {
    if options.cancellation().is_cancelled() {
        return Err(PlanningFailureKind::Cancelled);
    }
    if let Some(timeout) = options.timeout() {
        if options.clock().now().duration_since(start) >= timeout {
            return Err(PlanningFailureKind::TimeoutReached);
        }
    }
    Ok(())
}

// Bound checkpoints, pinned order: cancellation → iterations → timeout (clock consulted only when
// a timeout is set) → exhaustion (handled by the caller once the heap is popped).
fn check_bounds(
    search: &Search,
    options: &PlannerOptions,
    start: Instant,
) -> Option<PlanningFailure> {
    if options.cancellation().is_cancelled() {
        return Some(make_failure(
            PlanningFailureKind::Cancelled,
            search,
            options,
            start,
        ));
    }

    if let Some(max_iterations) = options.max_iterations() {
        if search.nodes_expanded >= max_iterations {
            return Some(make_failure(
                PlanningFailureKind::IterationLimitReached,
                search,
                options,
                start,
            ));
        }
    }

    if let Some(timeout) = options.timeout() {
        if options.clock().now().duration_since(start) >= timeout {
            return Some(make_failure(
                PlanningFailureKind::TimeoutReached,
                search,
                options,
                start,
            ));
        }
    }

    None
}

fn make_failure(
    kind: PlanningFailureKind,
    search: &Search,
    options: &PlannerOptions,
    start: Instant,
) -> PlanningFailure {
    PlanningFailure::new(
        kind,
        search.diagnostics(options.clock().now().duration_since(start)),
    )
}

// One node's expansion: select the preferred open condition(s) — one by default (the
// consumer-first rule), every tied-best one when `BackwardSettings::branch_over_tied_conditions` is
// set — then branch each on both the RESOLVE move (against the initial state) and the REGRESS move
// (through every schema), pushing every legal child onto `search`'s open list. Then, unless the
// pass's revisit limit forbids it, regress every other open condition as an alternative, in
// canonical order (ADR-0020). An alternative has no RESOLVE move: resolving fixes no step order,
// so resolving the preferred condition first loses nothing.
//
// Returns the bound that tripped inside the expansion, if one did: cancellation or the timeout at
// the checkpoint before a condition or a candidate, or the created-node limit at a push.
#[allow(clippy::too_many_arguments)] // see `regress_move`'s identical justification: each
// parameter is a genuinely independent piece of call-local search state.
fn expand_node(
    node: &SearchNode,
    initial_state: &State,
    schemas: &SchemaSet,
    options: &BackwardOptions,
    tables: &SelectionTables,
    search: &mut Search,
    existing_nogoods: &[Nogood],
    start: Instant,
) -> Result<(), PlanningFailureKind> {
    // The conditions to work on, as positions in `node.open`: the preferred ones first.
    let mut conditions = select_conditions(
        &node.open,
        tables,
        options.settings.branch_over_tied_conditions(),
    );
    let preferred_count = conditions.len();
    if preferred_count < node.open.len() {
        if search
            .revisit_limit
            .is_some_and(|limit| node.revisits >= limit)
        {
            search.withheld = true;
        } else {
            let alternatives: Vec<usize> = canonical_indices(&node.open, 0)
                .into_iter()
                .filter(|index| !conditions.contains(index))
                .collect();
            conditions.extend(alternatives);
        }
    }

    for (position, &condition_index) in conditions.iter().enumerate() {
        check_candidate(options, start)?;
        let alternative = position >= preferred_count;
        let condition = node.open[condition_index].clone();

        observe(options, || SearchEvent::ConditionSelected {
            node: node.sequence,
            condition: node.theta.apply_fact(&condition),
            alternative,
        });
        // No operator adds it, so it has no regress move. Stopping before the copies below keeps a
        // node with thousands of such conditions linear.
        if alternative
            && !tables
                .add_effect_buckets
                .contains_key(&condition_key(&condition))
        {
            continue;
        }
        let mut open_without_condition = node.open.clone();
        open_without_condition.remove(condition_index);

        // The skip rule: regressing a condition worked on earlier already gives the branches that
        // would discharge it here. The positions are in `open_without_condition`.
        let keep_only: Vec<usize> = if alternative {
            conditions[..position]
                .iter()
                .map(|&earlier| earlier - usize::from(earlier > condition_index))
                .collect()
        } else {
            resolve_move(
                node,
                &condition,
                &open_without_condition,
                initial_state,
                schemas.limits(),
                options,
                search,
                existing_nogoods,
                start,
            )?;
            Vec::new()
        };
        regress_move(
            node,
            &condition,
            &open_without_condition,
            initial_state,
            schemas,
            options,
            search,
            existing_nogoods,
            start,
            &keep_only,
            node.revisits + u64::from(alternative),
        )?;
    }
    Ok(())
}

// Move 1: RESOLVE against the initial state — the condition moves open → protected. A resolve
// introduces no new nogoods of its own (rule 1 only fires on a regress move's delete list); it
// only ever narrows θ, so rule 2 checks the parent's nogoods alone under the resolve's θ′ (design
// "Expanding a node" step 2). A violated child is not pushed and — critically — consumes no
// sequence number, so the check must run before `search.next_sequence()` is called.
//
// The matches are tried in a specified order (design "Push order" step 2 and "Candidate
// ordering"), because each pushed child takes the next sequence number and sequence numbers break
// `f`-ties: the order decides the plan, the node count, and a failure's closest goal set. The
// host's candidate ordering decides first. It is the one supplied for the call, or else the
// state's default. The canonical condition order, ascending, then orders the facts the host ranks
// equal, and is the whole order when the host has no ordering. `State::matches` promises no order
// for facts its ordering ranks equal (they come out in hash order, seeded per bucket), so the sort
// here is what makes the result a function of the fact set and not of how the state was built.
#[allow(clippy::too_many_arguments)] // see `regress_move`'s identical justification: each
// parameter is a genuinely independent piece of call-local search state.
fn resolve_move(
    node: &SearchNode,
    condition: &Fact,
    open_without_condition: &[Fact],
    initial_state: &State,
    limits: &[Limit],
    options: &BackwardOptions,
    search: &mut Search,
    existing_nogoods: &[Nogood],
    start: Instant,
) -> Result<(), PlanningFailureKind> {
    let host_ordering = options
        .settings
        .candidate_ordering()
        .or_else(|| initial_state.default_ordering());
    // Read unordered and sorted once, here: asking the store for the host's order first would run
    // the host's comparison over the whole bucket and then again in this sort.
    let mut matches: Vec<_> = initial_state
        .matches_unordered(condition, &node.theta)
        .collect();
    // Most resolves have at most one match, which needs no order. Two matches never share a fact
    // and the canonical order ranks no two distinct ground facts equal, so the combined order is
    // total and the sort need not be stable.
    if matches.len() > 1 {
        matches.sort_unstable_by(|a, b| {
            host_ordering
                .map_or(std::cmp::Ordering::Equal, |ordering| {
                    ordering.compare(&a.fact, &b.fact)
                })
                .then_with(|| compare_ground_facts(&a.fact, &b.fact))
        });
    }

    for query_match in matches {
        check_candidate(options, start)?;
        let theta_prime = query_match.bindings;
        // Rule 2 (checking): resolve introduces no new nogoods of its own (rule 1 only fires on a
        // regress move's delete list), so this is just the parent's nogoods walked under the
        // resolve's θ′ (design "Expanding a node" step 2). Short-circuits without calling
        // `check_nogoods` at all when the parent carries none — the overwhelmingly common case
        // (rule 6). A violated child is not pushed and — critically — consumes no sequence
        // number, so the check must run before `search.next_sequence()` is called.
        let pending = if existing_nogoods.is_empty() {
            Vec::new()
        } else {
            match check_nogoods(existing_nogoods.iter().cloned(), &theta_prime) {
                Err(violated) => {
                    observe(options, || SearchEvent::CandidateRejected {
                        node: node.sequence,
                        condition: node.theta.apply_fact(condition),
                        candidate: SearchCandidate::Fact {
                            fact: query_match.fact,
                        },
                        reason: RejectionReason::ViolatesConstraint {
                            fact: theta_prime.apply_fact(&violated.needed),
                        },
                    });
                    continue;
                }
                Ok(pending) => pending,
            }
        };
        if let Some((limit, conditions)) = conditions_breach(
            limits,
            open_without_condition
                .iter()
                .chain(&node.protected)
                .chain([condition]),
            &theta_prime,
        ) {
            observe(options, || SearchEvent::CandidateRejected {
                node: node.sequence,
                condition: node.theta.apply_fact(condition),
                candidate: SearchCandidate::Fact {
                    fact: query_match.fact,
                },
                reason: RejectionReason::BreaksLimit {
                    limit: limit.clone(),
                    conditions,
                },
            });
            continue;
        }
        search.check_node_limit(options)?;
        let mut protected = node.protected.clone();
        protected.push(condition.clone());
        let origin = options.observer().map(|_| Origin {
            parent: node.sequence,
            r#move: SearchMove::Resolved {
                condition: node.theta.apply_fact(condition),
                fact: query_match.fact,
            },
        });
        let sequence = search.next_sequence();
        search.record_nogoods(sequence, pending);
        let child = SearchNode {
            open: open_without_condition.to_vec(),
            protected,
            theta: theta_prime,
            plan: node.plan.clone(),
            g: node.g,
            sequence,
            revisits: node.revisits,
        };
        search.consider(child, options, initial_state, origin);
    }
    Ok(())
}

// Move 2: REGRESS through an operator whose add list achieves the condition. Per ADR-0008 decision
// 1, a regress may discharge every open condition the chosen instance's add list achieves, not
// only the selected one — and, per design D2, every protected condition it re-adds.
// `DischargeWalk` walks the remaining open conditions and then the protected ones, each in
// canonical order, and produces one branch per reachable (substitution, discharged-set) pair, one
// at a time: each branch is a candidate, checked against the bounds before it is examined, and a
// branch the walk has not reached is never built. A partial branch that no completion can save is
// abandoned by the walk and is one candidate, rejected once. Each complete branch is probed
// (decision 2) against `(open − selected − discharged) ∪ (protected − discharged)` under its
// post-discharge substitution —
// which varies by schema, add effect, AND discharge branch now, so it can no longer be hoisted out of
// the inner loops the way the pre-Epic-14 version hoisted it.
#[allow(clippy::too_many_arguments)]
// each parameter is a genuinely independent piece of
// call-local search state (the node, the selected condition, the remaining open conditions, the
// initial state, the schemas, the options, and the mutable search state); bundling them into a
// struct would only relocate this list, not shorten it.
#[allow(clippy::too_many_lines)] // the checks run in a pinned order, each with its own exit and
// event; splitting them would hide that order.
fn regress_move(
    node: &SearchNode,
    condition: &Fact,
    open_without_condition: &[Fact],
    initial_state: &State,
    schemas: &SchemaSet,
    options: &BackwardOptions,
    search: &mut Search,
    existing_nogoods: &[Nogood],
    start: Instant,
    // The skip rule: positions in `open_without_condition` that no branch may discharge.
    keep_only: &[usize],
    child_revisits: u64,
) -> Result<(), PlanningFailureKind> {
    // The canonical-order walk `DischargeWalk` needs is a function of
    // `open_without_condition` alone (design "Expanding a node" step 4.1) — invariant across
    // every (schema, add effect) pair below, so it is computed once per selected condition here
    // rather than re-sorted inside the innermost loop.
    //
    // The walk covers `open − selected` in canonical order, then `protected` in canonical order
    // (design D2/D3). Indices are positions in the two slices taken as one sequence: an index at or
    // past `open_len` names the protected condition at `index − open_len`. Indices, not copies, so
    // the regress does not clone either set per selected condition.
    let open_len = open_without_condition.len();
    let protected = node.protected.as_slice();
    let mut canonical_order = canonical_indices(open_without_condition, 0);
    canonical_order.extend(canonical_indices(protected, open_len));

    // `reason` is lazy for the same reason `observe` is.
    let reject = |schema: &OperatorSchema, reason: &dyn Fn() -> RejectionReason| {
        observe(options, || SearchEvent::CandidateRejected {
            node: node.sequence,
            condition: node.theta.apply_fact(condition),
            candidate: SearchCandidate::Operator {
                operator_name: schema.name().to_string(),
            },
            reason: reason(),
        });
    };

    for schema in schemas.schemas() {
        // standardize_apart ONCE per (node, schema) expansion — every add-list effect below
        // shares this one fresh-variable copy.
        let standardized = schema.standardize_apart();

        for effect in standardized.plain_adds() {
            let Some(theta_prime) = unify_facts(condition, effect, &node.theta) else {
                continue;
            };

            for outcome in DischargeWalk::new(
                &canonical_order,
                &standardized,
                theta_prime,
                open_without_condition,
                protected,
                existing_nogoods,
                keep_only,
            ) {
                check_candidate(options, start)?;
                let branch = match outcome {
                    WalkOutcome::Complete(branch) => branch,
                    WalkOutcome::Abandoned(abandoned) => {
                        reject(schema, &|| abandoned.reason());
                        continue;
                    }
                };
                // `branch.discharged` is at most a handful of indices (one per remaining open or
                // protected condition this instance's add list achieves) — a linear `contains` scan over
                // the `Vec` the walk already built is cheaper here than hashing
                // into a fresh `HashSet` for a set this small, and containment doesn't care about
                // order, so this is behavior-identical to the `HashSet` it replaces.
                //
                // The open conditions this instance did NOT discharge — `open − selected −
                // discharged`, by original position so a duplicate fact in `open` is not
                // over-removed.
                let kept: Vec<Fact> = open_without_condition
                    .iter()
                    .enumerate()
                    .filter(|(index, _)| !branch.discharged.contains(index))
                    .map(|(_, fact)| fact.clone())
                    .collect();
                // The protected conditions this instance did not re-add (design D2). A discharged
                // protected condition leaves `protected`: the instance supplies it, so it is not
                // moved to `open` and is not probed. In the common case nothing protected was
                // discharged: the probe borrows the parent's slice, and the clone into the child
                // happens only for a branch that survives.
                let kept_protected: Cow<'_, [Fact]> =
                    if branch.discharged.iter().any(|&index| index >= open_len) {
                        Cow::Owned(
                            protected
                                .iter()
                                .enumerate()
                                .filter(|(index, _)| {
                                    !branch.discharged.contains(&(open_len + index))
                                })
                                .map(|(_, fact)| fact.clone())
                                .collect(),
                        )
                    } else {
                        Cow::Borrowed(protected)
                    };

                // Clobber check, step 3.1 (rule 1, recording): probe unifications are discarded,
                // never merged into θ. The conditions the plan still depends on are
                // `kept ∪ kept_protected`, passed as two slices rather than built into one `Vec` first
                // (see `probe_clobbers`'s doc comment). Anything merely unifiable is collected as a
                // new `Nogood` (ADR-0009: the branch survives, constrained).
                //
                // Step 3.2 (rule 2, checking): the parent's nogoods, then this move's newly
                // recorded ones, in that order, under the branch's post-discharge θ″, to drop the
                // settled and the duplicates. Short-circuits without calling `check_nogoods` when
                // both are empty, the common case for a problem that never records a constraint.
                //
                // The walk has abandoned every branch with an identical delete or a violated parent
                // nogood, and a nogood recorded under θ″ is not identical under it, so neither step
                // rules out a complete branch.
                let pending = probe_clobbers(
                    standardized.delete_list(),
                    &kept,
                    &kept_protected,
                    &branch.theta,
                )
                .and_then(|new_nogoods| {
                    if existing_nogoods.is_empty() && new_nogoods.is_empty() {
                        Some(Vec::new())
                    } else {
                        check_nogoods(
                            existing_nogoods.iter().cloned().chain(new_nogoods),
                            &branch.theta,
                        )
                        .ok()
                    }
                });
                debug_assert!(
                    pending.is_some(),
                    "planner bug: a complete discharge branch of '{}' was ruled out late",
                    schema.name()
                );
                let Some(pending) = pending else {
                    continue;
                };

                // The limit check. The child's conditions must all hold just before its plan runs,
                // the protected ones too, so if a true limit rules them out no valid plan passes
                // through the child.
                if let Some((limit, conditions)) = conditions_breach(
                    schemas.limits(),
                    kept.iter()
                        .chain(standardized.preconditions())
                        .chain(kept_protected.iter()),
                    &branch.theta,
                ) {
                    reject(schema, &|| RejectionReason::BreaksLimit {
                        limit: limit.clone(),
                        conditions: conditions.clone(),
                    });
                    continue;
                }

                // MaxPlanLength prunes the branch rather than aborting the call: a plan of exactly
                // the cap length is legal, so the check is on the length the child WOULD have, one
                // step longer than its parent.
                if let Some(max_plan_length) = options.max_plan_length() {
                    if node.plan.len() + 1 > max_plan_length {
                        search.plan_length_bound_pruned = true;
                        reject(schema, &|| RejectionReason::PlanLengthLimit);
                        continue;
                    }
                }

                // The push checkpoint: the branch has passed every other check.
                search.check_node_limit(options)?;

                let mut open = kept;
                open.extend(standardized.preconditions().iter().cloned());

                let mut child_plan = Vec::with_capacity(node.plan.len() + 1);
                child_plan.push(standardized.clone());
                child_plan.extend(node.plan.iter().cloned());

                let g = node.g + standardized.price(&branch.theta, initial_state).value();

                let origin = options.observer().map(|_| {
                    regress_origin(
                        node,
                        condition,
                        open_without_condition,
                        &standardized,
                        &branch,
                    )
                });

                let sequence = search.next_sequence();
                search.record_nogoods(sequence, pending);
                let child = SearchNode {
                    open,
                    protected: kept_protected.into_owned(),
                    theta: branch.theta,
                    plan: child_plan,
                    g,
                    sequence,
                    revisits: child_revisits,
                };
                search.consider(child, options, initial_state, origin);
            }
        }
    }
    Ok(())
}

// What the observer is told about a surviving regress branch. Called only when there is one.
fn regress_origin(
    node: &SearchNode,
    condition: &Fact,
    open_without_condition: &[Fact],
    standardized: &OperatorSchema,
    branch: &DischargeBranch,
) -> Origin {
    let theta = &branch.theta;
    // Indices address open conditions first and protected ones after (see `regress_move`), and
    // `discharged` already holds them in discharge-walk order.
    let supplied = branch.discharged.iter().map(|&index| {
        open_without_condition
            .get(index)
            .unwrap_or_else(|| &node.protected[index - open_without_condition.len()])
    });
    Origin {
        parent: node.sequence,
        r#move: SearchMove::Regressed {
            condition: node.theta.apply_fact(condition),
            operator_name: standardized.name().to_string(),
            operator_arguments: standardized
                .parameters()
                .iter()
                .map(|parameter| theta.apply_term(&Term::Variable(parameter.clone())))
                .collect(),
            supplied: apply_all(supplied, theta),
        },
    }
}

// The positions of `conditions` in canonical order, each shifted by `offset` so that open and
// protected positions can share one index space (see `regress_move`).
fn canonical_indices(conditions: &[Fact], offset: usize) -> Vec<usize> {
    let mut order: Vec<usize> = (offset..offset + conditions.len()).collect();
    order.sort_by(|&a, &b| compare_conditions(&conditions[a - offset], &conditions[b - offset]));
    order
}

// One discharge outcome: the substitution after every discharge folded into this branch, and the
// positions it discharges in the open-then-protected index space (positions, not fact values, so
// a duplicate fact elsewhere in `open` is never over-removed).
struct DischargeBranch {
    theta: Substitution,
    discharged: Vec<usize>,
}

// Design D1/D2/D3 (ADR-0008 decision 1, amended): walk the remaining open conditions and then the
// protected conditions, each in canonical order, carrying a substitution. `standardized`'s add list
// is the same one `theta_prime` was already unified against for the selected condition; this
// enumerates what else that same instance achieves. Indices in `canonical_order` address `open`
// first and `protected` after it (see `regress_move`).
//
// EVERY match forks: for each condition and each add effect that unifies with it there is a branch
// that discharges the condition, and the branch that leaves it in place is always emitted, free
// match or not. A free discharge is a relaxation of the kept branch (same substitution and plan,
// fewer open conditions), but relaxation does not preserve groundability: the kept condition is
// also a binding site that a later instance can use to bind a parameter that would otherwise stay
// free, and ADR-0005 skips an unground solution. Minimal case: `Mk` (precondition `k`, adds `g`
// and `h(a)`) and `Sx(?x)` (adds `h(?x)` and `k`), goal `[g, h(a)]`; only the branch that keeps
// `h(a)` open lets `Sx(?x)` bind `?x` to `a`. The same holds for a protected condition.
//
// Two add effects that yield the same substitution for one condition collapse to one discharging
// branch.
//
// A condition in `keep_only` is kept without a fork, whatever the add list achieves (the skip rule,
// design "Preferred Conditions and Alternatives"): only the regress of an alternative has any.
//
// A partial branch is checked when the walk reaches it, and yielded as abandoned when no completion
// of it can become a node (design "Abandoning a branch early"; `find_conflict`). `nogoods` are the
// parent's pending constraints.
//
// The walk is depth-first and yields one finished or abandoned branch at a time (design "Push order" step 3;
// ADR-0019). A regress with `k` remaining conditions, each matched by `m` add effects, has up to
// `(m + 1)^k` branches, and a bound has to be able to stop the regress between any two of them, so
// the walk never holds that product: `pending` holds the unfinished alternatives along one path,
// at most `m + 1` for each condition. The work to produce the next branch is at most one step of
// the walk for each remaining condition, whatever the number of branches.
struct DischargeWalk<'a> {
    canonical_order: &'a [usize],
    standardized: &'a OperatorSchema,
    open: &'a [Fact],
    protected: &'a [Fact],
    nogoods: &'a [Nogood],
    keep_only: &'a [usize],
    // A stack: the last entry is the next partial branch to extend.
    pending: Vec<PartialBranch>,
}

// A branch the walk has taken past the first `walked` conditions of the canonical order.
struct PartialBranch {
    walked: usize,
    theta: Substitution,
    discharged: Vec<usize>,
    unchecked: Unchecked,
}

// What the last choice of a partial branch may have settled.
#[derive(Clone, Copy)]
enum Unchecked {
    // The start of the walk and a binding discharge: θ changed.
    Everything,
    // The condition just kept, which an add effect could have supplied.
    LastKept,
    // A free discharge, or a kept condition that no add effect can supply.
    Nothing,
}

// What the walk yields.
enum WalkOutcome<'a> {
    Complete(DischargeBranch),
    Abandoned(Abandoned<'a>),
}

// A partial branch the walk gave up, standing for every completion of it: under `theta` the choices
// made so far already rule all of them out.
struct Abandoned<'a> {
    theta: Substitution,
    conflict: Conflict<'a>,
}

// The needed fact, which the deleted one is identical to under the branch's substitution.
#[derive(Clone, Copy)]
enum Conflict<'a> {
    DeletesNeeded(&'a Fact),
    ViolatesConstraint(&'a Fact),
}

impl Abandoned<'_> {
    // Built only when there is an observer to tell.
    fn reason(&self) -> RejectionReason {
        match self.conflict {
            Conflict::DeletesNeeded(needed) => RejectionReason::DeletesNeeded {
                fact: self.theta.apply_fact(needed),
            },
            Conflict::ViolatesConstraint(needed) => RejectionReason::ViolatesConstraint {
                fact: self.theta.apply_fact(needed),
            },
        }
    }
}

impl<'a> DischargeWalk<'a> {
    fn new(
        canonical_order: &'a [usize],
        standardized: &'a OperatorSchema,
        theta_prime: Substitution,
        open: &'a [Fact],
        protected: &'a [Fact],
        nogoods: &'a [Nogood],
        keep_only: &'a [usize],
    ) -> Self {
        Self {
            canonical_order,
            standardized,
            open,
            protected,
            nogoods,
            keep_only,
            pending: vec![PartialBranch {
                walked: 0,
                theta: theta_prime,
                discharged: Vec::new(),
                unchecked: Unchecked::Everything,
            }],
        }
    }

    // The condition at `index` of the open-then-protected index space.
    fn condition(&self, index: usize) -> &'a Fact {
        if index < self.open.len() {
            &self.open[index]
        } else {
            &self.protected[index - self.open.len()]
        }
    }

    // The add effects that may discharge the condition at `index`: none when it is keep-only.
    fn suppliers(&self, index: usize) -> &'a [Fact] {
        if self.keep_only.contains(&index) {
            &[]
        } else {
            self.standardized.plain_adds()
        }
    }

    // The first reason no completion of `partial` can become a node, if there is one. A delete
    // effect is identical to a condition the branch keeps, or to one still to visit that no add
    // effect may supply; or a nogood of the parent is violated. Each is permanent, because θ only
    // grows. The order is the clobber probe's (delete effects, then the node's own order of open
    // and then protected conditions), then the nogoods'.
    fn find_conflict(&self, partial: &PartialBranch) -> Option<Conflict<'a>> {
        let theta = &partial.theta;
        let delete_list = self.standardized.delete_list();
        match partial.unchecked {
            Unchecked::Nothing => return None,
            Unchecked::LastKept => {
                let fact = self.condition(self.canonical_order[partial.walked - 1]);
                return delete_list
                    .iter()
                    .any(|deleted| is_identical(deleted, fact, theta))
                    .then_some(Conflict::DeletesNeeded(fact));
            }
            Unchecked::Everything => {}
        }

        let visited = &self.canonical_order[..partial.walked];
        for deleted in delete_list {
            for (index, fact) in self.open.iter().chain(self.protected).enumerate() {
                if !is_identical(deleted, fact, theta) {
                    continue;
                }
                let needed = if visited.contains(&index) {
                    !partial.discharged.contains(&index)
                } else {
                    !self
                        .suppliers(index)
                        .iter()
                        .any(|effect| unify_facts(fact, effect, theta).is_some())
                };
                if needed {
                    return Some(Conflict::DeletesNeeded(fact));
                }
            }
        }
        self.nogoods
            .iter()
            .find(|nogood| is_identical(&nogood.deleted, &nogood.needed, theta))
            .map(|nogood| Conflict::ViolatesConstraint(&nogood.needed))
    }
}

impl<'a> Iterator for DischargeWalk<'a> {
    type Item = WalkOutcome<'a>;

    fn next(&mut self) -> Option<WalkOutcome<'a>> {
        loop {
            let partial = self.pending.pop()?;
            if let Some(conflict) = self.find_conflict(&partial) {
                return Some(WalkOutcome::Abandoned(Abandoned {
                    theta: partial.theta,
                    conflict,
                }));
            }
            let Some(&index) = self.canonical_order.get(partial.walked) else {
                return Some(WalkOutcome::Complete(DischargeBranch {
                    theta: partial.theta,
                    discharged: partial.discharged,
                }));
            };
            let remaining_condition = self.condition(index);

            // Evaluate EVERY add effect that unifies with `remaining_condition` — no early exit.
            let mut free_match: Option<Substitution> = None;
            let mut binding_matches: Vec<Substitution> = Vec::new();

            for effect in self.suppliers(index) {
                let Some(theta_double_prime) =
                    unify_facts(remaining_condition, effect, &partial.theta)
                else {
                    continue;
                };
                if theta_double_prime == partial.theta {
                    free_match.get_or_insert(theta_double_prime);
                } else if !binding_matches.contains(&theta_double_prime) {
                    // Two different add effects can still produce the SAME resulting
                    // substitution (e.g. once an earlier discharge has already bound `?y`,
                    // unifying the remaining condition against `p(a)` and against `p(?y)` yields
                    // an identical θ). Two forks holding the same `(theta, discharged)` are the
                    // same branch counted twice, not two alternatives (`Substitution`'s
                    // `PartialEq` is ADR-0006 walked-resolution equality, the same test the
                    // free-match check above relies on). The candidate lists are tiny in
                    // practice, so a linear scan is the right shape.
                    binding_matches.push(theta_double_prime);
                }
            }

            // NOTE: the order is load-bearing, not cosmetic (design D3): `search.next_sequence()`
            // assigns each branch's tie-break sequence number in the order `consider` sees it, so
            // reordering the branches changes which node wins an `f`-tie and can change
            // `nodes_expanded`. Order for one condition: the free discharge, then the binding
            // discharges in add-list order, then the not-discharged branch. The choice at an
            // earlier condition is the more significant one, which depth-first gives. `pending` is
            // a stack, so the alternatives go on in reverse: the not-discharged branch first, to
            // come off last.
            let walked = partial.walked + 1;
            let free = free_match.map(|theta| (theta, Unchecked::Nothing));
            let binding = binding_matches
                .into_iter()
                .map(|theta| (theta, Unchecked::Everything));
            let discharging: Vec<PartialBranch> = free
                .into_iter()
                .chain(binding)
                .map(|(theta, unchecked)| {
                    let mut discharged = partial.discharged.clone();
                    discharged.push(index);
                    PartialBranch {
                        walked,
                        theta,
                        discharged,
                        unchecked,
                    }
                })
                .collect();
            // Keeping a condition that no add effect may supply settles nothing new: a delete
            // identical to it was already a conflict when this substitution was checked.
            self.pending.push(PartialBranch {
                walked,
                theta: partial.theta,
                discharged: partial.discharged,
                unchecked: if discharging.is_empty() {
                    Unchecked::Nothing
                } else {
                    Unchecked::LastKept
                },
            });
            self.pending.extend(discharging.into_iter().rev());
        }
    }
}

// --- The canonical condition order (ADR-0008 decision 4; design "The canonical condition order")
// ---
//
// Structural, never rendering-based: a rendering comparison would reimport the Epic 13 divergence
// (.NET's ordinal string comparison is UTF-16 code-unit order, Rust's is code-point order — they
// disagree above the BMP). Order: functor by Unicode scalar value; then arity; then arguments left
// to right, constants before variables, constants by `Constant`'s own variant order (`Str`, `Long`,
// `Double`, `Bool`) then by value (`Double` numerically, with `-0.0` equal to `0.0` because
// `FiniteDouble::new` already normalizes it — see `planter_unification::term`), and variables by name
// then standardize-apart generation. Rust's `str` ordering already compares by Unicode scalar
// value: for valid UTF-8, byte-wise comparison agrees with code-point comparison, so no extra work
// is needed to get that part of the rule right.
//
// This helper lives in the planner crate, not `planter_unification`: ordering is a planner concern
// (the discharge enumeration, condition selection, and diagnostics reporting all need it), and
// the unifier is a lower layer that must not gain a dependency on how its consumer orders things.
pub(crate) fn compare_conditions(a: &Fact, b: &Fact) -> std::cmp::Ordering {
    a.functor()
        .cmp(b.functor())
        .then_with(|| a.arity().cmp(&b.arity()))
        .then_with(|| compare_term_slices(a.args(), b.args()))
}

// The canonical condition order over ground facts: the resolve move orders a condition's matched
// facts with it. It agrees with `compare_conditions` on the same facts converted to `Fact`s (a
// ground fact's arguments are all constants, so the variable rules never apply), and compares in
// place, where `Fact::from` would allocate a new argument list for every comparison.
pub(crate) fn compare_ground_facts(a: &GroundFact, b: &GroundFact) -> std::cmp::Ordering {
    a.functor()
        .cmp(b.functor())
        .then_with(|| a.arity().cmp(&b.arity()))
        .then_with(|| {
            a.args()
                .iter()
                .zip(b.args())
                .map(|(x, y)| compare_constants(x, y))
                .find(|ordering| *ordering != std::cmp::Ordering::Equal)
                .unwrap_or(std::cmp::Ordering::Equal)
        })
}

fn compare_term_slices(a: &[Term], b: &[Term]) -> std::cmp::Ordering {
    a.iter()
        .zip(b.iter())
        .map(|(x, y)| compare_terms(x, y))
        .find(|ordering| *ordering != std::cmp::Ordering::Equal)
        .unwrap_or_else(|| a.len().cmp(&b.len()))
}

fn compare_terms(a: &Term, b: &Term) -> std::cmp::Ordering {
    use std::cmp::Ordering;
    match (a, b) {
        (Term::Constant(_), Term::Variable(_)) => Ordering::Less,
        (Term::Variable(_), Term::Constant(_)) => Ordering::Greater,
        (Term::Constant(x), Term::Constant(y)) => compare_constants(x, y),
        (Term::Variable(x), Term::Variable(y)) => x
            .name()
            .cmp(y.name())
            .then_with(|| x.generation().cmp(&y.generation())),
    }
}

pub(crate) fn compare_constants(a: &Constant, b: &Constant) -> std::cmp::Ordering {
    use std::cmp::Ordering;

    // `Constant`'s own variant order: string, long, double, boolean.
    fn variant_rank(constant: &Constant) -> u8 {
        match constant {
            Constant::Str(_) => 0,
            Constant::Long(_) => 1,
            Constant::Double(_) => 2,
            Constant::Bool(_) => 3,
        }
    }

    let rank_order = variant_rank(a).cmp(&variant_rank(b));
    if rank_order != Ordering::Equal {
        return rank_order;
    }

    match (a, b) {
        (Constant::Str(x), Constant::Str(y)) => (**x).cmp(&**y),
        (Constant::Long(x), Constant::Long(y)) => x.cmp(y),
        // `FiniteDouble::new` normalizes `-0.0` to `0.0` at construction, so ordinary numeric
        // comparison already treats them as equal — no separate special case is needed here.
        // `FiniteDouble` is finite by construction, so `partial_cmp` never returns `None`; the
        // fallback exists only so this function has no panic path.
        (Constant::Double(x), Constant::Double(y)) => {
            x.get().partial_cmp(&y.get()).unwrap_or(Ordering::Equal)
        }
        (Constant::Bool(x), Constant::Bool(y)) => x.cmp(y), // `false` < `true`, matching the rule.
        _ => unreachable!("variant_rank agreed above; the same-variant match is exhaustive"),
    }
}

// The per-`plan`-call selection tables (ADR-0008 decisions 3 and 4; design "The default
// selection rule (consumers before suppliers)"): the fewest-candidates-first buckets, plus the
// `needs`/`supplies`/`destroys` relations the consumer-first and destroyers-first tie-breaks
// read.
//
// The buckets are cheap (one O(n) pass over ground facts / add effects, no cross product) and
// are read on every `select_conditions` call, so they are built eagerly, right here.
//
// The relations are a different shape: building them is an O(schemas × its own lists) pass with
// a `String`-keyed `HashMap<_, HashSet<_>>` per relation, and — per this task's own measurement —
// noticeably more expensive in situ than an isolated micro-benchmark of the same code suggested
// (≈9 µs isolated vs. ≈35 µs of the full `plan` call on the benchmark corpus's `plan_domain`
// "worked trace" workload; `#[inline(never)]` ruled out inlining/codegen bloat as the cause, so
// the isolated number is simply optimistic about real allocator/cache behavior). They are read
// ONLY from `tie_break_score`, which `select_conditions` calls ONLY when more than one condition
// ties for fewest-candidates-first — a tie is the exception, not the rule (the woodcutter
// benchmark domain never ties at all: `tie_break_score` is called zero times across either
// workload). Building them unconditionally therefore pays a real, measured, per-`plan`-call cost
// for search domains that never need the answer, which is exactly the regression ADR-0008
// decision 9 rules out ("no regression in the common case").
//
// So the relations are lazy: computed at most once per `plan` call, the first time any tie-break
// actually needs them, cached in a `OnceCell` for every subsequent tie in the same call. This is
// still "one pass over the schema set, never rebuilt per node" — the design's actual constraint —
// just deferred to first use instead of paid unconditionally. `OnceCell` here is a call-local
// memo on a type that never escapes `plan`, not the kind of ambient interior mutability the
// functional-core rule is written against (see CLAUDE.md's "no IO, no ambient state, no interior
// mutability leaking into the core"); it is scoped exactly like the closures already used
// elsewhere in this file to avoid recomputation within one call.
struct SelectionTables<'a> {
    // The candidate-count buckets `select_conditions` uses for the fewest-candidates-first cut:
    // how many facts/add-effects share a given (functor, arity) key.
    state_buckets: HashMap<(String, usize), usize>,
    add_effect_buckets: HashMap<(String, usize), usize>,
    // The schema set the (possibly not-yet-built) relations below are computed from.
    schemas: &'a SchemaSet,
    // Lazily built on the first tie-break that needs any of the three relations below.
    relations: OnceCell<Relations>,
}

// `needs[k]` = every precondition key of every schema whose add list contains key `k`.
// `supplies[k]` = every add-list key of those same schemas.
// `destroys[k]` = every delete-list key of every schema whose add list contains key `k` —
// supports the destroyers-first tie-break (design "Destroyers first, so they land last"): the
// FIRST-regressed condition's achiever becomes the LAST plan step, so regressing a destroyer
// first puts it last, where its deletes can no longer clobber what the plan still needs.
struct Relations {
    needs: HashMap<(String, usize), HashSet<(String, usize)>>,
    supplies: HashMap<(String, usize), HashSet<(String, usize)>>,
    destroys: HashMap<(String, usize), HashSet<(String, usize)>>,
}

fn condition_key(fact: &Fact) -> (String, usize) {
    (fact.functor().to_string(), fact.arity())
}

impl SelectionTables<'_> {
    // Builds `needs`/`supplies`/`destroys` together in one pass over the schema set, the first
    // time any of the three is needed, and caches the result for the rest of this `plan` call.
    fn relations(&self) -> &Relations {
        self.relations.get_or_init(|| build_relations(self.schemas))
    }
}

fn build_relations(schemas: &SchemaSet) -> Relations {
    let mut needs: HashMap<(String, usize), HashSet<(String, usize)>> = HashMap::new();
    let mut supplies: HashMap<(String, usize), HashSet<(String, usize)>> = HashMap::new();
    let mut destroys: HashMap<(String, usize), HashSet<(String, usize)>> = HashMap::new();

    for schema in schemas.schemas() {
        let precondition_keys: HashSet<(String, usize)> =
            schema.preconditions().iter().map(condition_key).collect();
        let add_keys: HashSet<(String, usize)> =
            schema.plain_adds().iter().map(condition_key).collect();
        let delete_keys: HashSet<(String, usize)> =
            schema.delete_list().iter().map(condition_key).collect();

        for key in &add_keys {
            needs
                .entry(key.clone())
                .or_default()
                .extend(precondition_keys.iter().cloned());
            supplies
                .entry(key.clone())
                .or_default()
                .extend(add_keys.iter().cloned());
            destroys
                .entry(key.clone())
                .or_default()
                .extend(delete_keys.iter().cloned());
        }
    }

    Relations {
        needs,
        supplies,
        destroys,
    }
}

fn build_selection_tables<'a>(
    initial_state: &State,
    schemas: &'a SchemaSet,
) -> SelectionTables<'a> {
    let state_buckets = build_functor_arity_counts_ground(initial_state.facts());
    let add_effect_buckets = build_functor_arity_counts(
        schemas
            .schemas()
            .iter()
            .flat_map(OperatorSchema::plain_adds),
    );

    SelectionTables {
        state_buckets,
        add_effect_buckets,
        schemas,
        relations: OnceCell::new(),
    }
}

// Scores `index` against the rest of `pool` (by INDEX, not by key — two conditions in `pool` can
// share a functor/arity key and are still separate alternatives): the size of the intersection
// between `index`'s own-table entry and the union of every OTHER pool member's other-table
// entry. Shared by the consumer-first score (`own = needs`, `other = supplies`) and the
// destroyers-first score (`own = destroys`, `other = needs`) — both are the same set-intersection
// shape over a different pair of tables and a different pool, per the design.
fn tie_break_score(
    open: &[Fact],
    pool: &[usize],
    index: usize,
    own: &HashMap<(String, usize), HashSet<(String, usize)>>,
    other: &HashMap<(String, usize), HashSet<(String, usize)>>,
) -> usize {
    let key = condition_key(&open[index]);
    let Some(own_set) = own.get(&key) else {
        return 0;
    };

    let mut union_of_others: HashSet<&(String, usize)> = HashSet::new();
    for &candidate in pool {
        if candidate == index {
            continue;
        }
        let candidate_key = condition_key(&open[candidate]);
        if let Some(other_set) = other.get(&candidate_key) {
            union_of_others.extend(other_set.iter());
        }
    }

    own_set
        .iter()
        .filter(|item| union_of_others.contains(item))
        .count()
}

// Narrows `pool` to the subset scoring highest under `score_of`, breaking a score tie by nothing
// (the caller narrows further, or falls through to `compare_conditions`) — this is the "still
// tied on that score" set the design's next rule operates on, not a single winner.
//
// A score depends only on the condition's functor and arity: two members that share them each still
// see the other, so both score against the same union. Each is scored once, which matters when
// hundreds tie.
fn narrow_to_best_scoring(
    open: &[Fact],
    pool: &[usize],
    score_of: impl Fn(usize) -> usize,
) -> Vec<usize> {
    // Scored once per pool element (not twice — once to find the max, again to filter):
    // `score_of` is `tie_break_score`, which itself rebuilds a union-of-others set per call, so
    // evaluating it twice per element would double the tie-break work for no benefit.
    let mut score_by_key: HashMap<(String, usize), usize> = HashMap::new();
    let scores: Vec<usize> = pool
        .iter()
        .map(|&index| {
            *score_by_key
                .entry(condition_key(&open[index]))
                .or_insert_with(|| score_of(index))
        })
        .collect();
    let best = scores.iter().copied().max().unwrap_or(0);
    pool.iter()
        .copied()
        .zip(scores)
        .filter(|&(_, score)| score == best)
        .map(|(index, _)| index)
        .collect()
}

// The final canonical pick among a (possibly singleton) surviving set: the smallest under
// `compare_conditions`, by index — never by original position in `open`.
fn canonical_winner(open: &[Fact], pool: &[usize]) -> usize {
    *pool
        .iter()
        .min_by(|&&a, &&b| compare_conditions(&open[a], &open[b]))
        .expect("pool is never empty: `select_conditions` returns early for `tied.len() <= 1`")
}

// Fewest-candidates-first, then consumer-first, then destroyers-first, then canonical (ADR-0008
// decisions 3 and 4; design "The default selection rule"): default returns the single winner
// among the conditions tied for the minimum count; with `branch` set, returns every tied-best
// condition instead, iterated in canonical order (the destroyers-first rule does not apply to
// branching — every tied-best condition is expanded regardless of score, so the sub-order among
// them affects only push order, never the search outcome). Selection is a function of `open`,
// `tables` (itself a function only of the initial state and the schemas), and `branch` — never
// of the order conditions happen to occupy in `open` — so permuting a goal's conditions cannot
// change the outcome (design "Condition selection does not depend on goal order").
fn select_conditions(open: &[Fact], tables: &SelectionTables, branch: bool) -> Vec<usize> {
    // The candidate count for a condition is an upper bound — the size of its functor/arity
    // bucket in the initial state plus the number of add effects sharing that functor/arity
    // across all schemas — never an exact unification count, which would run the very
    // unifications this selection exists to avoid. Functor and arity are invariant under
    // substitution (only argument identity can change), so counts computed once at call start
    // from the raw schema/state shapes stay valid for every node.
    let counts: Vec<usize> = open
        .iter()
        .map(|condition| {
            let key = condition_key(condition);
            tables.state_buckets.get(&key).copied().unwrap_or(0)
                + tables.add_effect_buckets.get(&key).copied().unwrap_or(0)
        })
        .collect();

    let best_count = counts.iter().copied().min().unwrap_or(0);
    let mut tied: Vec<usize> = (0..open.len())
        .filter(|&index| counts[index] == best_count)
        .collect();

    if tied.len() <= 1 {
        return tied;
    }

    if branch {
        tied.sort_by(|&a, &b| compare_conditions(&open[a], &open[b]));
        return tied;
    }

    // Consumer-first: `score(c) = |needs[k(c)] ∩ ⋃ { supplies[k(c′)] : c′ tied, c′ ≠ c }|` over
    // the fewest-candidates-tied set. Highest score wins; conditions still tied on this score are
    // narrowed further below rather than settled immediately. `tables.relations()` is where the
    // needs/supplies/destroys build actually happens — lazily, and only because there IS a tie
    // here to break.
    let relations = tables.relations();
    let consumer_tied = narrow_to_best_scoring(open, &tied, |index| {
        tie_break_score(open, &tied, index, &relations.needs, &relations.supplies)
    });

    if consumer_tied.len() == 1 {
        return consumer_tied;
    }

    // Destroyers first, so they land last (design "Destroyers first, so they land last" /
    // ADR-0008 decision 3): among conditions still tied on the consumer score, prefer one whose
    // achievers' DELETE keys intersect another (still-tied) condition's achievers' PRECONDITION
    // keys — `destroy_score(c) = |destroys[k(c)] ∩ ⋃ { needs[k(c′)] : c′ ∈ consumer_tied, c′ ≠
    // c} |`. The pool for "another tied condition" here is `consumer_tied` (the set this rule is
    // resolving), matching the consumer-first rule's own pattern of scoring within the set being
    // decided, not the wider fewest-candidates set. Regressing the destroyer first makes its
    // achiever the LAST plan step (regress prepends), so its deletes can no longer clobber a
    // condition still needed later in backward search — without this, a deterministic tie-break
    // can pick the destroyed side for every goal order and lose a plan the old positional rule
    // found for SOME orders (the `{s, m}` / `MakeZed` / `MakeAlpha` counterexample).
    let destroyer_tied = narrow_to_best_scoring(open, &consumer_tied, |index| {
        tie_break_score(
            open,
            &consumer_tied,
            index,
            &relations.destroys,
            &relations.needs,
        )
    });

    vec![canonical_winner(open, &destroyer_tied)]
}

// --- The complete clobber check (ADR-0009; docs/designs/planner.md's "The Clobber Check") ---
//
// A private constraint: `deleted` and `needed` were once probed together and found merely
// unifiable, not identical. The pair itself *is* the negated most-general-unifier — they are
// forbidden from ever denoting the same fact under the branch's substitution — so a multi-argument
// clobber needs no separate per-argument disequality clause; `Deleted` and `Needed` are identical
// under θ exactly when every argument of their mgu holds. Never shown to a host: not rendered, not
// part of any diagnostic. Recorded only after `standardizeApart`, from already-fresh instance
// variables and node-scope conditions (rule 5), so no further renaming step is needed.
#[derive(Clone, Debug, PartialEq, Eq)]
struct Nogood {
    deleted: Fact,
    needed: Fact,
}

/// The outcome of probing one delete effect against one needed condition under a substitution
/// (design "New Types"). The same probe answers both of the constraint rules: rule 1 (recording,
/// called with the branch's own θ) and rule 2 (checking, called with a child's θ against an
/// existing `Nogood`'s two facts) — the underlying question, "are these two facts unifiable, and
/// if so, are they already identical", is identical in both places.
#[derive(Debug)]
enum ClobberProbe {
    /// `deleted` and `needed` do not unify under `theta`. Monotonicity (rule 3) makes this
    /// permanent: θ only grows, so two facts that fail to unify now never will. Recording: no
    /// constraint is needed. Checking: the nogood is **settled** and dropped for good.
    NoClobber,
    /// `deleted` and `needed` are already the same fact under `theta` — the unification that
    /// proves it adds no new binding. Recording: the delete effect *must* clobber this condition,
    /// so the branch is pruned outright. Checking: the constraint is **violated**, so the child is
    /// not pushed.
    Prune,
    /// `deleted` and `needed` unify, but only by adding bindings `theta` does not yet hold — they
    /// merely *might* become the same fact if the substitution grows further. Recording: the
    /// branch survives, carrying the returned `Nogood` forbidding that. Checking: the constraint
    /// is **pending** and is kept, unchanged, for the child.
    Constrain(Nogood),
}

// Probes `deleted` against `needed` under `theta`, discarding whatever substitution a successful
// unification would produce — the probe never merges into the real search state, which is exactly
// what keeps a clobber check from silently altering θ.
//
// "Already identical, no new binding needed" is tested with `Substitution::shares_chain_with`, an
// O(1) identity check (`Arc::ptr_eq` on the chain head, `planter_unification::Substitution`) — not
// `Substitution`'s `PartialEq` (`crates/planter-unification/src/substitution.rs`'s `eq_small`, O(n²)
// below `SMALL_CHAIN_THRESHOLD`, or `resolved_bindings`'s two `HashMap` builds above it, and not
// even `len()`, itself an O(n) walk that allocates a `HashSet` to count distinct bound variables).
// This is sound because `unify_facts`/`unify_terms` (`planter_unification::unify`) never REBINDS an
// already-bound variable — the only two call sites that ever extend the substitution are
// `unify_terms`'s `(Term::Variable(var_a), _) => Some(theta.bind(var_a.clone(), walked_b))` and
// its symmetric partner, and in both, `var_a`/`var_b` is the result of `theta.walk(..)` on that
// side, which by construction (`walk`'s `while let Term::Variable(variable) = &current`) only
// ever stops at an unbound variable or a constant — never at an already-bound one. So every
// no-new-binding path returns `theta.clone()` unchanged (the `Term::Variable(a), Term::Variable(b)
// if var_a == var_b` arm, or the `Term::Constant` equal-values arm), which shares theta's own
// `Arc` chain head (`Substitution` derives `Clone`; cloning an `Arc` bumps its refcount rather than
// copying the chain) — while every binding path returns `theta.bind(..)`, which always allocates a
// *new* head, so it can never share a chain with `theta`. `shares_chain_with` is exactly this
// distinction, at the cost of one pointer comparison instead of walking anything.
fn probe_clobber(deleted: &Fact, needed: &Fact, theta: &Substitution) -> ClobberProbe {
    match unify_facts(deleted, needed, theta) {
        None => ClobberProbe::NoClobber,
        Some(unified) if unified.shares_chain_with(theta) => ClobberProbe::Prune,
        Some(_) => ClobberProbe::Constrain(Nogood {
            deleted: deleted.clone(),
            needed: needed.clone(),
        }),
    }
}

// Whether two facts denote the same fact under `theta`: every pair of arguments walks to the same
// term. It is `probe_clobber`'s `Prune` outcome, tested without building the binding that a merely
// unifiable pair would add.
fn is_identical(a: &Fact, b: &Fact, theta: &Substitution) -> bool {
    a.functor() == b.functor()
        && a.arity() == b.arity()
        && a.args()
            .iter()
            .zip(b.args())
            .all(|(x, y)| theta.walk(x) == theta.walk(y))
}

// Rule 1 (recording): each delete effect of the candidate operator instance is probed against
// every condition the plan still depends on — `kept ∪ protected`, taken as two slices rather than
// one pre-joined `Vec`, since the caller has both halves already and chaining them here avoids
// cloning `kept` into a fresh `Vec` on every branch just to hand this function one contiguous
// slice. Every `Constrain` hit is collected, in delete-list order × (kept, then protected) order,
// as the design's "Expanding a node" step 3.1 specifies — that order is the push order and
// therefore load-bearing for `nodesExpanded`. Any single `Prune` hit rules the whole branch out
// (`None`); the discharge walk abandons such a branch first, so for a complete one that is a defect.
fn probe_clobbers(
    delete_list: &[Fact],
    kept: &[Fact],
    protected: &[Fact],
    theta: &Substitution,
) -> Option<Vec<Nogood>> {
    let mut nogoods = Vec::new();
    for delete in delete_list {
        for needed in kept.iter().chain(protected.iter()) {
            match probe_clobber(delete, needed, theta) {
                ClobberProbe::NoClobber => {}
                ClobberProbe::Prune => return None,
                ClobberProbe::Constrain(nogood) => nogoods.push(nogood),
            }
        }
    }
    Some(nogoods)
}

// Rule 2 (checking): walks `nogoods` in order under `theta` — the parent's nogoods followed by any
// this move just recorded, per the design's "Expanding a node". `Err` carries the first
// violated nogood in walk order: the child that would carry it is not pushed and consumes no
// sequence number (the caller must check for `Err` *before* calling `search.next_sequence()`).
// `Ok` carries exactly the pending ones, in the same order, ready to become the child's `Nogoods` —
// settled ones are silently dropped and never checked again on this branch (rule 3, monotonicity:
// once two facts fail to unify, no further growth of θ can make them unify again).
// Amendment, 2026-09-23 (branch review: duplicate nogoods) / design "Checking": a child's pending
// list keeps at most one nogood per equivalence class, where two nogoods are equivalent under θ
// when their facts walk to identical terms, `Deleted` with `Deleted` and `Needed` with `Needed`.
// The earlier one in walk order is kept and every later equivalent one is dropped — without this,
// a regress chain that survives under nogoods can re-record the same constraint (in different,
// not-yet-walked variables) once per chain step, so the list grows quadratically with depth
// (`C(k, 2)` pairs by step `k`); with it, the list grows linearly, since one nogood per
// equivalence class can never exceed one per chain step.
//
// Representation: `seen` holds each KEPT pending nogood's two facts already walked through
// `theta` (`Substitution::apply_fact`), and a later nogood is checked against it by walking
// its own facts the same way and testing membership — cheap and correct because `apply_fact`
// fully resolves every argument to its final term under `theta` (a constant, or the
// representative unbound variable at the end of its chain), so two nogoods walk-equal here
// exactly when the design's equivalence condition holds. Storing nogoods themselves in
// already-walked form instead (skipping the extra `seen` set) was considered and rejected:
// rule 3's soundness argument is that a nogood's own two facts, unwalked, denote a fixed pair
// whose relationship to θ can only tighten as θ grows — pre-walking would freeze a stale
// snapshot that a later, larger θ could no longer be checked against correctly at the next move.
//
// `seen` is a `HashSet`, not a `Vec` scanned with `contains`: `Fact` already implements `Hash`
// (`crates/planter-unification/src/fact.rs`, hashing functor and args to match its structural
// `PartialEq`/`Eq`), so `(Fact, Fact)` gets `Hash`/`Eq` for free from std's blanket tuple impls —
// no new trait impl on a `planter_unification` type is needed. A `Vec`-scanned `seen` makes every
// candidate's dedup check O(current pending length), so one `check_nogoods` call over a list of
// length k costs O(k²) even though the list itself is now only O(k) long; `HashSet` lookup and
// insertion are O(1) amortized, making the call O(k) again, matching the list it produces. The
// dominant saving over the pre-amendment behavior is bounding the pending list to O(k) at all
// (the amendment above) — this `HashSet` choice only removes a smaller, secondary O(k) factor
// stacked on top of that, rather than being the main fix itself. Kept anyway: it is free,
// correctness-preserving, and closes the O(k²)-per-call gap outright rather than leaving it as
// an unexplained residual. Figures are recorded in ADR-0009, not here.
fn check_nogoods(
    nogoods: impl IntoIterator<Item = Nogood>,
    theta: &Substitution,
) -> Result<Vec<Nogood>, Nogood> {
    let mut pending = Vec::new();
    let mut seen: HashSet<(Fact, Fact)> = HashSet::new();
    for nogood in nogoods {
        match probe_clobber(&nogood.deleted, &nogood.needed, theta) {
            ClobberProbe::Prune => return Err(nogood),
            ClobberProbe::NoClobber => {}
            ClobberProbe::Constrain(_) => {
                let walked = (
                    theta.apply_fact(&nogood.deleted),
                    theta.apply_fact(&nogood.needed),
                );
                if !seen.insert(walked) {
                    continue;
                }
                pending.push(nogood);
            }
        }
    }
    Ok(pending)
}

fn build_functor_arity_counts_ground<'a>(
    facts: impl Iterator<Item = &'a GroundFact>,
) -> HashMap<(String, usize), usize> {
    let mut counts = HashMap::new();
    for fact in facts {
        *counts
            .entry((fact.functor().to_string(), fact.arity()))
            .or_insert(0) += 1;
    }
    counts
}

fn build_functor_arity_counts<'a>(
    facts: impl Iterator<Item = &'a Fact>,
) -> HashMap<(String, usize), usize> {
    let mut counts = HashMap::new();
    for fact in facts {
        *counts
            .entry((fact.functor().to_string(), fact.arity()))
            .or_insert(0) += 1;
    }
    counts
}

// Per ADR-0005, an unground solution step is a residual, caller-reachable outcome of the search —
// not a planner bug — so this returns `Err(UngroundedStep)` instead of panicking. A solution
// node's open list being empty proves every *open condition* was accounted for; it does not prove
// every parameter, precondition, add fact, and delete fact of every regressed schema resolved to
// a constant, because a regress move can bind a schema's variable to one of the *goal's own*
// variables (see the `Explore(?to)` case in ADR-0005 / this crate's corpus scenario
// `Failures/unground-plan-step.json`) rather than to anything the initial state ever pins.
//
// The check runs in parameters → preconditions → adds → deletes order, and stops at the first
// offending schema and the first offending item within it, so the reported diagnostic is
// deterministic (`docs/adr/0005`).
//
// The fact checks are unreachable in practice and kept only as defense. Steps are checked in
// execution order. The earliest unground step's preconditions were each resolved against the
// initial state or closed by an earlier, fully ground step, so they are ground. The
// unbound-effect-variable rule confines its effect variables to its parameters and precondition
// variables. Its unground item is therefore always a parameter, and parameters are checked first.
fn extract_solution(
    node: &SearchNode,
    goal: &Goal,
    initial_state: &State,
    nogoods: &[Nogood],
) -> Result<Plan, UngroundedStep> {
    let mut steps = Vec::with_capacity(node.plan.len());
    let mut total_cost = Cost::ZERO;

    for schema in &node.plan {
        let arguments: Vec<Constant> = schema
            .parameters()
            .iter()
            .map(|parameter| ground_parameter(schema, parameter, &node.theta))
            .collect::<Result<_, _>>()?;

        let preconditions = ground_facts(schema, schema.preconditions(), &node.theta)?;
        let add_list = ground_facts(schema, schema.plain_adds(), &node.theta)?;
        let delete_list = ground_facts(schema, schema.delete_list(), &node.theta)?;

        // g accumulated the price asked for when the step was regressed, when an argument could still
        // be unknown. The reported cost is asked for again, with every argument known.
        let cost = schema.price(&node.theta, initial_state);

        // `PlanStep::new` genuinely cannot fail here: every argument, precondition, add fact, and
        // delete fact above was just proven ground by the checks that produced it, which is
        // everything `PlanStep::new` validates. This remains an internal-invariant panic, not a
        // `PlanningFailure`, because — unlike the groundness check above — there is no
        // caller-reachable input that can still trip it at this point.
        let step = PlanStep::new(
            schema.name(),
            arguments,
            preconditions,
            add_list,
            delete_list,
            cost,
        )
        .unwrap_or_else(|error| {
            unreachable!(
                "planner bug: standardized schema '{}' produced an invalid PlanStep: {error}",
                schema.name()
            )
        });

        total_cost = total_cost + cost;
        steps.push(step);
    }

    // Rule 4 ("At a solution"): a groundable solution has no pending nogood. Every `Deleted` is a
    // step's delete fact, just proven ground by the loop above; every `Needed` was an open or
    // protected condition, later resolved against a ground fact or discharged by a ground add, so
    // it is ground too. This is a defect check on the search's own invariant, not a caller-
    // reachable outcome — a pending nogood here would mean rule 2 let a violating child through —
    // so it costs nothing in release builds (ADR-0002's bug-versus-`PlanningFailure` boundary).
    debug_assert!(
        nogoods.is_empty(),
        "planner bug: a groundable solution carries {} pending nogood(s); rule 2 should have \
         caught the violation before this node was ever pushed",
        nogoods.len()
    );

    Ok(Plan::new(steps, goal.clone(), total_cost))
}

fn ground_parameter(
    schema: &OperatorSchema,
    parameter: &Variable,
    theta: &Substitution,
) -> Result<Constant, UngroundedStep> {
    match theta.apply_term(&Term::Variable(parameter.clone())) {
        Term::Constant(constant) => Ok(constant),
        Term::Variable(_) => Err(UngroundedStep::new(
            schema.name(),
            format!("?{}", parameter.name()),
        )),
    }
}

fn ground_facts(
    schema: &OperatorSchema,
    facts: &[Fact],
    theta: &Substitution,
) -> Result<Vec<GroundFact>, UngroundedStep> {
    facts
        .iter()
        .map(|fact| {
            theta.apply_fact(fact).to_ground().ok_or_else(|| {
                UngroundedStep::new(schema.name(), display_fact_without_generation(fact))
            })
        })
        .collect()
}

// Renders `fact` the way a host authored it, stripping the standardize-apart generation suffix
// (`Variable`'s `Display` prints `?to#1`, not `?to`) so the reported `UngroundedStep` names the
// symbol the way the domain's author would recognize it, matching this ADR-0005 scenario's
// corpus assertion and staying independent of the search's internal renaming scheme.
fn display_fact_without_generation(fact: &Fact) -> String {
    if fact.args().is_empty() {
        return fact.functor().to_string();
    }
    let args = fact
        .args()
        .iter()
        .map(|arg| match arg {
            Term::Variable(variable) => format!("?{}", variable.name()),
            Term::Constant(constant) => constant.to_string(),
        })
        .collect::<Vec<_>>()
        .join(", ");
    format!("{}({args})", fact.functor())
}

#[cfg(test)]
mod tests {
    use std::sync::Arc;
    use std::sync::atomic::{AtomicU64, Ordering as AtomicOrdering};

    use planter_fact_store::State;
    use planter_unification::{Constant, Fact, GroundFact, Term, Variable, unify_terms};

    use super::*;
    use crate::options::{CancellationToken, Clock, PlannerOptions};
    use crate::schema::ActionCost;

    /// Drops the per-child nogoods `run_regress_move`/`run_regress_move_with_parent_nogoods`
    /// return alongside each `SearchNode`, for the tests here that only care about the resulting
    /// nodes.
    fn nodes_only(children: Vec<(SearchNode, Vec<Nogood>)>) -> Vec<SearchNode> {
        children.into_iter().map(|(node, _)| node).collect()
    }

    /// Default options that name `backward`, the strategy every test here is about.
    fn backward() -> PlannerOptions {
        backward_with(BackwardSettings::default())
    }

    fn backward_with(settings: BackwardSettings) -> PlannerOptions {
        PlannerOptions::default().with_strategy(settings)
    }

    fn backward_ordered_by(ordering: planter_fact_store::CandidateOrdering) -> PlannerOptions {
        backward_with(BackwardSettings::default().with_candidate_ordering(Some(ordering)))
    }

    /// What `plan` hands to the backward search for a call with these options.
    fn split(options: &PlannerOptions) -> BackwardOptions<'_> {
        let PlanningStrategy::Backward(settings) = options.strategy() else {
            panic!("the options name another strategy");
        };
        BackwardOptions {
            call: options,
            settings,
        }
    }

    fn var(name: &str) -> Variable {
        Variable::new(name).unwrap()
    }

    fn vterm(name: &str) -> Term {
        Term::Variable(var(name))
    }

    fn cterm(value: &str) -> Term {
        Term::Constant(Constant::str(value).unwrap())
    }

    fn fact(functor: &str, args: Vec<Term>) -> Fact {
        Fact::new(functor, args).unwrap()
    }

    fn gfact(functor: &str, args: &[&str]) -> GroundFact {
        GroundFact::new(functor, args.iter().map(|a| Constant::str(a).unwrap())).unwrap()
    }

    fn cost(value: f64) -> Cost {
        Cost::new(value).unwrap()
    }

    // --- the firewood domain (docs/designs/planner.md's worked trace) ---

    fn get_axe_schema() -> OperatorSchema {
        OperatorSchema::new(
            "GetAxe",
            [],
            [fact("axeAvailable", vec![])],
            [fact("hasAxe", vec![])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(2.0)))
    }

    fn chop_log_schema() -> OperatorSchema {
        OperatorSchema::new(
            "ChopLog",
            [var("tree")],
            [fact("mature", vec![vterm("tree")]), fact("hasAxe", vec![])],
            [
                fact("log", vec![vterm("tree")]),
                fact("felled", vec![vterm("tree")]),
            ],
            [fact("mature", vec![vterm("tree")])],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(4.0)))
    }

    fn make_firewood_schema() -> OperatorSchema {
        OperatorSchema::new(
            "MakeFirewood",
            [var("log")],
            [fact("log", vec![vterm("log")])],
            [fact("hasFirewood", vec![])],
            [fact("log", vec![vterm("log")])],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    fn firewood_schemas() -> SchemaSet {
        SchemaSet::create([get_axe_schema(), chop_log_schema(), make_firewood_schema()]).unwrap()
    }

    fn firewood_initial_state() -> State {
        State::from_facts([
            gfact("mature", &["oak3"]),
            gfact("mature", &["birch7"]),
            gfact("axeAvailable", &[]),
        ])
    }

    fn firewood_goal() -> Goal {
        Goal::of([fact("hasFirewood", vec![])])
    }

    // --- the worked trace: the acceptance test ---

    // With no candidate ordering the planner tries a condition's matching facts in the canonical
    // condition order, ascending (design "Push order" step 2), so it tries `mature(birch7)` before
    // `mature(oak3)`. The worked trace names oak3, so this ordering puts oak3 first the way a host
    // would (`BackwardSettings::candidate_ordering`): descending by rendering — mirrors the C#
    // `PlannerTests.PreferOak3` comparer exactly.
    fn prefer_oak3() -> planter_fact_store::CandidateOrdering {
        planter_fact_store::CandidateOrdering::new(|a, b| b.to_string().cmp(&a.to_string()))
    }

    #[test]
    fn firewood_worked_trace_produces_the_exact_plan_at_cost_seven() {
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let options = backward_ordered_by(prefer_oak3());

        let result = plan(&state, &schemas, &goal, &options);

        let success = result.expect("expected a plan");
        let steps = success.plan().steps();

        assert_eq!(steps.len(), 3);
        assert_eq!(steps[0].schema_name(), "GetAxe");
        assert_eq!(steps[1].schema_name(), "ChopLog");
        assert_eq!(steps[1].arguments(), [Constant::str("oak3").unwrap()]);
        assert_eq!(steps[2].schema_name(), "MakeFirewood");
        assert_eq!(steps[2].arguments(), [Constant::str("oak3").unwrap()]);

        assert_eq!(success.plan().total_cost(), cost(7.0));

        // Step-level ground lists, per the worked trace.
        assert_eq!(steps[0].preconditions(), [gfact("axeAvailable", &[])]);
        assert_eq!(steps[0].add_list(), [gfact("hasAxe", &[])]);
        assert_eq!(steps[0].delete_list(), [] as [GroundFact; 0]);

        assert_eq!(
            steps[1].preconditions(),
            [gfact("mature", &["oak3"]), gfact("hasAxe", &[])]
        );
        assert_eq!(
            steps[1].add_list(),
            [gfact("log", &["oak3"]), gfact("felled", &["oak3"])]
        );
        assert_eq!(steps[1].delete_list(), [gfact("mature", &["oak3"])]);

        assert_eq!(steps[2].preconditions(), [gfact("log", &["oak3"])]);
        assert_eq!(steps[2].add_list(), [gfact("hasFirewood", &[])]);
        assert_eq!(steps[2].delete_list(), [gfact("log", &["oak3"])]);

        assert_eq!(success.diagnostics().closest_goal_set().len(), 0);
        // On success, ClosestGoalSet stays empty but ClosestPartialPlanLength reports the
        // returned plan's own step count — the solution node IS the best node reached (mirrors
        // C#'s `Plan_SuccessDiagnostics_WorkedTrace_ReportsSolutionLengthAndEmptyGoalSet`).
        assert_eq!(success.diagnostics().closest_partial_plan_length(), 3);
    }

    // --- clobber pruning ---

    // A domain where achieving one condition via a "dirty" operator would destroy a condition the
    // plan still needs, forcing the search to prefer a "clean" alternative that doesn't clobber.
    // Goal: safe ∧ mature(oak3). `MakeUnsafe` achieves `safe` but deletes `mature(oak3)`, so any
    // branch regressing `safe` through it must be pruned; `MakeSafe` achieves `safe` without
    // touching `mature`, so it is the only viable route.
    fn clobber_schemas() -> SchemaSet {
        let dirty = OperatorSchema::new(
            "MakeUnsafe",
            [],
            [],
            [fact("safe", vec![])],
            [fact("mature", vec![cterm("oak3")])],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)));

        let clean = OperatorSchema::new("MakeSafe", [], [], [fact("safe", vec![])], [])
            .unwrap()
            .with_cost(ActionCost::Static(cost(1.0)));

        SchemaSet::create([dirty, clean]).unwrap()
    }

    #[test]
    fn clobbering_branch_is_pruned_in_favor_of_the_non_clobbering_operator() {
        let state = State::from_facts([gfact("mature", &["oak3"])]);
        let schemas = clobber_schemas();
        let goal = Goal::of([fact("safe", vec![]), fact("mature", vec![cterm("oak3")])]);
        let options = backward();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        // Only `MakeSafe` may appear: `MakeUnsafe` would clobber `mature(oak3)`, which the goal
        // (resolved against the initial state, and thus protected) still depends on.
        let names: Vec<&str> = success
            .plan()
            .steps()
            .iter()
            .map(PlanStep::schema_name)
            .collect();
        assert_eq!(names, ["MakeSafe"]);
    }

    // --- binding threading ---

    #[test]
    fn plan_steps_carry_the_ground_bindings_the_search_chose() {
        let state = State::from_facts([
            gfact("mature", &["oak3"]),
            gfact("mature", &["birch7"]),
            gfact("axeAvailable", &[]),
        ]);
        let schemas = firewood_schemas();
        let goal = Goal::of([fact("log", vec![vterm("any")])]);
        let options = backward();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        let chop = success
            .plan()
            .steps()
            .iter()
            .find(|step| step.schema_name() == "ChopLog")
            .expect("expected a ChopLog step");
        // Both trees match `mature(?tree)` at the same `f`. With no candidate ordering the planner
        // tries them in the canonical condition order, ascending, so `mature(birch7)` is tried
        // first and is the tree the plan chops.
        assert_eq!(chop.arguments(), [Constant::str("birch7").unwrap()]);
    }

    // --- determinism ---

    #[test]
    fn identical_inputs_produce_identical_plans_across_two_runs() {
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let options = backward();

        let first = plan(&state, &schemas, &goal, &options).expect("expected a plan");
        let second = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        assert_eq!(first.plan(), second.plan());
        assert_eq!(
            first.diagnostics().nodes_expanded(),
            second.diagnostics().nodes_expanded()
        );
    }

    // --- resolve candidate order (change `deterministic-candidate-order`; regressive-planning
    // "Resolve candidates are tried in a specified order" and "A planning result does not depend
    // on how the state was built") ---

    // The spec's world: `Use(?x)` needs `has(?x)` and adds `done`, and the goal is `[done]`. Both
    // `has(a)` and `has(b)` resolve the one precondition at the same `f`, so the candidate pushed
    // first is the one the plan uses.
    fn use_schemas() -> SchemaSet {
        SchemaSet::create([schema_with(
            "Use",
            &["x"],
            vec![fact("has", vec![vterm("x")])],
            vec![fact("done", vec![])],
            vec![],
        )])
        .unwrap()
    }

    fn use_goal() -> Goal {
        Goal::of([fact("done", vec![])])
    }

    // Built `has(b)` then `has(a)`, as the spec writes it. Each call builds a new `has/1` bucket,
    // and a new `HashSet` takes a new hash seed, so every call draws the bucket's enumeration
    // order again. One build shows only one of the two orders; the tests below plan
    // `FRESH_BUILDS` of them so that an order the planner leaves to the store shows up in every
    // run of the suite, not in about half of them.
    fn has_b_then_has_a() -> State {
        State::from_facts([gfact("has", &["b"]), gfact("has", &["a"])])
    }

    const FRESH_BUILDS: usize = 20;

    // What one planning call returned, without the elapsed time: steps, total cost, nodes
    // expanded.
    type UseOutcome = (Vec<String>, Cost, u64);

    // Plans the `Use` world from `FRESH_BUILDS` separately built copies of the state.
    fn use_outcomes_over_fresh_builds(options: &PlannerOptions) -> Vec<UseOutcome> {
        use_outcomes_over_fresh_builds_of(has_b_then_has_a, options)
    }

    // As above, with the state each build makes supplied by the caller, for the tests that give
    // the state a default ordering.
    fn use_outcomes_over_fresh_builds_of(
        build_state: impl Fn() -> State,
        options: &PlannerOptions,
    ) -> Vec<UseOutcome> {
        let schemas = use_schemas();
        let goal = use_goal();
        (0..FRESH_BUILDS)
            .map(|_| {
                let success =
                    plan(&build_state(), &schemas, &goal, options).expect("expected a plan");
                (
                    step_names(&success),
                    success.plan().total_cost(),
                    success.diagnostics().nodes_expanded(),
                )
            })
            .collect()
    }

    fn assert_every_build_plans(outcomes: &[UseOutcome], expected_step: &str) {
        let others: Vec<&Vec<String>> = outcomes
            .iter()
            .map(|(steps, _, _)| steps)
            .filter(|steps| steps.as_slice() != [expected_step])
            .collect();
        assert!(
            others.is_empty(),
            "{} of {} builds of the same state did not plan [{expected_step}]; they planned \
             {others:?}",
            others.len(),
            outcomes.len(),
        );
    }

    #[test]
    fn with_no_candidate_ordering_resolve_tries_matches_in_canonical_order() {
        let outcomes = use_outcomes_over_fresh_builds(&backward());

        assert_every_build_plans(&outcomes, "Use(a)");
    }

    #[test]
    fn a_candidate_ordering_that_ranks_all_facts_equal_falls_back_to_canonical_order() {
        let all_equal =
            planter_fact_store::CandidateOrdering::new(|_, _| std::cmp::Ordering::Equal);
        let options = backward_ordered_by(all_equal);

        let outcomes = use_outcomes_over_fresh_builds(&options);

        assert_every_build_plans(&outcomes, "Use(a)");
    }

    #[test]
    fn the_host_ordering_is_asked_about_each_pair_once_and_not_again_by_the_store() {
        use std::sync::Arc;
        use std::sync::atomic::{AtomicUsize, Ordering};

        // Two matches need one comparison. A store that sorted the bucket first would add another.
        let calls = Arc::new(AtomicUsize::new(0));
        let counted = Arc::clone(&calls);
        let counting = planter_fact_store::CandidateOrdering::new(move |_, _| {
            counted.fetch_add(1, Ordering::Relaxed);
            std::cmp::Ordering::Equal
        });

        let options = backward_ordered_by(counting.clone());
        plan(&has_b_then_has_a(), &use_schemas(), &use_goal(), &options).expect("expected a plan");
        assert_eq!(
            calls.swap(0, Ordering::Relaxed),
            1,
            "an ordering for the call"
        );

        let state = has_b_then_has_a_with_default(counting);
        plan(&state, &use_schemas(), &use_goal(), &backward()).expect("expected a plan");
        assert_eq!(
            calls.load(Ordering::Relaxed),
            1,
            "the state's default ordering"
        );
    }

    #[test]
    fn a_candidate_ordering_that_prefers_a_fact_still_decides_first() {
        // `has(b)` sorts before every other fact; canonical order alone would try `has(a)` first.
        let has_b = gfact("has", &["b"]);
        let prefer_has_b = planter_fact_store::CandidateOrdering::new(move |x, y| {
            (*x != has_b).cmp(&(*y != has_b))
        });
        let options = backward_ordered_by(prefer_has_b);

        let outcomes = use_outcomes_over_fresh_builds(&options);

        assert_every_build_plans(&outcomes, "Use(b)");
    }

    #[test]
    fn a_state_built_twenty_times_plans_identically_each_time() {
        // Asserts agreement only, not which plan: this is the spec's "The same state built twice"
        // scenario, and it must fail whenever the order is left to the store, whatever order a
        // fix chooses. Twenty builds of two facts agree by chance about once in 100,000 runs.
        let outcomes = use_outcomes_over_fresh_builds(&backward());

        assert_eq!(outcomes.len(), 20);
        let first = &outcomes[0];
        let differing = outcomes.iter().filter(|outcome| *outcome != first).count();
        assert_eq!(
            differing, 0,
            "{differing} of 20 builds of the same state returned a result different from the \
             first build's {first:?}; all twenty were {outcomes:?}",
        );
    }

    // --- a state's default ordering (regressive-planning "A state's default ordering is the
    // host's ordering when the call supplies none"; design D7) ---

    fn rank_all_facts_equal() -> planter_fact_store::CandidateOrdering {
        planter_fact_store::CandidateOrdering::new(|_, _| std::cmp::Ordering::Equal)
    }

    // `has(b)` sorts before every other fact; canonical order alone would try `has(a)` first.
    fn prefer_has_b() -> planter_fact_store::CandidateOrdering {
        let has_b = gfact("has", &["b"]);
        planter_fact_store::CandidateOrdering::new(move |x, y| (*x != has_b).cmp(&(*y != has_b)))
    }

    // The same two facts in the same order as `has_b_then_has_a`, with a default ordering. Each
    // call builds a new bucket, as there.
    fn has_b_then_has_a_with_default(ordering: planter_fact_store::CandidateOrdering) -> State {
        State::from_facts_with_ordering(
            [gfact("has", &["b"]), gfact("has", &["a"])],
            Some(ordering),
        )
    }

    #[test]
    fn a_state_default_ordering_that_ranks_all_facts_equal_falls_back_to_canonical_order() {
        // No ordering for the call, so the state's default is the host's ordering. It ranks the
        // two facts equal, and the canonical order must break that tie: the store leaves it in
        // hash order.
        let outcomes = use_outcomes_over_fresh_builds_of(
            || has_b_then_has_a_with_default(rank_all_facts_equal()),
            &backward(),
        );

        assert_every_build_plans(&outcomes, "Use(a)");
    }

    #[test]
    fn a_state_default_ordering_that_prefers_a_fact_decides_first() {
        // No ordering for the call. Sorting by the canonical order alone here would override the
        // state's default and plan `Use(a)`.
        let outcomes = use_outcomes_over_fresh_builds_of(
            || has_b_then_has_a_with_default(prefer_has_b()),
            &backward(),
        );

        assert_every_build_plans(&outcomes, "Use(b)");
    }

    #[test]
    fn an_ordering_for_the_call_replaces_the_state_default_ordering() {
        // The call's ordering ranks the two facts equal, so the canonical order decides. The
        // state's default, which prefers `has(b)`, is not consulted as a second key.
        let options = backward_ordered_by(rank_all_facts_equal());

        let outcomes = use_outcomes_over_fresh_builds_of(
            || has_b_then_has_a_with_default(prefer_has_b()),
            &options,
        );

        assert_every_build_plans(&outcomes, "Use(a)");
    }

    // --- results that used to depend on fact order (regressive-planning "A planning result does
    // not depend on how the state was built"; the worlds of corpus `fact-order-nodes` and
    // `fact-order-iteration-cap`, whose node count the corpus cannot carry) ---

    // `S1`'s precondition `p0(?x)` matches `p0(b)` and `p0(c)`. With `p0(b)` tried first the
    // search accepts `S0(c), S2(c), S1(c)` on its sixth expansion; with `p0(c)` first, its fifth.
    fn node_count_schemas() -> SchemaSet {
        let x = || vec![vterm("x")];
        SchemaSet::create([
            schema_with("S0", &["x"], vec![], vec![fact("p2", x())], vec![]),
            schema_with(
                "S1",
                &["x"],
                vec![fact("p2", x()), fact("p0", x())],
                vec![fact("p3", x())],
                vec![],
            ),
            schema_with(
                "S2",
                &["x"],
                vec![fact("p2", x())],
                vec![fact("p4", x())],
                vec![],
            ),
        ])
        .unwrap()
    }

    fn node_count_goal() -> Goal {
        Goal::of([fact("p4", vec![cterm("c")]), fact("p3", vec![vterm("x")])])
    }

    // The two orders the corpus twins write the facts in. Each call builds new buckets, so the
    // tests below build `FRESH_BUILDS` of each, as the `Use` tests do.
    fn node_count_states() -> [State; 2] {
        let (b, c, a) = (
            gfact("p0", &["b"]),
            gfact("p0", &["c"]),
            gfact("p2", &["a"]),
        );
        [
            State::from_facts([b.clone(), c.clone(), a.clone()]),
            State::from_facts([c, b, a]),
        ]
    }

    #[test]
    fn the_node_count_world_plans_in_six_nodes_from_either_fact_order() {
        let schemas = node_count_schemas();
        let goal = node_count_goal();

        for _ in 0..FRESH_BUILDS {
            for state in node_count_states() {
                let success = plan(&state, &schemas, &goal, &backward()).expect("expected a plan");

                assert_eq!(step_names(&success), ["S0(c)", "S2(c)", "S1(c)"]);
                assert_eq!(success.plan().total_cost(), Cost::new(3.0).unwrap());
                assert_eq!(success.diagnostics().nodes_expanded(), 6);
            }
        }
    }

    #[test]
    fn an_iteration_cap_of_five_trips_in_the_node_count_world_from_either_fact_order() {
        let schemas = node_count_schemas();
        let goal = node_count_goal();
        let options = backward().with_max_iterations(Some(5));

        for _ in 0..FRESH_BUILDS {
            for state in node_count_states() {
                let failure =
                    plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

                assert_eq!(failure.kind(), PlanningFailureKind::IterationLimitReached);
                assert_eq!(failure.diagnostics().nodes_expanded(), 5);
            }
        }
    }

    // The scenario "A failure's diagnostics". `p0(?x)` matches `p0(b)` and `p0(c)`, and the
    // resolve child tried first is the one expanded before a cap of two trips. Its `r(b)` or
    // `r(c)` is regressed into `Sb` or `Sc`, which leaves `ub` or `wc` as the closest goal set.
    // The canonical order tries `p0(b)` first, so the set is `[ub]` from either fact order; left
    // to the store it was `[wc]` in about half of the builds.
    #[test]
    fn a_tripped_cap_reports_the_same_closest_goal_set_from_either_fact_order() {
        let schemas = SchemaSet::create([
            schema_with(
                "Sb",
                &[],
                vec![fact("ub", vec![])],
                vec![fact("r", vec![cterm("b")])],
                vec![],
            ),
            schema_with(
                "Sc",
                &[],
                vec![fact("wc", vec![])],
                vec![fact("r", vec![cterm("c")])],
                vec![],
            ),
        ])
        .unwrap();
        let goal = Goal::of([fact("p0", vec![vterm("x")]), fact("r", vec![vterm("x")])]);
        let options = backward().with_max_iterations(Some(2));
        let (b, c) = (gfact("p0", &["b"]), gfact("p0", &["c"]));
        let rest = [gfact("ub", &[]), gfact("wc", &[])];

        for _ in 0..FRESH_BUILDS {
            for p0 in [[b.clone(), c.clone()], [c.clone(), b.clone()]] {
                let state = State::from_facts(p0.into_iter().chain(rest.clone()));

                let failure =
                    plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

                assert_eq!(failure.kind(), PlanningFailureKind::IterationLimitReached);
                assert_eq!(failure.diagnostics().nodes_expanded(), 2);
                assert_eq!(
                    failure.diagnostics().closest_goal_set(),
                    [fact("ub", vec![])]
                );
                assert_eq!(failure.diagnostics().closest_partial_plan_length(), 1);
            }
        }
    }

    // --- goal-already-satisfied fast path ---

    #[test]
    fn a_reported_cost_is_the_function_of_the_final_arguments() {
        // `Chop` is regressed from `log(?any)`, so its first price comes before the tree is known.
        let asked = Arc::new(AtomicU64::new(0));
        let seen = Arc::clone(&asked);
        let chop = OperatorSchema::new(
            "Chop",
            [var("tree")],
            [fact("mature", vec![vterm("tree")])],
            [fact("log", vec![vterm("tree")])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Computed(Arc::new(
            move |arguments, _| match arguments.get("tree").known() {
                Some(tree) if *tree == Constant::str("oak3").unwrap() => cost(2.0),
                Some(_) => cost(9.0),
                None => {
                    seen.fetch_add(1, AtomicOrdering::Relaxed);
                    cost(1.0)
                }
            },
        )));
        let state = State::from_facts([gfact("mature", &["oak3"])]);
        let goal = Goal::of([fact("log", vec![vterm("any")])]);
        let schemas = SchemaSet::create([chop]).unwrap();

        let success = plan(&state, &schemas, &goal, &backward()).expect("expected a plan");

        assert!(asked.load(AtomicOrdering::Relaxed) > 0);
        assert_eq!(success.plan().steps()[0].cost(), cost(2.0));
        assert_eq!(success.plan().total_cost(), cost(2.0));
    }

    #[test]
    fn goal_already_satisfied_returns_an_empty_plan_at_zero_cost() {
        let state = State::from_facts([gfact("hasFirewood", &[])]);
        let schemas = SchemaSet::create([]).unwrap();
        let goal = firewood_goal();
        let options = backward();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        assert!(success.plan().is_empty());
        assert_eq!(success.plan().total_cost(), Cost::ZERO);
        assert_eq!(success.diagnostics().nodes_expanded(), 0);
    }

    // --- search exhausted ---

    #[test]
    fn unsatisfiable_goal_with_no_schemas_exhausts_the_search() {
        let state = State::empty();
        let schemas = SchemaSet::create([]).unwrap();
        let goal = Goal::of([fact("hasFirewood", vec![])]);
        let options = backward();

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
    }

    #[test]
    fn goal_with_no_applicable_schema_exhausts_the_search() {
        let state = State::from_facts([gfact("mature", &["oak3"])]);
        let schemas = firewood_schemas();
        let goal = Goal::of([fact("hasWings", vec![])]);
        let options = backward();

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
    }

    #[test]
    fn search_exhausted_with_no_length_cap_reports_plan_length_bound_pruned_false() {
        // Distinctness the design requires: exhaustion with no length cap in play means
        // "provably no plan", not "no plan within an artificial cap" — the flag must read false
        // here, unlike the capped-exhaustion case below (mirrors C#'s
        // `Plan_SearchExhausted_WithNoLengthCap_ReportsPlanLengthBoundPrunedFalse`).
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = Goal::of([fact("hasCabin", vec![])]);
        let options = backward();

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
        assert!(!failure.diagnostics().plan_length_bound_pruned());
    }

    // --- iteration limit ---

    #[test]
    fn tiny_iteration_limit_on_a_big_search_reaches_the_iteration_limit() {
        let state = State::empty();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let options = backward().with_max_iterations(Some(1));

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::IterationLimitReached);
        assert!(failure.diagnostics().nodes_expanded() >= 1);
    }

    // --- timeout ---

    struct FixedClock(std::sync::atomic::AtomicU64, std::time::Instant);
    impl Clock for FixedClock {
        fn now(&self) -> std::time::Instant {
            self.1 + Duration::from_millis(self.0.fetch_add(1, AtomicOrdering::Relaxed))
        }
    }

    #[test]
    fn timeout_is_reached_before_a_plan_is_found() {
        let state = State::empty();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let clock = Arc::new(FixedClock(AtomicU64::new(0), std::time::Instant::now()));
        let options = backward()
            .with_timeout(Some(Duration::from_millis(1)))
            .with_clock(clock);

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::TimeoutReached);
    }

    // A `Clock` test double with no real waiting: `now()` returns `start + 0ms, start + 1ms,
    // start + 2ms, ...` on successive calls, one call per timeout check (`start` itself is
    // established by one extra call before the loop begins), so a caller can predict exactly
    // which check crosses a given timeout — mirrors C#'s `SteppingTimeProvider` and
    // `Plan_TimeoutElapses_ReturnsTimeoutReachedWithNoRealWaiting`.
    struct SteppingClock(std::sync::atomic::AtomicU64, std::time::Instant);
    impl Clock for SteppingClock {
        fn now(&self) -> std::time::Instant {
            self.1 + Duration::from_millis(self.0.fetch_add(1, AtomicOrdering::Relaxed))
        }
    }

    #[test]
    fn timeout_trips_at_exactly_the_predicted_check_with_no_real_waiting() {
        // One `now()` call establishes `start`; from then on, exactly one more call happens per
        // timeout check (`max_iterations` is disabled so it never short-circuits first), and the
        // k-th check reads `start + k` ms. The checks run before each pop, before each condition
        // is selected, and before each candidate. So the root's pop reads 1 ms, the selection of
        // `hasFirewood` reads 2 ms, and its first candidate (the `MakeFirewood` regress) reads
        // 3 ms: a 3 ms budget trips there, inside the first expansion, with the root the only
        // node created. Before the checks inside an expansion existed, the third check was the
        // third pop, and this test expected 2 nodes expanded.
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let clock = Arc::new(SteppingClock(AtomicU64::new(0), std::time::Instant::now()));
        let options = backward()
            .with_max_iterations(None)
            .with_timeout(Some(Duration::from_millis(3)))
            .with_clock(clock);

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::TimeoutReached);
        assert_eq!(failure.diagnostics().nodes_expanded(), 1);
        assert_eq!(failure.diagnostics().nodes_created(), 1);
    }

    // --- cancellation ---

    #[test]
    fn pre_cancelled_token_reports_cancelled_before_any_expansion() {
        let state = State::empty();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let token = CancellationToken::new();
        token.cancel();
        let options = backward().with_cancellation(token);

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
        assert_eq!(failure.diagnostics().nodes_expanded(), 0);
    }

    #[test]
    fn pre_cancelled_token_and_zero_max_iterations_reports_cancelled_pinning_checkpoint_order() {
        // A host's explicit cancellation always outranks a passive bound reached at the same
        // instant — cancellation is checked first at the per-iteration checkpoint (mirrors C#'s
        // `Plan_PreCancelledTokenAndMaxIterationsZero_ReturnsCancelled_PinningCheckpointOrder`).
        let state = State::empty();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let token = CancellationToken::new();
        token.cancel();
        let options = backward()
            .with_max_iterations(Some(0))
            .with_cancellation(token);

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::Cancelled);
    }

    // --- max plan length ---

    #[test]
    fn max_plan_length_prunes_branches_and_sets_the_diagnostic_flag() {
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let options = backward().with_max_plan_length(Some(1));

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
        assert!(failure.diagnostics().plan_length_bound_pruned());
    }

    #[test]
    fn max_plan_length_exactly_sufficient_still_succeeds() {
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let options = backward().with_max_plan_length(Some(3));

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        assert_eq!(success.plan().steps().len(), 3);
    }

    // --- unground plan step (ADR-0005) ---

    // `Explore(?to)` — precondition `hasMap`, add `visited(?to)` — passes the bindable-parameter
    // rule (`?to` is in the add list) but cannot ground against the existential goal
    // `visited(?somewhere)`: resolving the goal condition against `visited(?to)` binds `?to` to
    // the goal's own variable, and nothing ever pins it to a constant. Mirrors
    // `corpus/Failures/unground-plan-step.json` and the ADR-0005 spike.
    fn explore_schema() -> OperatorSchema {
        OperatorSchema::new(
            "Explore",
            [var("to")],
            [fact("hasMap", vec![])],
            [fact("visited", vec![vterm("to")])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    #[test]
    fn explore_against_an_unpinned_existential_goal_returns_ungrounded_plan_step_naming_schema_and_parameter()
     {
        let state = State::from_facts([gfact("hasMap", &[])]);
        let schemas = SchemaSet::create([explore_schema()]).unwrap();
        let goal = Goal::of([fact("visited", vec![vterm("somewhere")])]);
        let options = backward();

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::UngroundPlanStep);
        let ungrounded = failure
            .ungrounded()
            .expect("UngroundPlanStep must carry an UngroundedStep payload");
        assert_eq!(ungrounded.schema_name(), "Explore");
        assert_eq!(ungrounded.offending_symbol(), "?to");
    }

    #[test]
    fn ungrounded_plan_step_failure_carries_non_empty_diagnostics() {
        let state = State::from_facts([gfact("hasMap", &[])]);
        let schemas = SchemaSet::create([explore_schema()]).unwrap();
        let goal = Goal::of([fact("visited", vec![vterm("somewhere")])]);
        let options = backward();

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        // The solution node was reached, so at least one node was expanded and the diagnostics'
        // closest-goal-set/closest-partial-plan-length are built the same way the success path
        // builds them: empty open set, plan length equal to the (unusable) solution's own length.
        assert!(failure.diagnostics().nodes_expanded() >= 1);
        assert_eq!(failure.diagnostics().closest_goal_set().len(), 0);
        assert_eq!(failure.diagnostics().closest_partial_plan_length(), 1);
    }

    fn visit_known_schema() -> OperatorSchema {
        OperatorSchema::new(
            "VisitKnown",
            [var("x")],
            [fact("known", vec![vterm("x")])],
            [fact("visited", vec![vterm("x")])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(5.0)))
    }

    #[test]
    fn a_cheaper_unground_solution_is_skipped_for_a_later_groundable_one() {
        let state = State::from_facts([gfact("hasMap", &[]), gfact("known", &["a"])]);
        let schemas = SchemaSet::create([explore_schema(), visit_known_schema()]).unwrap();
        let goal = Goal::of([fact("visited", vec![vterm("s")])]);
        let options = backward();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        let steps = success.plan().steps();
        assert_eq!(steps.len(), 1);
        assert_eq!(steps[0].schema_name(), "VisitKnown");
        assert_eq!(steps[0].arguments(), [Constant::str("a").unwrap()]);
        assert_eq!(success.plan().total_cost(), cost(5.0));
    }

    #[test]
    fn a_bound_tripped_after_a_skipped_unground_solution_carries_no_payload() {
        let state = State::from_facts([gfact("hasMap", &[]), gfact("known", &["a"])]);
        let schemas = SchemaSet::create([explore_schema(), visit_known_schema()]).unwrap();
        let goal = Goal::of([fact("visited", vec![vterm("s")])]);
        // Expansions: the root, Explore's regressed child, then Explore's unground solution node,
        // which is skipped. The limit trips before VisitKnown's child is dequeued.
        let options = backward().with_max_iterations(Some(3));

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::IterationLimitReached);
        assert_eq!(failure.diagnostics().nodes_expanded(), 3);
        assert!(failure.ungrounded().is_none());
    }

    #[test]
    fn a_normal_successful_plan_still_returns_a_plan_not_a_regression() {
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let options = backward();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        assert!(!success.plan().is_empty());
    }

    #[test]
    fn every_other_failure_kind_carries_no_ungrounded_payload() {
        let state = State::empty();
        let schemas = SchemaSet::create([]).unwrap();
        let goal = Goal::of([fact("hasFirewood", vec![])]);
        let options = backward();

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
        assert!(failure.ungrounded().is_none());
    }

    // --- Epic 14: step reuse in regression (ADR-0008) ---

    // A 20-mature-tree woodcutter state, per the design's "What the spike measured" table:
    // `GetAxe` (2), `ChopLog(?tree)` (4; adds `log`/`felled`, deletes `mature`), `MakeFirewood`
    // (1), with `mature(tree0)` .. `mature(tree19)` and `axeAvailable`.
    fn woodcutter_20_tree_state() -> State {
        let mut facts: Vec<GroundFact> = (0..20)
            .map(|i| gfact("mature", &[&format!("tree{i}")]))
            .collect();
        facts.push(gfact("axeAvailable", &[]));
        State::from_facts(facts)
    }

    #[test]
    fn one_chop_serves_two_goal_conditions() {
        // Design Spec Deltas, "One chop serves two goal conditions": `ChopLog(tree7)` achieves
        // both `log(?log)` (which `MakeFirewood` needs) and the ground `felled(tree7)`, so a
        // regress that discharges both makes the three-step plan reachable where the
        // pre-Epic-14 planner (discharging only the selected condition) returned
        // `SearchExhausted` after 3 expansions.
        let state = woodcutter_20_tree_state();
        let schemas = firewood_schemas();
        let goal = Goal::of([
            fact("hasFirewood", vec![]),
            fact("felled", vec![cterm("tree7")]),
        ]);
        let options = backward();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        let names: Vec<&str> = success
            .plan()
            .steps()
            .iter()
            .map(PlanStep::schema_name)
            .collect();
        assert_eq!(names, ["GetAxe", "ChopLog", "MakeFirewood"]);
        assert_eq!(
            success.plan().steps()[1].arguments(),
            [Constant::str("tree7").unwrap()]
        );
        assert_eq!(
            success.plan().steps()[2].arguments(),
            [Constant::str("tree7").unwrap()]
        );
        assert_eq!(success.plan().total_cost(), cost(7.0));
    }

    #[test]
    fn a_reused_step_is_charged_once() {
        // Design Spec Deltas, "A reused step is charged once": the two chops share the single
        // `GetAxe` that unlocks both, instead of each regressing its own copy (cost 12, two
        // `GetAxe` steps, under the pre-Epic-14 planner).
        let state = woodcutter_20_tree_state();
        let schemas = firewood_schemas();
        let goal = Goal::of([
            fact("felled", vec![cterm("tree1")]),
            fact("felled", vec![cterm("tree2")]),
        ]);
        let options = backward();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");
        let steps = success.plan().steps();

        assert_eq!(steps.len(), 3);
        assert_eq!(success.plan().total_cost(), cost(10.0));

        let get_axe_count = steps
            .iter()
            .filter(|step| step.schema_name() == "GetAxe")
            .count();
        assert_eq!(get_axe_count, 1);

        let mut chopped: Vec<String> = steps
            .iter()
            .filter(|step| step.schema_name() == "ChopLog")
            .map(|step| step.arguments()[0].to_string())
            .collect();
        chopped.sort();
        assert_eq!(chopped, ["tree1".to_string(), "tree2".to_string()]);
    }

    // A schema whose add list binds a shared variable two different ways: `Make(?y)` with
    // precondition `ready(?y)`, adding `p(?y)` and `q(?y)`. Design Spec Deltas, "A forced binding
    // does not destroy the only plan" — greedy (unconditional) discharge would force `?y ↦ a`
    // from `q(a)` and lose the only route to `p(?x)`; the fork keeps it.
    fn make_schema() -> OperatorSchema {
        OperatorSchema::new(
            "Make",
            [var("y")],
            [fact("ready", vec![vterm("y")])],
            [fact("p", vec![vterm("y")]), fact("q", vec![vterm("y")])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    #[test]
    fn a_forced_binding_does_not_destroy_the_only_plan() {
        let state = State::from_facts([gfact("ready", &["b"]), gfact("q", &["a"])]);
        let schemas = SchemaSet::create([make_schema()]).unwrap();
        let goal = Goal::of([fact("p", vec![vterm("x")]), fact("q", vec![cterm("a")])]);
        let options = backward();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");
        let steps = success.plan().steps();

        assert_eq!(steps.len(), 1);
        assert_eq!(steps[0].schema_name(), "Make");
        assert_eq!(steps[0].arguments(), [Constant::str("b").unwrap()]);
    }

    // `Refresh(?x)` has no preconditions, adds `p(?x)` and `q(?x)`, and deletes `p(?x)` — within
    // one action the add wins (`result = (state − deletes) ∪ adds`), so the clobber check must
    // not probe deletes against a condition this same instance discharges. Design Spec Deltas,
    // "An instance that re-adds what it deletes is not pruned".
    fn refresh_schema() -> OperatorSchema {
        OperatorSchema::new(
            "Refresh",
            [var("x")],
            [],
            [fact("p", vec![vterm("x")]), fact("q", vec![vterm("x")])],
            [fact("p", vec![vterm("x")])],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    #[test]
    fn an_instance_that_re_adds_what_it_deletes_is_not_pruned() {
        let state = State::empty();
        let schemas = SchemaSet::create([refresh_schema()]).unwrap();
        let goal = Goal::of([fact("q", vec![cterm("a")]), fact("p", vec![cterm("a")])]);
        let options = backward();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");
        let steps = success.plan().steps();

        assert_eq!(steps.len(), 1);
        assert_eq!(steps[0].schema_name(), "Refresh");
        assert_eq!(steps[0].arguments(), [Constant::str("a").unwrap()]);
        assert_eq!(success.plan().total_cost(), cost(1.0));
    }

    // --- F1 and F2 (planner-completeness-audit-followups, design D1 and D2) ---

    fn schema_with(
        name: &str,
        params: &[&str],
        pre: Vec<Fact>,
        add: Vec<Fact>,
        delete: Vec<Fact>,
    ) -> OperatorSchema {
        OperatorSchema::new(name, params.iter().map(|p| var(p)), pre, add, delete)
            .unwrap()
            .with_cost(ActionCost::Static(cost(1.0)))
    }

    // `Refresh`-style domain: `Op1` needs `q` and adds `s`; two decoys also add `s` behind an
    // unsatisfiable precondition. With three achievers of `s` against one of `p(a)`'s resolution,
    // the default selection rule picks `p(a)` first, so it is resolved against the state and
    // protected before `s` is regressed (see the corpus description).
    fn refresh_domain(refresh: OperatorSchema) -> SchemaSet {
        SchemaSet::create([
            refresh,
            schema_with(
                "Op1",
                &[],
                vec![fact("q", vec![])],
                vec![fact("s", vec![])],
                vec![],
            ),
            schema_with(
                "Dec1",
                &[],
                vec![fact("never", vec![])],
                vec![fact("s", vec![])],
                vec![],
            ),
            schema_with(
                "Dec2",
                &[],
                vec![fact("never", vec![])],
                vec![fact("s", vec![])],
                vec![],
            ),
        ])
        .unwrap()
    }

    fn step_names(success: &PlanningSuccess) -> Vec<String> {
        success
            .plan()
            .steps()
            .iter()
            .map(ToString::to_string)
            .collect()
    }

    #[test]
    fn a_free_discharge_keeps_the_branch_that_grounds_the_plan() {
        // F1: `Mk` (pre `k`) adds `g` and `h(a)`; `Sx(?x)` adds `h(?x)` and `k`; goal `[g, h(a)]`.
        // Regressing `Mk` for `g` freely discharges `h(a)`. Only the kept branch lets `Sx(?x)`
        // regress for `h(a)` and bind `?x ↦ a`; the relaxed branch reaches `Sx(?x)` for `k`
        // alone and ends unground.
        let schemas = SchemaSet::create([
            schema_with(
                "Mk",
                &[],
                vec![fact("k", vec![])],
                vec![fact("g", vec![]), fact("h", vec![cterm("a")])],
                vec![],
            ),
            schema_with(
                "Sx",
                &["x"],
                vec![],
                vec![fact("h", vec![vterm("x")]), fact("k", vec![])],
                vec![],
            ),
        ])
        .unwrap();
        let goal = Goal::of([fact("g", vec![]), fact("h", vec![cterm("a")])]);
        for branching in [false, true] {
            let options = backward_with(
                BackwardSettings::default().with_branch_over_tied_conditions(branching),
            );
            let success =
                plan(&State::empty(), &schemas, &goal, &options).expect("expected a plan");
            assert_eq!(step_names(&success), ["Sx(a)", "Mk"]);
            assert_eq!(success.plan().total_cost(), cost(2.0));
        }
    }

    #[test]
    fn a_step_that_re_adds_a_protected_ground_condition_is_not_pruned() {
        // F2 ground: state `{p(a), fuel}`; `Refresh` (pre `fuel`) adds `p(a)`, `q` and deletes
        // `p(a)`, `fuel`; goal `[p(a), s]`. `p(a)` resolves against the state and becomes
        // protected; `Refresh` then re-adds it, so the add wins and the delete must not prune.
        let state = State::from_facts([gfact("p", &["a"]), gfact("fuel", &[])]);
        let schemas = refresh_domain(schema_with(
            "Refresh",
            &[],
            vec![fact("fuel", vec![])],
            vec![fact("p", vec![cterm("a")]), fact("q", vec![])],
            vec![fact("p", vec![cterm("a")]), fact("fuel", vec![])],
        ));
        let goal = Goal::of([fact("p", vec![cterm("a")]), fact("s", vec![])]);
        for branching in [false, true] {
            let options = backward_with(
                BackwardSettings::default().with_branch_over_tied_conditions(branching),
            );
            let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");
            assert_eq!(step_names(&success), ["Refresh", "Op1"]);
            assert_eq!(success.plan().total_cost(), cost(2.0));
        }
    }

    #[test]
    fn a_step_that_re_adds_a_protected_condition_through_a_binding_is_not_pruned() {
        // F2 binding: `Refresh2(?y)` (pre `fuel`, `r(?y)`) adds `p(?y)`, `q` and deletes `p(a)`,
        // `fuel`; state also holds `r(a)`. At probe time `p(?y)` only unifies with the protected
        // `p(a)`; the discharging branch binds `?y ↦ a` and drops `p(a)` from `protected`.
        let state = State::from_facts([gfact("p", &["a"]), gfact("r", &["a"]), gfact("fuel", &[])]);
        let schemas = refresh_domain(schema_with(
            "Refresh2",
            &["y"],
            vec![fact("fuel", vec![]), fact("r", vec![vterm("y")])],
            vec![fact("p", vec![vterm("y")]), fact("q", vec![])],
            vec![fact("p", vec![cterm("a")]), fact("fuel", vec![])],
        ));
        let goal = Goal::of([fact("p", vec![cterm("a")]), fact("s", vec![])]);
        for branching in [false, true] {
            let options = backward_with(
                BackwardSettings::default().with_branch_over_tied_conditions(branching),
            );
            let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");
            assert_eq!(step_names(&success), ["Refresh2(a)", "Op1"]);
            assert_eq!(success.plan().total_cost(), cost(2.0));
        }
    }

    // A schema adding `q`, `o(a)`, and `p(a)` with no preconditions or deletes, used to observe
    // the walk order over `open` and `protected` through direct `regress_move` calls.
    fn adds_open_and_protected_schema() -> OperatorSchema {
        schema_with(
            "AddsAll",
            &[],
            vec![],
            vec![
                fact("q", vec![]),
                fact("o", vec![cterm("a")]),
                fact("p", vec![cterm("a")]),
            ],
            vec![],
        )
    }

    #[test]
    fn the_protected_walk_follows_the_open_walk_in_push_order() {
        // Open `[q, o(a)]`, protected `[p(a)]`, selected `q`. Design D3: the walk visits `o(a)`
        // then `p(a)`, and per condition pushes the discharge before the kept branch, so the
        // depth-first product is (open, protected) = discharge/discharge, discharge/kept,
        // kept/discharge, kept/kept. Were the protected condition walked first the middle two
        // would swap.
        let schemas = SchemaSet::create([adds_open_and_protected_schema()]).unwrap();
        let node = SearchNode {
            open: vec![fact("q", vec![]), fact("o", vec![cterm("a")])],
            protected: vec![fact("p", vec![cterm("a")])],
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };
        let children = nodes_only(run_regress_move(
            &node,
            &fact("q", vec![]),
            &[fact("o", vec![cterm("a")])],
            &State::empty(),
            &schemas,
            &backward(),
        ));
        let shape: Vec<(usize, usize)> = children
            .iter()
            .map(|child| (child.open.len(), child.protected.len()))
            .collect();
        assert_eq!(shape, [(0, 0), (0, 1), (1, 0), (1, 1)]);
    }

    #[test]
    fn a_discharged_protected_condition_is_not_probed_but_a_kept_one_is() {
        // `Refresh` deletes `p(a)` and adds it back. Protected `p(a)`: the discharging branch
        // drops it from `protected` (and does not move it to `open`) and is not probed; the kept
        // branch is probed, the delete is identical to the protected fact, and it is pruned.
        let schemas = SchemaSet::create([schema_with(
            "Refresh",
            &[],
            vec![],
            vec![fact("p", vec![cterm("a")]), fact("q", vec![])],
            vec![fact("p", vec![cterm("a")])],
        )])
        .unwrap();
        let node = SearchNode {
            open: vec![fact("q", vec![])],
            protected: vec![fact("p", vec![cterm("a")])],
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };
        let children = nodes_only(run_regress_move(
            &node,
            &fact("q", vec![]),
            &[],
            &State::empty(),
            &schemas,
            &backward(),
        ));
        assert_eq!(children.len(), 1, "only the discharging branch survives");
        assert_eq!(children[0].protected.len(), 0);
        assert_eq!(children[0].open.len(), 0);
    }

    // --- discharge mechanics: direct `regress_move` probes ---

    // Drains every node `regress_move` pushes, in FIFO order (matching the heap's own tie-break),
    // without touching `Search`'s diagnostics bookkeeping — these tests care only about which
    // children a regress move produces, not about `f`/`h` ordering.
    // Returns each surviving child paired with its nogoods pulled from `search`'s side ledger
    // (ADR-0009's constraints no longer live on `SearchNode` itself — see that struct's doc
    // comment) so tests can assert on both in one place, same as when they lived on the node.
    fn run_regress_move(
        node: &SearchNode,
        condition: &Fact,
        open_without_condition: &[Fact],
        initial_state: &State,
        schemas: &SchemaSet,
        options: &PlannerOptions,
    ) -> Vec<(SearchNode, Vec<Nogood>)> {
        run_regress_move_with_parent_nogoods(
            node,
            condition,
            open_without_condition,
            initial_state,
            schemas,
            options,
            &[],
        )
    }

    // As `run_regress_move`, but passes `node_nogoods` as the node's own nogoods — the caller's
    // stand-in for what an earlier move would have recorded on this node.
    fn run_regress_move_with_parent_nogoods(
        node: &SearchNode,
        condition: &Fact,
        open_without_condition: &[Fact],
        initial_state: &State,
        schemas: &SchemaSet,
        options: &PlannerOptions,
        node_nogoods: &[Nogood],
    ) -> Vec<(SearchNode, Vec<Nogood>)> {
        let mut search = Search {
            heap: BinaryHeap::new(),
            sequence: 0,
            nodes_expanded: 0,
            plan_length_bound_pruned: false,
            best_open: Vec::new(),
            best_plan_length: 0,
            best_h: f64::INFINITY,
            best_f: f64::INFINITY,
            nogood_ledger: HashMap::new(),
            revisit_limit: None,
            withheld: false,
        };
        regress_move(
            node,
            condition,
            open_without_condition,
            initial_state,
            schemas,
            &split(options),
            &mut search,
            node_nogoods,
            options.clock().now(),
            &[],
            0,
        )
        .expect("no bound trips in these probes");
        let mut nodes = Vec::new();
        while let Some(Reverse(entry)) = search.heap.pop() {
            nodes.push(entry.node);
        }
        // Push order, i.e. sequence order (design D3), not heap-pop order.
        nodes.sort_by_key(|node| node.sequence);
        nodes
            .into_iter()
            .map(|node| {
                let nogoods = search.nogoods_for(node.sequence).to_vec();
                (node, nogoods)
            })
            .collect()
    }

    #[test]
    fn a_free_discharge_forks_into_a_discharged_child_pushed_before_the_kept_child() {
        // Selected condition `q(a)` regressed through `Make(?y)` (no deletes) binds `?y ↦ a`; the
        // remaining open condition `p(a)` then unifies with `Make`'s own `p(?y)` effect under that
        // SAME binding — no new binding, so it is a free discharge. Design D1: every match forks,
        // free ones included, because the kept `p(a)` is still a binding site for a later
        // instance (the F1 shape). Two children: `[ready(?y)]` (discharged) pushed first, then
        // `[p(a), ready(?y)]` (kept) — design D3 push order.
        let schemas = SchemaSet::create([make_schema()]).unwrap();
        let node = SearchNode {
            open: vec![fact("q", vec![cterm("a")]), fact("p", vec![cterm("a")])],
            protected: Vec::new(),
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };
        let condition = fact("q", vec![cterm("a")]);
        let open_without_condition = [fact("p", vec![cterm("a")])];
        let state = State::empty();
        let options = backward();

        let children: Vec<SearchNode> = nodes_only(run_regress_move(
            &node,
            &condition,
            &open_without_condition,
            &state,
            &schemas,
            &options,
        ));

        assert_eq!(
            children.len(),
            2,
            "expected the discharged child and the kept child"
        );
        // `run_regress_move` returns children in sequence (push) order.
        assert_eq!(children[0].open.len(), 1);
        assert_eq!(children[0].open[0].functor(), "ready");
        assert_eq!(children[1].open.len(), 2);
        assert!(children[1].open.iter().any(|f| f.functor() == "p"));
    }

    #[test]
    fn a_binding_introducing_discharge_keeps_a_reachable_not_discharged_branch() {
        // Selected condition `q(a)` regressed through `Make(?y)` binds `?y ↦ a`; the remaining
        // open condition `p(?x)` then unifies with `Make`'s `p(?y)` effect (i.e. `p(a)`) under
        // that binding, but only by ALSO binding `?x ↦ a` — a new binding, so this must fork:
        // one child discharges `p(?x)` (its open drops to just the precondition), one leaves it
        // open (its open keeps `p(?x)` alongside the precondition) — the case that greedy
        // discharge loses (design Spec Deltas, "A forced binding does not destroy the only
        // plan").
        let schemas = SchemaSet::create([make_schema()]).unwrap();
        let node = SearchNode {
            open: vec![fact("p", vec![vterm("x")]), fact("q", vec![cterm("a")])],
            protected: Vec::new(),
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };
        let condition = fact("q", vec![cterm("a")]);
        let open_without_condition = [fact("p", vec![vterm("x")])];
        let state = State::empty();
        let options = backward();

        let children: Vec<SearchNode> = nodes_only(run_regress_move(
            &node,
            &condition,
            &open_without_condition,
            &state,
            &schemas,
            &options,
        ));

        assert_eq!(
            children.len(),
            2,
            "expected both the discharged and the not-discharged branch"
        );

        let discharged = children
            .iter()
            .find(|child| !child.open.iter().any(|f| f.functor() == "p"))
            .expect("expected a branch that discharged p(?x)");
        assert_eq!(discharged.open.len(), 1);
        assert_eq!(discharged.open[0].functor(), "ready");

        let not_discharged = children
            .iter()
            .find(|child| child.open.iter().any(|f| f.functor() == "p"))
            .expect("expected a branch that left p(?x) open");
        assert_eq!(not_discharged.open.len(), 2);
        assert!(
            not_discharged
                .open
                .iter()
                .any(|f| f.functor() == "p" && f.arity() == 1)
        );
        assert!(
            not_discharged
                .open
                .iter()
                .any(|f| f.functor() == "ready" && f.arity() == 1)
        );
    }

    // `Act(?y)` — no preconditions, `add = [selectedFact, p(a), p(?y)]`, `delete = [d(?y)]` — is
    // ADR-0008 decision 1's amended counterexample against stopping at the first free match: `p(a)`
    // is a free match for a remaining `p(a)` condition (no new binding), but `p(?y)` is a
    // binding-introducing match for the SAME condition. If the free match suppressed evaluating
    // `p(?y)` (the pre-fix `break`), the only surviving branch would leave `?y` unbound, and the
    // clobber probe `unify(d(?y), d(c))` against a needed `d(c)` would prune it — zero children,
    // even though the bound alternative `?y ↦ a` makes that same probe fail and survive.
    fn act_schema() -> OperatorSchema {
        OperatorSchema::new(
            "Act",
            [var("y")],
            [],
            [
                fact("selectedFact", vec![]),
                fact("p", vec![cterm("a")]),
                fact("p", vec![vterm("y")]),
            ],
            [fact("d", vec![vterm("y")])],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    #[test]
    fn a_binding_introducing_match_survives_even_when_a_free_match_exists_for_the_same_condition() {
        // A free match does not suppress the binding-introducing discharge of the same condition
        // through a different add effect (ADR-0008 decision 1, amended; design D1). Under the
        // complete clobber check (ADR-0009), a delete effect that is merely unifiable with a needed condition no longer prunes the branch outright — it survives
        // under a `Nogood` instead — so BOTH forks now survive: discharging `p(a)` for free leaves
        // `?y` unbound, and the probe `unify(d(?y), d(c))` merely unifies (no new binding forces
        // it), so that branch is constrained by `Nogood(d(?y), d(c))` rather than pruned; the
        // binding-introducing `p(?y)` match (binding `?y ↦ a`) makes `d(?y)` walk to `d(a)`, which
        // does not unify with the needed `d(c)` at all, so that branch is clobber-free forever.
        // Design D1 adds the not-discharged branch (`p(a)` kept open, `?y` unbound, so its probe
        // is merely unifiable too): three children, in push order free, binding, kept.
        let schemas = SchemaSet::create([act_schema()]).unwrap();
        let node = SearchNode {
            open: vec![
                fact("selectedFact", vec![]),
                fact("p", vec![cterm("a")]),
                fact("d", vec![cterm("c")]),
            ],
            protected: Vec::new(),
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };
        let condition = fact("selectedFact", vec![]);
        let open_without_condition = [fact("p", vec![cterm("a")]), fact("d", vec![cterm("c")])];
        let state = State::empty();
        let options = backward();

        let children = run_regress_move(
            &node,
            &condition,
            &open_without_condition,
            &state,
            &schemas,
            &options,
        );

        assert_eq!(
            children.len(),
            3,
            "expected the free discharge (constrained by a Nogood), the binding-introducing \
             discharge (permanently clobber-free), and the not-discharged branch"
        );
        // Every child keeps `d(c)` open — the clobber check no longer removes the free branch
        // from the frontier, it constrains it.
        for (child, _) in &children {
            assert!(child.open.iter().any(|f| f.functor() == "d"));
        }
        // Push order: free discharge, binding discharge, then the kept branch.
        assert!(!children[0].0.open.iter().any(|f| f.functor() == "p"));
        assert!(!children[1].0.open.iter().any(|f| f.functor() == "p"));
        assert!(children[2].0.open.iter().any(|f| f.functor() == "p"));
        // The free branch and the kept branch leave `?y` unbound, so `d(?y)` vs `d(c)` stays
        // merely unifiable and each carries a pending nogood; the binding branch's `?y ↦ a`
        // already rules out ever colliding, so it carries none.
        let pending_counts: Vec<usize> =
            children.iter().map(|(_, nogoods)| nogoods.len()).collect();
        assert_eq!(pending_counts, [1, 0, 1]);
    }

    // A schema whose add list holds two DIFFERENT-variable effects that both bind a remaining
    // condition (no free match among them): ADR-0008 decision 1's "A condition that unifies with
    // several add effects under different bindings forks once per effect."
    fn act_two_binders_schema() -> OperatorSchema {
        OperatorSchema::new(
            "ActTwoBinders",
            [var("y"), var("z")],
            [],
            [
                fact("selectedFact", vec![]),
                fact("p", vec![vterm("y")]),
                fact("p", vec![vterm("z")]),
            ],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    #[test]
    fn a_condition_matching_two_binding_effects_forks_once_per_effect_plus_the_not_discharged_branch()
     {
        let schemas = SchemaSet::create([act_two_binders_schema()]).unwrap();
        let node = SearchNode {
            open: vec![fact("selectedFact", vec![]), fact("p", vec![cterm("a")])],
            protected: Vec::new(),
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };
        let condition = fact("selectedFact", vec![]);
        let open_without_condition = [fact("p", vec![cterm("a")])];
        let state = State::empty();
        let options = backward();

        let children: Vec<SearchNode> = nodes_only(run_regress_move(
            &node,
            &condition,
            &open_without_condition,
            &state,
            &schemas,
            &options,
        ));

        // No match here is free (`?y` and `?z` are both unbound, so either binding introduces a
        // new binding), so both binding branches fork AND the not-discharged branch is retained:
        // three children total.
        assert_eq!(children.len(), 3);

        let discharged_count = children
            .iter()
            .filter(|child| !child.open.iter().any(|f| f.functor() == "p"))
            .count();
        assert_eq!(
            discharged_count, 2,
            "expected one discharged child per binding effect"
        );

        let not_discharged_count = children
            .iter()
            .filter(|child| child.open.iter().any(|f| f.functor() == "p"))
            .count();
        assert_eq!(
            not_discharged_count, 1,
            "expected the not-discharged branch retained"
        );

        // Design D3 push order: the binding forks first, the not-discharged child last.
        assert!(!children[0].open.iter().any(|f| f.functor() == "p"));
        assert!(!children[1].open.iter().any(|f| f.functor() == "p"));
        assert!(children[2].open.iter().any(|f| f.functor() == "p"));
    }

    // `DupProbe(?y)` — no preconditions, `add = [sel, p(a), p(?y)]`, no deletes — demonstrates
    // that two DIFFERENT add effects can still produce the SAME resulting substitution: once an
    // earlier discharge has bound `?y ↦ a`, `p(a)` and `p(?y)` are the same fact, so unifying
    // either against a later `p(?x)` condition yields an identical θ. ADR-0008 decision 1 forks
    // "once per effect" meaning once per distinct alternative; two forks holding the same
    // `(theta, discharged)` pair are one alternative counted twice, which inflates node counts for
    // no additional reachable plan.
    fn dup_probe_schema() -> OperatorSchema {
        OperatorSchema::new(
            "DupProbe",
            [var("y")],
            [],
            [
                fact("sel", vec![]),
                fact("p", vec![cterm("a")]),
                fact("p", vec![vterm("y")]),
            ],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    #[test]
    fn duplicate_branches_from_different_effects_producing_the_same_substitution_are_collapsed() {
        let schemas = SchemaSet::create([dup_probe_schema()]).unwrap();
        let node = SearchNode {
            open: vec![
                fact("sel", vec![]),
                fact("p", vec![cterm("a")]),
                fact("p", vec![vterm("x")]),
            ],
            protected: Vec::new(),
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };
        let condition = fact("sel", vec![]);
        let open_without_condition = [fact("p", vec![cterm("a")]), fact("p", vec![vterm("x")])];
        let state = State::empty();
        let options = backward();

        let children: Vec<SearchNode> = nodes_only(run_regress_move(
            &node,
            &condition,
            &open_without_condition,
            &state,
            &schemas,
            &options,
        ));

        // Without the dedupe, the branch that already bound `?y ↦ a` (from discharging `p(a)`
        // for free) would fork identically through both `p(a)` and `p(?y)` against the remaining
        // `p(?x)` condition, producing 9 children with one pair structurally identical. With the
        // dedupe, that pair collapses to one: free + binding + kept for `p(a)` (3 branches),
        // then 3 + 2 + 3 for `p(?x)` under each of them: 8.
        assert_eq!(
            children.len(),
            8,
            "expected the two identical branches (via p(a) and p(?y), once ?y is bound) to \
             collapse into one"
        );

        // No two children may hold the exact same (open, substitution) pair — a duplicate branch
        // reaches no plan a single copy does not already reach, so it can only inflate node
        // counts.
        for i in 0..children.len() {
            for j in (i + 1)..children.len() {
                let duplicate =
                    children[i].open == children[j].open && children[i].theta == children[j].theta;
                assert!(
                    !duplicate,
                    "children {i} and {j} are structurally identical branches"
                );
            }
        }
    }

    // --- the canonical condition order (ADR-0008 decision 4) ---
    //
    // The order is not cosmetic: it decides which remaining condition `enumerate_discharges`
    // walks first when several share a variable, which decides which unifications are checked
    // against which accumulated substitution first — so a second port must reproduce it exactly,
    // not merely "some deterministic order", to reach the same discharge branches (and therefore
    // the same node counts) the corpus pins.

    #[test]
    fn constants_sort_before_variables() {
        use std::cmp::Ordering;
        let with_constant = fact("f", vec![cterm("a")]);
        let with_variable = fact("f", vec![vterm("x")]);
        assert_eq!(
            compare_conditions(&with_constant, &with_variable),
            Ordering::Less
        );
        assert_eq!(
            compare_conditions(&with_variable, &with_constant),
            Ordering::Greater
        );
    }

    #[test]
    fn constants_sort_by_variant_order_str_long_double_bool_before_value() {
        use std::cmp::Ordering;
        // The `Str` value "z" still sorts before the `Long` value 1: variant tag dominates value.
        let str_fact = fact("f", vec![Term::Constant(Constant::str("z").unwrap())]);
        let long_fact = fact("f", vec![Term::Constant(Constant::from(1_i64))]);
        let double_fact = fact("f", vec![Term::Constant(Constant::double(0.0).unwrap())]);
        let bool_fact = fact("f", vec![Term::Constant(Constant::from(false))]);

        assert_eq!(compare_conditions(&str_fact, &long_fact), Ordering::Less);
        assert_eq!(compare_conditions(&long_fact, &double_fact), Ordering::Less);
        assert_eq!(compare_conditions(&double_fact, &bool_fact), Ordering::Less);
    }

    #[test]
    fn negative_and_positive_zero_doubles_compare_equal() {
        use std::cmp::Ordering;
        // `FiniteDouble::new` already normalizes `-0.0` to `0.0` at construction, so ordinary
        // numeric comparison here needs no separate special case to honor the design's
        // "`-0.0` equal to `0.0`" rule.
        let negative_zero = fact("f", vec![Term::Constant(Constant::double(-0.0).unwrap())]);
        let positive_zero = fact("f", vec![Term::Constant(Constant::double(0.0).unwrap())]);
        assert_eq!(
            compare_conditions(&negative_zero, &positive_zero),
            Ordering::Equal
        );
    }

    #[test]
    fn booleans_sort_false_before_true() {
        use std::cmp::Ordering;
        let false_fact = fact("f", vec![Term::Constant(Constant::from(false))]);
        let true_fact = fact("f", vec![Term::Constant(Constant::from(true))]);
        assert_eq!(compare_conditions(&false_fact, &true_fact), Ordering::Less);
    }

    #[test]
    fn same_named_variables_sort_by_standardize_apart_generation() {
        use std::cmp::Ordering;
        // `make_schema()`'s `?y` is generation 0; standardizing it apart mints a fresh generation
        // (>0) for the SAME name, and the canonical order must break the tie by generation, not
        // treat the two as equal (they are different variables).
        let generation_zero = make_schema().preconditions()[0].clone();
        let generation_one = make_schema().standardize_apart().preconditions()[0].clone();

        assert_eq!(generation_zero.functor(), generation_one.functor());
        assert_eq!(
            compare_conditions(&generation_zero, &generation_one),
            Ordering::Less
        );
        assert_eq!(
            compare_conditions(&generation_one, &generation_zero),
            Ordering::Greater
        );
    }

    #[test]
    fn functor_order_is_code_point_not_utf16_code_unit() {
        use std::cmp::Ordering;
        // U+FF00 (a BMP character) and U+1F600 (above the BMP, encoded as a UTF-16 surrogate
        // pair starting at U+D83D): by Unicode SCALAR value, U+FF00 (0xFF00) < U+1F600
        // (0x1F600), so the canonical order must say `Less`. Under .NET's ordinal (UTF-16
        // code-unit) comparison, U+1F600's leading surrogate 0xD83D is less than 0xFF00, which
        // would say `Greater` — the exact divergence ADR-0008 decision 4 and Epic 13 exist to
        // rule out.
        let bmp = fact("\u{FF00}", vec![]);
        let above_bmp = fact("\u{1F600}", vec![]);
        assert_eq!(compare_conditions(&bmp, &above_bmp), Ordering::Less);
    }

    #[test]
    fn ground_facts_compare_as_the_same_facts_do_as_conditions() {
        use std::cmp::Ordering;
        // The resolve move orders matched facts with `compare_ground_facts`; the design defines
        // one canonical condition order, so it must agree with `compare_conditions` on every pair,
        // across functors, arities, constant variants, and values.
        let ground = |functor: &str, args: Vec<Constant>| GroundFact::new(functor, args).unwrap();
        let s = |value: &str| Constant::str(value).unwrap();
        let facts = [
            ground("f", vec![]),
            ground("f", vec![s("a")]),
            ground("f", vec![s("b")]),
            ground("f", vec![s("\u{FF00}")]),
            ground("f", vec![s("\u{1F600}")]),
            ground("f", vec![Constant::from(-1_i64)]),
            ground("f", vec![Constant::from(2_i64)]),
            ground("f", vec![Constant::double(-0.5).unwrap()]),
            ground("f", vec![Constant::double(0.0).unwrap()]),
            ground("f", vec![Constant::from(false)]),
            ground("f", vec![Constant::from(true)]),
            ground("f", vec![s("a"), s("b")]),
            ground("f", vec![s("a"), s("c")]),
            ground("f", vec![s("b"), s("a")]),
            ground("g", vec![s("a")]),
            ground("\u{FF00}", vec![]),
            ground("\u{1F600}", vec![]),
        ];

        for a in &facts {
            for b in &facts {
                assert_eq!(
                    compare_ground_facts(a, b),
                    compare_conditions(&Fact::from(a.clone()), &Fact::from(b.clone())),
                    "{a} against {b}",
                );
                // No two distinct ground facts rank equal: the resolve sort relies on it.
                assert_eq!(
                    compare_ground_facts(a, b) == Ordering::Equal,
                    a == b,
                    "{a} against {b}",
                );
            }
        }
    }

    // --- Task 3: consumer-first selection, the opt-in option, canonical diagnostics (ADR-0008
    // decisions 3, 4, 5, 6) ---

    #[test]
    fn select_conditions_default_picks_the_consumer_regardless_of_goal_order() {
        // Design "The default selection rule": both conditions tie at one candidate;
        // `hasFirewood`'s achiever `MakeFirewood` needs `log/1`, which `felled(tree7)`'s achiever
        // `ChopLog` supplies, so `hasFirewood` (the consumer) is regressed first — by INDEX, not
        // by value, so the winner tracks whichever position `hasFirewood` occupies.
        let state = woodcutter_20_tree_state();
        let schemas = firewood_schemas();
        let tables = build_selection_tables(&state, &schemas);

        let forward = [
            fact("hasFirewood", vec![]),
            fact("felled", vec![cterm("tree7")]),
        ];
        assert_eq!(select_conditions(&forward, &tables, false), vec![0]);

        let reversed = [
            fact("felled", vec![cterm("tree7")]),
            fact("hasFirewood", vec![]),
        ];
        assert_eq!(select_conditions(&reversed, &tables, false), vec![1]);
    }

    #[test]
    fn select_conditions_branching_returns_every_tied_condition_in_canonical_order() {
        // With the option set, both tied conditions are returned, sorted into the canonical
        // order (`compare_conditions`) — not by score, and not by original position. Canonically,
        // "felled" < "hasFirewood" (functor comparison), so `felled(tree7)` sorts first no matter
        // which position it started at.
        let state = woodcutter_20_tree_state();
        let schemas = firewood_schemas();
        let tables = build_selection_tables(&state, &schemas);

        let forward = [
            fact("hasFirewood", vec![]),
            fact("felled", vec![cterm("tree7")]),
        ];
        assert_eq!(select_conditions(&forward, &tables, true), vec![1, 0]);

        let reversed = [
            fact("felled", vec![cterm("tree7")]),
            fact("hasFirewood", vec![]),
        ];
        assert_eq!(select_conditions(&reversed, &tables, true), vec![0, 1]);
    }

    #[test]
    fn reversed_woodcutter_goal_returns_the_same_plan_cost_and_node_count() {
        // Design Spec Deltas, "A reversed goal returns the same plan": selection is a function of
        // the open SET, never of the order a host wrote the goal in.
        let state = woodcutter_20_tree_state();
        let schemas = firewood_schemas();
        let options = backward();

        let forward_goal = Goal::of([
            fact("hasFirewood", vec![]),
            fact("felled", vec![cterm("tree7")]),
        ]);
        let reversed_goal = Goal::of([
            fact("felled", vec![cterm("tree7")]),
            fact("hasFirewood", vec![]),
        ]);

        let forward = plan(&state, &schemas, &forward_goal, &options).expect("expected a plan");
        let reversed = plan(&state, &schemas, &reversed_goal, &options).expect("expected a plan");

        // `Plan`'s own structural equality embeds the goal, which differs by construction here
        // (that IS the point of the test), so the steps — not the whole `Plan` value — are what
        // must match to prove "the same plan": `PlanStep` has structural equality, used the same
        // way elsewhere in this module.
        assert_eq!(forward.plan().steps(), reversed.plan().steps());
        assert_eq!(forward.plan().total_cost(), reversed.plan().total_cost());
        assert_eq!(
            forward.diagnostics().nodes_expanded(),
            reversed.diagnostics().nodes_expanded()
        );
    }

    #[test]
    fn bound_tripped_failure_reports_closest_goal_set_in_canonical_order_for_both_goal_orders() {
        // Design Spec Deltas, "Two goal orders produce identical diagnostics": a search that
        // trips a bound before any expansion reports the root's open set — the goal's own
        // conditions — sorted into the canonical order, so two goal orders read identically.
        let state = woodcutter_20_tree_state();
        let schemas = firewood_schemas();
        let options = backward().with_max_iterations(Some(0));

        let forward_goal = Goal::of([
            fact("hasFirewood", vec![]),
            fact("felled", vec![cterm("tree7")]),
        ]);
        let reversed_goal = Goal::of([
            fact("felled", vec![cterm("tree7")]),
            fact("hasFirewood", vec![]),
        ]);

        let forward =
            plan(&state, &schemas, &forward_goal, &options).expect_err("expected a failure");
        let reversed =
            plan(&state, &schemas, &reversed_goal, &options).expect_err("expected a failure");

        assert_eq!(
            forward.diagnostics().closest_goal_set(),
            reversed.diagnostics().closest_goal_set()
        );
        assert_eq!(
            forward.diagnostics().closest_goal_set(),
            [
                fact("felled", vec![cterm("tree7")]),
                fact("hasFirewood", vec![]),
            ]
        );
    }

    // --- the two-regressions-deep domain (design "What the spike measured", case K) ---

    fn make_plank_schema() -> OperatorSchema {
        OperatorSchema::new(
            "MakePlank",
            [var("log")],
            [fact("log", vec![vterm("log")])],
            [fact("plank", vec![vterm("log")])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    fn make_firewood_from_plank_schema() -> OperatorSchema {
        OperatorSchema::new(
            "MakeFirewood",
            [var("plank")],
            [fact("plank", vec![vterm("plank")])],
            [fact("hasFirewood", vec![])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    fn two_regressions_deep_schemas() -> SchemaSet {
        SchemaSet::create([
            get_axe_schema(),
            chop_log_schema(),
            make_plank_schema(),
            make_firewood_from_plank_schema(),
        ])
        .unwrap()
    }

    fn two_regressions_deep_state() -> State {
        State::from_facts([gfact("axeAvailable", &[]), gfact("mature", &["tree0"])])
    }

    fn two_regressions_deep_goal() -> Goal {
        Goal::of([
            fact("hasFirewood", vec![]),
            fact("felled", vec![cterm("tree0")]),
        ])
    }

    #[test]
    fn the_default_rule_cannot_see_a_reuse_opportunity_two_regressions_deep() {
        // Design Spec Deltas, "The rule is a heuristic with a stated limit": neither tied
        // condition's achiever supplies the other's precondition directly (the connection runs
        // through `log/1`, two regressions away), so the consumer-first score is 0/0 and the
        // canonical fallback picks `felled(tree0)` first, which forces `ChopLog(tree0)` and
        // protects `mature(tree0)` before `log(?log)` is ever reached — clobbering every later
        // attempt to chop again for the plank chain.
        let state = two_regressions_deep_state();
        let schemas = two_regressions_deep_schemas();
        let goal = two_regressions_deep_goal();
        // The rule orders the first pass. Later passes find the plan whatever it chose (ADR-0020).
        let options =
            backward_with(BackwardSettings::default().with_max_selection_revisits(Some(0)));

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
        // `SearchExhausted` alone does not discriminate this rule from positional tie-breaking —
        // both reach the same failure kind here. Under the complete clobber check (ADR-0009), the
        // branch that regresses `ChopLog` again for the plank chain is no longer pruned outright
        // by the merely-unifiable `mature(?tree)` vs the protected `mature(tree0)` — it survives
        // under a `Nogood` and is only eliminated once `?tree` is forced to `tree0`, which costs
        // extra node expansions before the search exhausts (selection commitment, not the clobber
        // check, is what still loses this plan: see `PlanningFailureKind::SearchExhausted`'s
        // documentation). The design's "What the spike measured" table pins the figure that
        // discriminates this rule from positional tie-breaking: 6 nodes under step-reuse-only
        // (positional tie-breaking, not tested by this file) and 10 under step-reuse plus the
        // default (consumer-first) selection rule, now that the complete check lets more branches
        // survive to be counted.
        assert_eq!(failure.diagnostics().nodes_expanded(), 10);
    }

    #[test]
    fn the_option_recovers_the_plan_the_default_rule_misses() {
        // Design Spec Deltas, "The option recovers a plan the default rule misses".
        let state = two_regressions_deep_state();
        let schemas = two_regressions_deep_schemas();
        let goal = two_regressions_deep_goal();
        let options =
            backward_with(BackwardSettings::default().with_branch_over_tied_conditions(true));

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");
        let steps = success.plan().steps();

        let names: Vec<&str> = steps.iter().map(PlanStep::schema_name).collect();
        assert_eq!(names, ["GetAxe", "ChopLog", "MakePlank", "MakeFirewood"]);
        assert_eq!(steps[1].arguments(), [Constant::str("tree0").unwrap()]);
        assert_eq!(steps[2].arguments(), [Constant::str("tree0").unwrap()]);
        assert_eq!(success.plan().total_cost(), cost(8.0));
    }

    // --- the fuzz-found boundary: selection loses a plan every goal order used to reach
    // (ADR-0008 decision 3's stated limit, measured post-Epic-14 by ~62,000-domain differential
    // fuzzing at a loss rate of 3/17,362 domains, ~0.02%) ---

    fn fuzz_s0_schema() -> OperatorSchema {
        OperatorSchema::new(
            "S0",
            [var("x0")],
            [],
            [
                fact("r", vec![vterm("x0")]),
                fact("r", vec![]),
                fact("t", vec![vterm("x0")]),
            ],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    fn fuzz_s1_schema() -> OperatorSchema {
        OperatorSchema::new(
            "S1",
            [var("x0")],
            [fact("r", vec![vterm("x0")])],
            [fact("p", vec![vterm("x0")]), fact("q", vec![cterm("a")])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    fn fuzz_s2_schema() -> OperatorSchema {
        OperatorSchema::new(
            "S2",
            [],
            [fact("t", vec![cterm("b")]), fact("q", vec![cterm("b")])],
            [fact("r", vec![]), fact("r", vec![cterm("a")])],
            [fact("t", vec![])],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    fn fuzz_s3_schema() -> OperatorSchema {
        OperatorSchema::new(
            "S3",
            [],
            [],
            [fact("p", vec![]), fact("q", vec![cterm("b")])],
            [fact("t", vec![cterm("c")])],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    fn fuzz_s4_schema() -> OperatorSchema {
        OperatorSchema::new(
            "S4",
            [],
            [fact("t", vec![cterm("a")])],
            [fact("p", vec![]), fact("t", vec![cterm("a")])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    fn fuzz_boundary_schemas() -> SchemaSet {
        SchemaSet::create([
            fuzz_s0_schema(),
            fuzz_s1_schema(),
            fuzz_s2_schema(),
            fuzz_s3_schema(),
            fuzz_s4_schema(),
        ])
        .unwrap()
    }

    fn fuzz_boundary_state() -> State {
        State::from_facts([gfact("q", &[])])
    }

    fn fuzz_boundary_goal() -> Goal {
        Goal::of([
            fact("r", vec![]),
            fact("q", vec![]),
            fact("t", vec![vterm("g0")]),
        ])
    }

    #[test]
    fn the_default_rule_loses_a_plan_every_pre_epic_goal_order_found() {
        // Mirrors corpus/Domains/selection-loses-order-independent-plan.json (see that file's
        // description for the full mechanism, corrected under ADR-0009). `S0(?x0)` has no
        // preconditions and an unconstrained parameter, so it can discharge both open conditions
        // `r` and `t(?g0)` at once through a purely self-referential unification (`?x0` aliased to
        // the equally free `?g0`, never to a ground constant), and the default rule's deterministic
        // selection commits to exactly that discharge first. Before this epic that unground
        // candidate was the ONLY solution node the search reached before exhausting: `S3` deletes
        // `t(c)`, which unifies with the still-open `t(?g0)`, and the conservative clobber check
        // pruned the branch that would have grounded the plan. Under the complete check that
        // branch survives instead, constrained by `Nogood(t(c), t(?g0))`, and the resolve that
        // later binds `?g0 ↦ b` settles it (`t(c)` vs `t(b)` no longer unify) rather than violating
        // it — so the search finds the groundable plan `S0(b), S3, S2` at cost 3 before it would
        // have exhausted. `MaxPlanLength` is still load-bearing, not incidental: without it, `S0`'s
        // unconstrained parameter lets the search spawn an unbounded stream of structurally-fresh
        // instances and never empties its frontier (measured pre-epic: `IterationLimitReached`,
        // not exhausted, from 2,000 through 50,000 iterations). Bounding plan length at 6 still
        // keeps that unbounded branch in check.
        let state = fuzz_boundary_state();
        let schemas = fuzz_boundary_schemas();
        let goal = fuzz_boundary_goal();
        let options = backward().with_max_plan_length(Some(6));

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");
        let steps = success.plan().steps();

        let names: Vec<&str> = steps.iter().map(PlanStep::schema_name).collect();
        assert_eq!(names, ["S0", "S3", "S2"]);
        assert_eq!(steps[0].arguments(), [Constant::str("b").unwrap()]);
        assert_eq!(success.plan().total_cost(), cost(3.0));
        assert_eq!(success.diagnostics().nodes_expanded(), 11);
    }

    #[test]
    fn the_option_recovers_a_plan_cheaper_than_any_pre_epic_goal_order_found() {
        // Mirrors corpus/Domains/selection-loses-order-independent-plan-branching.json.
        // `branch_over_tied_conditions` expands every tied-best condition instead of committing to
        // the default rule's single choice, so the branch that regresses `t(?g0)` through `S4`'s
        // ground add `t(a)` — binding `?g0 = a` and letting a single `S0(a)` discharge both `r`
        // and the now-ground `t(a)` for free — is explored too, and is found first: `S0(a), S4` at
        // cost 2. That plan is cheaper than the pre-epic (positional-tie-break) planner ever found
        // for this domain across any of the six goal-order permutations, because the pre-epic
        // planner never discharged `r` and `t(?g0)` through the same instance at all.
        let state = fuzz_boundary_state();
        let schemas = fuzz_boundary_schemas();
        let goal = fuzz_boundary_goal();
        let options =
            backward_with(BackwardSettings::default().with_branch_over_tied_conditions(true))
                .with_max_plan_length(Some(6));

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");
        let steps = success.plan().steps();

        let names: Vec<&str> = steps.iter().map(PlanStep::schema_name).collect();
        assert_eq!(names, ["S0", "S4"]);
        assert_eq!(steps[0].arguments(), [Constant::str("a").unwrap()]);
        assert_eq!(success.plan().total_cost(), cost(2.0));
        assert_eq!(success.diagnostics().nodes_expanded(), 10);
    }

    // --- Destroyers-first tie-break (ADR-0008 decision 3 amendment; design "Destroyers first,
    // so they land last") ---

    // State `{s, m}`; `MakeZed` (pre `s`, adds `zed`, deletes `m`); `MakeAlpha` (pre `m`, adds
    // `alpha`). Both `zed` and `alpha` tie at one candidate and score 0 under the consumer-first
    // rule (no reuse relationship exists between them), so without a further tie-break the
    // canonical comparator alone would pick `alpha` ("alpha" < "zed") for EVERY goal order. The
    // FIRST-regressed condition's achiever becomes the LAST plan step (regress prepends), so
    // picking `alpha` first makes `MakeAlpha` the last step — but `MakeAlpha` needs `m`, and the
    // earlier `MakeZed` step (needed for `zed`) deletes `m`, so that route always clobbers.
    // Destroyers-first breaks the tie the other way: `MakeZed`'s achiever deletes `m`, which
    // `MakeAlpha`'s achiever needs as a precondition, so `zed` is preferred and regressed first,
    // making `MakeZed` the LAST step — `MakeAlpha, MakeZed` at cost 2.
    fn make_zed_schema() -> OperatorSchema {
        OperatorSchema::new(
            "MakeZed",
            [],
            [fact("s", vec![])],
            [fact("zed", vec![])],
            [fact("m", vec![])],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    fn make_alpha_schema() -> OperatorSchema {
        OperatorSchema::new(
            "MakeAlpha",
            [],
            [fact("m", vec![])],
            [fact("alpha", vec![])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(1.0)))
    }

    fn zed_alpha_schemas() -> SchemaSet {
        SchemaSet::create([make_zed_schema(), make_alpha_schema()]).unwrap()
    }

    fn zed_alpha_state() -> State {
        State::from_facts([gfact("s", &[]), gfact("m", &[])])
    }

    #[test]
    fn destroyers_first_recovers_the_zed_alpha_plan_for_both_goal_orders() {
        let state = zed_alpha_state();
        let schemas = zed_alpha_schemas();
        let options = backward();

        for goal_conditions in [
            vec![fact("zed", vec![]), fact("alpha", vec![])],
            vec![fact("alpha", vec![]), fact("zed", vec![])],
        ] {
            let goal = Goal::of(goal_conditions.clone());
            let success = plan(&state, &schemas, &goal, &options).unwrap_or_else(|failure| {
                panic!("expected a plan for {goal_conditions:?}: {failure}")
            });

            let names: Vec<&str> = success
                .plan()
                .steps()
                .iter()
                .map(PlanStep::schema_name)
                .collect();
            assert_eq!(
                names,
                ["MakeAlpha", "MakeZed"],
                "goal order {goal_conditions:?}"
            );
            assert_eq!(success.plan().total_cost(), cost(2.0));
        }
    }

    #[test]
    fn woodcutter_three_condition_goal_is_order_independent_across_all_six_permutations() {
        // A genuine three-way tie at the root (`hasFirewood`, `felled(tree7)`, and `hasAxe` all
        // tie at one candidate) gives `felled` and `hasFirewood` an EQUAL consumer score (each
        // picks up credit from `hasAxe` being a third tied condition) and an equal destroy score
        // (0/0 — neither's achiever deletes what the other's achiever needs), so the canonical
        // fallback commits to `felled` first for every order, which forces a second,
        // independent `ChopLog` instance for `hasFirewood`'s `log/1` need. Under ADR-0009's
        // complete clobber check that second instance's delete effect no longer prunes the branch
        // outright — it survives under a `Nogood` instead — so the default rule ALSO now
        // succeeds in every order (design "Cases handed over by Epic 14": cost 13, 10 nodes, in
        // all six orders), where it used to exhaust in all six. `BranchOverTiedConditions` still
        // finds the cheaper cost-7 plan this test pins, because it explores the whole three-way
        // tie at the root instead of committing to `felled` first — the design corrects the
        // Heuristic and Ordering paragraph to state exactly this: default options give cost 13 in
        // all six orders, and branching gives cost 7. This test exercises the OPTION, to pin the
        // cheaper, order-independent plan branching finds; it says nothing against the default
        // rule also succeeding here now (see the corpus's `woodcutter-three-condition-default.json`
        // / `-branching.json` pair for that side of the picture).
        let state = woodcutter_20_tree_state();
        let schemas = firewood_schemas();
        let options =
            backward_with(BackwardSettings::default().with_branch_over_tied_conditions(true));

        let conditions = [
            fact("hasFirewood", vec![]),
            fact("felled", vec![cterm("tree7")]),
            fact("hasAxe", vec![]),
        ];

        let permutations: [[usize; 3]; 6] = [
            [0, 1, 2],
            [0, 2, 1],
            [1, 0, 2],
            [1, 2, 0],
            [2, 0, 1],
            [2, 1, 0],
        ];

        let mut reference: Option<(Vec<PlanStep>, Cost, u64)> = None;

        for permutation in permutations {
            let goal = Goal::of(permutation.iter().map(|&index| conditions[index].clone()));
            let success = plan(&state, &schemas, &goal, &options).unwrap_or_else(|failure| {
                panic!("expected a plan for order {permutation:?}: {failure}")
            });

            let steps = success.plan().steps().to_vec();
            let total_cost = success.plan().total_cost();
            let nodes_expanded = success.diagnostics().nodes_expanded();

            match &reference {
                None => reference = Some((steps, total_cost, nodes_expanded)),
                Some((reference_steps, reference_cost, reference_nodes)) => {
                    assert_eq!(&steps, reference_steps, "order {permutation:?}");
                    assert_eq!(total_cost, *reference_cost, "order {permutation:?}");
                    assert_eq!(nodes_expanded, *reference_nodes, "order {permutation:?}");
                }
            }
        }

        // Node count is pinned to whatever this rule actually measures (25, with branching
        // exploring the whole three-way tie at the root) rather than case A's 7 — the option
        // trades node count for the wider recovery, exactly as the design's Performance Budget
        // says it will; the identical-across-all-six-orders assertions above are the property
        // that matters, not this specific figure.
        let (steps, total_cost, nodes_expanded) = reference.expect("six permutations ran");
        let names: Vec<&str> = steps.iter().map(PlanStep::schema_name).collect();
        assert_eq!(names, ["GetAxe", "ChopLog", "MakeFirewood"]);
        assert_eq!(steps[1].arguments(), [Constant::str("tree7").unwrap()]);
        assert_eq!(steps[2].arguments(), [Constant::str("tree7").unwrap()]);
        assert_eq!(total_cost, cost(7.0));
        assert_eq!(nodes_expanded, 25);
    }

    // --- the complete clobber check (ADR-0009; docs/designs/planner.md's "The Clobber Check")
    // --- unit tests for the probe, rule 2's checking, and the invariants Task 3's Done criteria
    // name directly: the probe's three outcomes on zero-, one-, and two-argument facts; rule 2's
    // three outcomes including a var–var nogood; settled nogoods dropped from the child; a
    // violated child consuming no sequence number; and the pending-at-solution assertion.

    #[test]
    fn probe_clobber_zero_argument_facts_all_three_outcomes() {
        // Zero-argument facts: unification never needs a binding, so "unifies but not identical"
        // (Constrain) is unreachable here — only NoClobber (different functor) and Prune (same
        // functor) are possible.
        let theta = Substitution::EMPTY;
        assert!(matches!(
            probe_clobber(&fact("d", vec![]), &fact("e", vec![]), &theta),
            ClobberProbe::NoClobber
        ));
        assert!(matches!(
            probe_clobber(&fact("d", vec![]), &fact("d", vec![]), &theta),
            ClobberProbe::Prune
        ));
    }

    #[test]
    fn probe_clobber_one_argument_facts_all_three_outcomes() {
        let theta = Substitution::EMPTY;
        // NoClobber: the two constants can never be the same fact.
        assert!(matches!(
            probe_clobber(
                &fact("d", vec![cterm("a")]),
                &fact("d", vec![cterm("b")]),
                &theta
            ),
            ClobberProbe::NoClobber
        ));
        // Prune: already the same fact, no binding needed.
        assert!(matches!(
            probe_clobber(
                &fact("d", vec![cterm("a")]),
                &fact("d", vec![cterm("a")]),
                &theta
            ),
            ClobberProbe::Prune
        ));
        // Constrain: unifiable only by binding the still-free `?x`.
        match probe_clobber(
            &fact("d", vec![vterm("x")]),
            &fact("d", vec![cterm("a")]),
            &theta,
        ) {
            ClobberProbe::Constrain(nogood) => {
                assert_eq!(nogood.deleted, fact("d", vec![vterm("x")]));
                assert_eq!(nogood.needed, fact("d", vec![cterm("a")]));
            }
            other => panic!("expected Constrain, got {other:?}"),
        }
    }

    #[test]
    fn probe_clobber_two_argument_facts_all_three_outcomes() {
        let theta = Substitution::EMPTY;
        // NoClobber: the second argument can never be the same constant.
        assert!(matches!(
            probe_clobber(
                &fact("p", vec![cterm("a"), cterm("b")]),
                &fact("p", vec![cterm("a"), cterm("c")]),
                &theta
            ),
            ClobberProbe::NoClobber
        ));
        // Prune: already the same fact in both arguments.
        assert!(matches!(
            probe_clobber(
                &fact("p", vec![cterm("a"), cterm("b")]),
                &fact("p", vec![cterm("a"), cterm("b")]),
                &theta
            ),
            ClobberProbe::Prune
        ));
        // Constrain: unifiable only by binding both `?x` and `?y` — the design's multi-argument
        // case (`link(a, b)` / `link(a, c)` / `Cut(?x, ?y)`): a genuine multi-argument clobber
        // must forbid the WHOLE unifier, not two separate per-argument disequalities, or it would
        // over-prune `Cut(a, c)`.
        assert!(matches!(
            probe_clobber(
                &fact("p", vec![vterm("x"), vterm("y")]),
                &fact("p", vec![cterm("a"), cterm("b")]),
                &theta
            ),
            ClobberProbe::Constrain(_)
        ));
    }

    #[test]
    fn check_nogoods_var_var_nogood_is_violated_by_a_later_binding_that_aliases_them() {
        // `p(?a)` vs `p(?b)` unify only by aliasing `?a` and `?b` to each other — under the empty
        // substitution that is a Constrain, not a Prune, because no binding is forced YET.
        let nogood = match probe_clobber(
            &fact("p", vec![vterm("a")]),
            &fact("p", vec![vterm("b")]),
            &Substitution::EMPTY,
        ) {
            ClobberProbe::Constrain(nogood) => nogood,
            other => panic!("expected the initial probe to Constrain, not {other:?}"),
        };

        // Settled: a substitution binding both to DIFFERENT ground constants can never alias them.
        let settled_theta = unify_terms(&vterm("a"), &cterm("x"), &Substitution::EMPTY).unwrap();
        let settled_theta = unify_terms(&vterm("b"), &cterm("y"), &settled_theta).unwrap();
        assert_eq!(
            check_nogoods([nogood.clone()], &settled_theta).ok(),
            Some(Vec::new()),
            "settled: ?a and ?b are bound to different constants, so p(?a) and p(?b) can never unify again"
        );

        // Pending: a substitution that leaves both free still carries the nogood.
        let pending = check_nogoods([nogood.clone()], &Substitution::EMPTY).ok();
        assert_eq!(
            pending.as_ref().map(Vec::len),
            Some(1),
            "expected the nogood to still be pending"
        );

        // Violated: a later binding `?a ↦ ?b` makes p(?a) and p(?b) walk to the same term.
        let violating_theta = unify_terms(&vterm("a"), &vterm("b"), &Substitution::EMPTY).unwrap();
        assert_eq!(
            check_nogoods([nogood], &violating_theta).ok(),
            None,
            "violated: ?a and ?b now alias each other, so p(?a) and p(?b) denote the same fact"
        );
    }

    #[test]
    fn check_nogoods_drops_a_settled_nogood_but_keeps_a_pending_one() {
        // Two nogoods on the same list: one settles (its two facts can never unify again once
        // `?x` is ground), one stays pending (its variable is still free). Only the pending one
        // should survive in the returned list, in order.
        let settled_source = match probe_clobber(
            &fact("d", vec![vterm("x")]),
            &fact("d", vec![cterm("q")]),
            &Substitution::EMPTY,
        ) {
            ClobberProbe::Constrain(nogood) => nogood,
            other => panic!("expected Constrain, got {other:?}"),
        };
        let pending_source = match probe_clobber(
            &fact("e", vec![vterm("y")]),
            &fact("e", vec![cterm("r")]),
            &Substitution::EMPTY,
        ) {
            ClobberProbe::Constrain(nogood) => nogood,
            other => panic!("expected Constrain, got {other:?}"),
        };

        // Bind `?x` to something other than `q`, which settles the first nogood; leave `?y` free,
        // which keeps the second pending.
        let theta = unify_terms(&vterm("x"), &cterm("not-q"), &Substitution::EMPTY).unwrap();

        let pending = check_nogoods([settled_source, pending_source.clone()], &theta)
            .expect("neither nogood is violated under this theta");
        assert_eq!(pending.len(), 1, "the settled nogood must be dropped");
        assert_eq!(pending[0].deleted, pending_source.deleted);
        assert_eq!(pending[0].needed, pending_source.needed);
    }

    #[test]
    fn check_nogoods_drops_a_duplicate_but_keeps_a_non_equivalent_nogood() {
        // Amendment, 2026-09-23 (branch review: duplicate nogoods): a child's pending list keeps
        // at most one nogood per equivalence class — two nogoods are equivalent under θ when
        // `Deleted` walks to the same term as `Deleted` and `Needed` walks to the same term as
        // `Needed`. `?y` is aliased to `?x` here (`?y ↦ ?x`, `?x` itself still free), so
        // `p(?x)`/`p(q)` and `p(?y)`/`p(q)` walk to the identical pair `(p(?x), p(q))` — a
        // duplicate that must be dropped, keeping the FIRST (walk-order) occurrence. `p(?z)`/`p(q)`
        // walks to `(p(?z), p(q))`, a different pair, and must survive untouched.
        let a = match probe_clobber(
            &fact("p", vec![vterm("x")]),
            &fact("p", vec![cterm("q")]),
            &Substitution::EMPTY,
        ) {
            ClobberProbe::Constrain(nogood) => nogood,
            other => panic!("expected Constrain, got {other:?}"),
        };
        let b_duplicate_of_a = match probe_clobber(
            &fact("p", vec![vterm("y")]),
            &fact("p", vec![cterm("q")]),
            &Substitution::EMPTY,
        ) {
            ClobberProbe::Constrain(nogood) => nogood,
            other => panic!("expected Constrain, got {other:?}"),
        };
        let c_not_equivalent = match probe_clobber(
            &fact("p", vec![vterm("z")]),
            &fact("p", vec![cterm("q")]),
            &Substitution::EMPTY,
        ) {
            ClobberProbe::Constrain(nogood) => nogood,
            other => panic!("expected Constrain, got {other:?}"),
        };

        // Alias `?y` to `?x`; `?x` and `?z` stay free and distinct.
        let theta = unify_terms(&vterm("y"), &vterm("x"), &Substitution::EMPTY).unwrap();

        let pending = check_nogoods(
            [a.clone(), b_duplicate_of_a, c_not_equivalent.clone()],
            &theta,
        )
        .expect("none of these are violated under this theta");

        assert_eq!(
            pending.len(),
            2,
            "the duplicate must be dropped, the first occurrence and the non-equivalent one kept"
        );
        assert_eq!(
            pending[0].deleted, a.deleted,
            "the FIRST occurrence is kept, not the second"
        );
        assert_eq!(pending[0].needed, a.needed);
        assert_eq!(pending[1].deleted, c_not_equivalent.deleted);
        assert_eq!(pending[1].needed, c_not_equivalent.needed);
    }

    #[test]
    fn check_nogoods_keeps_every_nogood_when_none_are_equivalent() {
        // Three pairwise non-equivalent nogoods (different predicates entirely) must all survive
        // — the dedup must never drop a nogood that has no equivalent earlier in the list.
        let make = |functor: &str, var_name: &str| match probe_clobber(
            &fact(functor, vec![vterm(var_name)]),
            &fact(functor, vec![cterm("q")]),
            &Substitution::EMPTY,
        ) {
            ClobberProbe::Constrain(nogood) => nogood,
            other => panic!("expected Constrain, got {other:?}"),
        };
        let nogoods = vec![make("p", "x"), make("r", "y"), make("s", "z")];

        let pending = check_nogoods(nogoods.clone(), &Substitution::EMPTY)
            .expect("none of these are violated under the empty theta");

        assert_eq!(
            pending.len(),
            3,
            "no two of these are equivalent, so none may be dropped"
        );
        for (kept, original) in pending.iter().zip(nogoods.iter()) {
            assert_eq!(kept.deleted, original.deleted);
            assert_eq!(kept.needed, original.needed);
        }
    }

    // The branch-review chain domain (openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/design.md's "Amendment, 2026-09-23
    // (branch review: duplicate nogoods)"; corpus/Soundness/nogood-chain-stays-bounded.json):
    // `S0` (no preconditions) adds `p2(a)` and `p0(b)`; `S2(?x)` needs `p0(?x)` and `p2(?z)`, adds
    // `p2(?z)`, and deletes `p0(?z)` and `p2(?x)`. Regressing `p2(c)` through `S2` binds `?z ↦ c`
    // and records `Nogood(p2(?x), p2(c))`; each further regress step through `S2` for the newly
    // open `p0(?x)` deletes another `p2` fact and needs the still-open `p2(?x)` from the PREVIOUS
    // step, so without the dedup the same constraint (once its variables are walked to the current
    // step's fresh names) is re-recorded once per chain step, and the list grows as `C(k, 2)`. This
    // domain is unsolvable, so the search never finds a plan; it is bounded by `MaxIterations`
    // alone to keep the test itself bounded.
    fn nogood_chain_schemas() -> SchemaSet {
        let s0 = OperatorSchema::new(
            "S0",
            [],
            [],
            [fact("p2", vec![cterm("a")]), fact("p0", vec![cterm("b")])],
            [],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(2.0)));
        let s2 = OperatorSchema::new(
            "S2",
            [var("x")],
            [fact("p0", vec![vterm("x")]), fact("p2", vec![vterm("z")])],
            [fact("p2", vec![vterm("z")])],
            [fact("p0", vec![vterm("z")]), fact("p2", vec![vterm("x")])],
        )
        .unwrap()
        .with_cost(ActionCost::Static(cost(2.0)));
        SchemaSet::create([s0, s2]).unwrap()
    }

    fn nogood_chain_state() -> State {
        State::from_facts([
            gfact("p0", &["b"]),
            gfact("p0", &["c"]),
            gfact("p2", &["b"]),
        ])
    }

    #[test]
    fn nogood_chain_pending_lists_stay_linear_not_quadratic_in_depth() {
        // Reimplements the bare minimum of `plan`'s loop (as `run_resolve_move`/`run_regress_move`
        // already do at smaller scale) so the test can read each popped node's own pending-nogood
        // count via `Search::take_nogoods` — a diagnostic `plan`'s public return value does not
        // expose. 60 pops is deep enough to separate a linear pending list from a quadratic one
        // by a wide margin (see the assertions below) while keeping the test itself fast.
        const POP_BOUND: u64 = 60;
        let state = nogood_chain_state();
        let schemas = nogood_chain_schemas();
        let goal = Goal::of([fact("p2", vec![cterm("c")])]);
        let options = backward();
        let options = split(&options);
        let tables = build_selection_tables(&state, &schemas);

        let mut search = Search {
            heap: BinaryHeap::new(),
            sequence: 0,
            nodes_expanded: 0,
            plan_length_bound_pruned: false,
            best_open: goal.conditions().to_vec(),
            best_plan_length: 0,
            best_h: f64::INFINITY,
            best_f: f64::INFINITY,
            nogood_ledger: HashMap::new(),
            revisit_limit: Some(0),
            withheld: false,
        };
        let root = SearchNode {
            open: goal.conditions().to_vec(),
            protected: Vec::new(),
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: search.next_sequence(),
            revisits: 0,
        };
        search.consider(root, &options, &state, None);

        let mut max_pending = 0usize;
        let mut pops = 0u64;
        while pops < POP_BOUND {
            let Some(Reverse(entry)) = search.heap.pop() else {
                break;
            };
            pops += 1;
            let node = entry.node;
            let node_nogoods = search.take_nogoods(node.sequence);
            max_pending = max_pending.max(node_nogoods.len());
            if node.open.is_empty() {
                // This domain is unsolvable (no groundable solution exists), but a defensive
                // bound keeps this test from ever looping past POP_BOUND regardless.
                continue;
            }
            expand_node(
                &node,
                &state,
                &schemas,
                &options,
                &tables,
                &mut search,
                &node_nogoods,
                options.clock().now(),
            )
            .expect("no bound trips in this probe");
        }

        // Measured on this domain at POP_BOUND = 60 (re-run to confirm before writing this bound,
        // not guessed): the largest pending list seen across the run is 58 — one nogood recorded
        // per chain step, roughly, since each `S2` regress step re-derives what would otherwise be
        // an equivalent constraint to the previous step's, and the dedup collapses it to the
        // earlier occurrence. `max_pending <= POP_BOUND` pins that shape (linear, slope ~1) without
        // being fragile to a harmless off-by-one shift in exactly which node holds the longest
        // list. The real target this guards against is `C(POP_BOUND, 2)` = 1,770 — the pre-fix
        // quadratic shape — so the second assertion checks `max_pending` is nowhere near that
        // order of magnitude, not just under the loose linear ceiling.
        assert!(
            max_pending as u64 <= POP_BOUND,
            "largest pending nogood list across {POP_BOUND} pops was {max_pending}, which is not \
             linear in the pop count — dedup regressed back toward quadratic growth"
        );
        let quadratic_shape = POP_BOUND * (POP_BOUND - 1) / 2; // C(POP_BOUND, 2) = 1,770
        assert!(
            (max_pending as u64) * 4 < quadratic_shape,
            "max_pending={max_pending} is too close to the quadratic shape C({POP_BOUND}, 2) = \
             {quadratic_shape} for this to be confidently linear rather than quadratic"
        );
    }

    // See `run_regress_move`'s doc comment: pairs each surviving child with its nogoods pulled
    // from `search`'s side ledger. `node_nogoods` is passed straight through to `resolve_move` as
    // its `existing_nogoods` parameter — the caller's stand-in for what an earlier regress move
    // would have recorded on this node — and is never itself inserted into `search`'s ledger.
    fn run_resolve_move(
        node: &SearchNode,
        condition: &Fact,
        open_without_condition: &[Fact],
        initial_state: &State,
        options: &PlannerOptions,
        node_nogoods: &[Nogood],
    ) -> Vec<(SearchNode, Vec<Nogood>)> {
        let mut search = Search {
            heap: BinaryHeap::new(),
            sequence: 0,
            nodes_expanded: 0,
            plan_length_bound_pruned: false,
            best_open: Vec::new(),
            best_plan_length: 0,
            best_h: f64::INFINITY,
            best_f: f64::INFINITY,
            nogood_ledger: HashMap::new(),
            revisit_limit: None,
            withheld: false,
        };
        resolve_move(
            node,
            condition,
            open_without_condition,
            initial_state,
            &[],
            &split(options),
            &mut search,
            node_nogoods,
            options.clock().now(),
        )
        .expect("no bound trips in these probes");
        let mut nodes = Vec::new();
        while let Some(Reverse(entry)) = search.heap.pop() {
            nodes.push(entry.node);
        }
        nodes.sort_by_key(|node| node.sequence);
        nodes
            .into_iter()
            .map(|node| {
                let nogoods = search.nogoods_for(node.sequence).to_vec();
                (node, nogoods)
            })
            .collect()
    }

    #[test]
    fn a_violated_resolve_child_consumes_no_sequence_number() {
        // Node carries a nogood `d(?x) ≠ d(a)`, as a prior regress move would have recorded it.
        // Resolving `d(?x)` against three candidates in canonical order —
        // `d(a)` (violates: identical to the nogood), `d(b)`, `d(c)` (both settle it) — must push
        // exactly two children, and their sequence numbers must be consecutive from the starting
        // counter with no gap for the skipped, violated candidate.
        let nogood = match probe_clobber(
            &fact("d", vec![vterm("x")]),
            &fact("d", vec![cterm("a")]),
            &Substitution::EMPTY,
        ) {
            ClobberProbe::Constrain(nogood) => nogood,
            other => panic!("expected Constrain, got {other:?}"),
        };
        let node = SearchNode {
            open: vec![fact("d", vec![vterm("x")])],
            protected: Vec::new(),
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };
        let condition = fact("d", vec![vterm("x")]);
        let open_without_condition: [Fact; 0] = [];
        let state = State::from_facts([gfact("d", &["a"]), gfact("d", &["b"]), gfact("d", &["c"])]);
        let options = backward();

        let children = run_resolve_move(
            &node,
            &condition,
            &open_without_condition,
            &state,
            &options,
            &[nogood],
        );

        assert_eq!(
            children.len(),
            2,
            "the candidate binding ?x to `a` must be violated and not pushed"
        );
        let sequences: Vec<u64> = children.iter().map(|(child, _)| child.sequence).collect();
        assert_eq!(
            sequences,
            vec![0, 1],
            "the two surviving children must get consecutive sequence numbers starting at 0 — \
             the violated candidate must not have consumed one in between"
        );
        // Both surviving children settled the nogood (bound `?x` to something other than `a`), so
        // neither carries it forward.
        for (_, nogoods) in &children {
            assert_eq!(nogoods.as_slice(), []);
        }
    }

    #[test]
    fn a_violated_regress_child_also_consumes_no_sequence_number() {
        // Mirror of the resolve-side test above, but for `regress_move`'s own check (design
        // "Expanding a node" step 3.2): the branch's post-discharge θ″ already forces a parent
        // nogood to be identical, so the regressed child must not be pushed and must not consume a
        // sequence number either. `Act` (no preconditions) always matches; only the schema's own
        // instantiation-time θ (the parameter binding baked into the parent's nogood) decides
        // whether it violates.
        fn act_ground_schema() -> OperatorSchema {
            OperatorSchema::new("Act", [], [], [fact("achieved", vec![])], [])
                .unwrap()
                .with_cost(ActionCost::Static(cost(1.0)))
        }

        // Parent already carries a nogood that is identical under the EMPTY substitution
        // (`d(a)` vs `d(a)`) — an already-violated nogood is not realistic output of rule 1 (a
        // `Prune` never becomes a `Nogood`), but rule 2 must treat it as such wherever it is
        // found, which is exactly what this test isolates without needing a second schema to
        // manufacture the violation via regress.
        let nogood = Nogood {
            deleted: fact("d", vec![cterm("a")]),
            needed: fact("d", vec![cterm("a")]),
        };
        let node = SearchNode {
            open: vec![fact("wants", vec![])],
            protected: Vec::new(),
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };
        let schemas = SchemaSet::create([act_ground_schema()]).unwrap();
        let condition = fact("wants", vec![]);
        let open_without_condition: [Fact; 0] = [];
        let state = State::empty();
        let options = backward();

        let children: Vec<SearchNode> = nodes_only(run_regress_move_with_parent_nogoods(
            &node,
            &condition,
            &open_without_condition,
            &state,
            &schemas,
            &options,
            &[nogood],
        ));

        assert!(
            children.is_empty(),
            "the parent's already-identical nogood must violate every child, regress included"
        );
    }

    #[test]
    #[cfg_attr(
        not(debug_assertions),
        ignore = "the pending-at-solution check is a debug_assert!, compiled out in release builds"
    )]
    #[should_panic(expected = "pending nogood")]
    fn extract_solution_asserts_no_pending_nogood_at_a_groundable_solution() {
        // A defect check, not a caller-reachable outcome (design "At a solution" / rule 4): rule 2
        // should have caught any violation before a node with a pending nogood was ever pushed, so
        // a node reaching `extract_solution` with one left is a planner bug. This constructs that
        // bug directly, bypassing the search, to prove the assertion actually fires.
        let schema = OperatorSchema::new("Act", [], [], [fact("done", vec![])], [])
            .unwrap()
            .with_cost(ActionCost::Static(cost(1.0)));
        let node = SearchNode {
            open: Vec::new(),
            protected: Vec::new(),
            theta: Substitution::EMPTY,
            plan: vec![schema],
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };
        let goal = Goal::of([fact("done", vec![])]);
        let state = State::empty();
        let nogoods = [Nogood {
            deleted: fact("d", vec![cterm("a")]),
            needed: fact("d", vec![cterm("b")]),
        }];

        let _ = extract_solution(&node, &goal, &state, &nogoods);
    }

    // --- abandoning a discharge branch early (design "Abandoning a branch early") ---

    fn nullary(functor: &str) -> Fact {
        fact(functor, vec![])
    }

    fn unary(functor: &str, argument: Term) -> Fact {
        fact(functor, vec![argument])
    }

    fn operator(add: &[Fact], delete: &[Fact]) -> OperatorSchema {
        OperatorSchema::new("Op", [], [], add.to_vec(), delete.to_vec()).unwrap()
    }

    // Every outcome of the walk from an empty substitution, in order: the positions a complete
    // branch discharges, or the reason a partial one was abandoned.
    fn walk(
        schema: &OperatorSchema,
        open: &[Fact],
        protected: &[Fact],
        nogoods: &[Nogood],
    ) -> Vec<Result<Vec<usize>, RejectionReason>> {
        let mut order = canonical_indices(open, 0);
        order.extend(canonical_indices(protected, open.len()));
        DischargeWalk::new(
            &order,
            schema,
            Substitution::EMPTY,
            open,
            protected,
            nogoods,
            &[],
        )
        .map(|outcome| match outcome {
            WalkOutcome::Complete(branch) => Ok(branch.discharged),
            WalkOutcome::Abandoned(abandoned) => Err(abandoned.reason()),
        })
        .collect()
    }

    fn deletes_needed(fact: Fact) -> RejectionReason {
        RejectionReason::DeletesNeeded { fact }
    }

    #[test]
    fn a_binding_that_makes_a_delete_identical_to_a_kept_condition_abandons_the_branch() {
        // `p(?x)` is visited first and can only be kept. Supplying `q(?x)` then binds `?x` to `a`.
        let p_a = unary("p", cterm("a"));
        let schema = operator(&[unary("q", cterm("a"))], std::slice::from_ref(&p_a));
        let open = [unary("p", vterm("x")), unary("q", vterm("x"))];

        assert_eq!(
            walk(&schema, &open, &[], &[]),
            [Err(deletes_needed(p_a)), Ok(vec![])]
        );
    }

    #[test]
    fn a_delete_of_a_condition_nothing_can_supply_abandons_the_walk_at_its_start() {
        let schema = operator(&[nullary("m"), nullary("n")], &[nullary("site")]);
        let open = [nullary("m"), nullary("n")];

        assert_eq!(
            walk(&schema, &open, &[nullary("site")], &[]),
            [Err(deletes_needed(nullary("site")))]
        );
    }

    #[test]
    fn a_violated_constraint_of_the_parent_abandons_the_branch() {
        let d_a = unary("d", cterm("a"));
        let schema = operator(&[unary("m", cterm("a"))], &[]);
        let nogoods = [Nogood {
            deleted: unary("d", vterm("x")),
            needed: d_a.clone(),
        }];

        assert_eq!(
            walk(&schema, &[unary("m", vterm("x"))], &[], &nogoods),
            [
                Err(RejectionReason::ViolatesConstraint { fact: d_a }),
                Ok(vec![])
            ]
        );
    }

    #[test]
    fn a_delete_of_a_condition_that_can_still_be_supplied_abandons_only_the_keeping_choice() {
        let schema = operator(&[nullary("m"), nullary("p")], &[nullary("p")]);
        let open = [nullary("m"), nullary("p")];

        assert_eq!(
            walk(&schema, &open, &[], &[]),
            [
                Ok(vec![0, 1]),
                Err(deletes_needed(nullary("p"))),
                Ok(vec![1]),
                Err(deletes_needed(nullary("p"))),
            ]
        );
    }

    #[test]
    fn an_identical_delete_is_reported_before_a_violated_constraint() {
        let schema = operator(&[], &[nullary("p")]);
        let nogoods = [Nogood {
            deleted: nullary("d"),
            needed: nullary("d"),
        }];

        assert_eq!(
            walk(&schema, &[nullary("p")], &[], &nogoods),
            [Err(deletes_needed(nullary("p")))]
        );
    }

    #[test]
    fn the_reported_delete_follows_the_delete_list_before_the_conditions() {
        // The first delete names the later open condition, then the protected one.
        let open = [nullary("a"), nullary("b")];
        for (delete, expected) in [(["b", "a"], "b"), (["z", "a"], "z"), (["a", "z"], "a")] {
            let schema = operator(&[], &delete.map(nullary));

            assert_eq!(
                walk(&schema, &open, &[nullary("z")], &[]),
                [Err(deletes_needed(nullary(expected)))],
                "{delete:?}"
            );
        }
    }

    #[test]
    fn a_rejection_of_an_abandoned_branch_comes_between_two_created_nodes_in_walk_order() {
        let seen = Arc::new(std::sync::Mutex::new(Vec::new()));
        let recorder = Arc::clone(&seen);
        let options = backward().with_observer(Some(Arc::new(move |event: &SearchEvent| {
            recorder.lock().unwrap().push(match event {
                SearchEvent::NodeCreated { open, .. } => format!("created {}", open.len()),
                SearchEvent::CandidateRejected {
                    reason: RejectionReason::DeletesNeeded { fact },
                    ..
                } => format!("rejected {fact}"),
                other => format!("{other:?}"),
            });
        })));
        let schema = operator(&[nullary("g"), nullary("m"), nullary("n")], &[nullary("n")]);
        let node = SearchNode {
            open: ["g", "m", "n"].map(nullary).to_vec(),
            protected: Vec::new(),
            theta: Substitution::EMPTY,
            plan: Vec::new(),
            g: 0.0,
            sequence: 0,
            revisits: 0,
        };

        run_regress_move(
            &node,
            &nullary("g"),
            &["m", "n"].map(nullary),
            &State::empty(),
            &SchemaSet::create([schema]).unwrap(),
            &options,
        );

        assert_eq!(
            *seen.lock().unwrap(),
            ["created 0", "rejected n", "created 1", "rejected n"]
        );
    }

    // --- the walk against a plain one that completes every branch and then checks it ---

    #[derive(Clone, Debug)]
    struct WalkCase {
        open: Vec<Fact>,
        protected: Vec<Fact>,
        add: Vec<Fact>,
        delete: Vec<Fact>,
        nogoods: Vec<Nogood>,
    }

    fn walk_case() -> impl proptest::strategy::Strategy<Value = WalkCase> {
        use proptest::prelude::*;

        // Conditions and effects take their variables from different pools, as standardizing
        // apart would give.
        fn facts(
            variables: [&'static str; 2],
            count: std::ops::RangeInclusive<usize>,
        ) -> impl Strategy<Value = Vec<Fact>> {
            let term = prop_oneof![
                prop::sample::select(variables.to_vec()).prop_map(vterm),
                prop::sample::select(vec!["a", "b"]).prop_map(cterm),
            ];
            let one = (prop::sample::select(vec!["p", "q"]), term)
                .prop_map(|(functor, argument)| unary(functor, argument));
            prop::collection::vec(one, count)
        }

        let nogoods =
            (facts(["x", "y"], 0..=2), facts(["x", "y"], 2..=2)).prop_map(|(deleted, needed)| {
                deleted
                    .into_iter()
                    .zip(needed)
                    .map(|(deleted, needed)| Nogood { deleted, needed })
                    .collect()
            });
        (
            facts(["x", "y"], 0..=4),
            facts(["x", "y"], 0..=2),
            facts(["s", "t"], 0..=3),
            facts(["s", "t"], 0..=2),
            nogoods,
        )
            .prop_map(|(open, protected, add, delete, nogoods)| WalkCase {
                open,
                protected,
                add,
                delete,
                nogoods,
            })
    }

    // Every complete branch, with no check of any kind, in push order.
    fn plain_walk(
        add: &[Fact],
        conditions: &[Fact],
        order: &[usize],
        theta: Substitution,
        discharged: &mut Vec<usize>,
        matches: &mut (bool, bool),
        out: &mut Vec<(Substitution, Vec<usize>)>,
    ) {
        let Some((&index, rest)) = order.split_first() else {
            out.push((theta, discharged.clone()));
            return;
        };
        let mut free = None;
        let mut binding: Vec<Substitution> = Vec::new();
        for effect in add {
            match unify_facts(&conditions[index], effect, &theta) {
                Some(unified) if unified == theta => free = Some(unified),
                Some(unified) if !binding.contains(&unified) => binding.push(unified),
                _ => {}
            }
        }
        matches.0 |= free.is_some();
        matches.1 |= !binding.is_empty();
        for unified in free.into_iter().chain(binding) {
            discharged.push(index);
            plain_walk(add, conditions, rest, unified, discharged, matches, out);
            discharged.pop();
        }
        plain_walk(add, conditions, rest, theta, discharged, matches, out);
    }

    #[test]
    fn the_walk_completes_exactly_the_branches_that_pass_the_checks_made_at_the_end() {
        use proptest::test_runner::{Config, RngAlgorithm, TestRng, TestRunner};

        // Cases with a free match, a binding match, a doomed branch, and each reason to abandon.
        let seen: [std::cell::Cell<u32>; 5] = Default::default();
        let config = Config {
            cases: 4_000,
            failure_persistence: None,
            ..Config::default()
        };
        let rng = TestRng::deterministic_rng(RngAlgorithm::ChaCha);

        TestRunner::new_with_rng(config, rng)
            .run(&walk_case(), |case| {
                let schema = operator(&case.add, &case.delete);
                let conditions = [case.open.clone(), case.protected.clone()].concat();
                let mut order = canonical_indices(&case.open, 0);
                order.extend(canonical_indices(&case.protected, case.open.len()));

                let mut every = Vec::new();
                let mut matches = (false, false);
                plain_walk(
                    &case.add,
                    &conditions,
                    &order,
                    Substitution::EMPTY,
                    &mut Vec::new(),
                    &mut matches,
                    &mut every,
                );
                let total = every.len();
                every.retain(|(theta, discharged)| {
                    let doomed = |a: &Fact, b: &Fact| {
                        matches!(probe_clobber(a, b, theta), ClobberProbe::Prune)
                    };
                    let clobbers = case.delete.iter().any(|delete| {
                        conditions.iter().enumerate().any(|(index, needed)| {
                            !discharged.contains(&index) && doomed(delete, needed)
                        })
                    });
                    let violates = case
                        .nogoods
                        .iter()
                        .any(|nogood| doomed(&nogood.deleted, &nogood.needed));
                    !clobbers && !violates
                });

                let mut complete = Vec::new();
                let mut reasons = (false, false);
                for outcome in DischargeWalk::new(
                    &order,
                    &schema,
                    Substitution::EMPTY,
                    &case.open,
                    &case.protected,
                    &case.nogoods,
                    &[],
                ) {
                    match outcome {
                        WalkOutcome::Complete(branch) => {
                            complete.push((branch.theta, branch.discharged));
                        }
                        WalkOutcome::Abandoned(abandoned) => match abandoned.conflict {
                            Conflict::DeletesNeeded(_) => reasons.0 = true,
                            Conflict::ViolatesConstraint(_) => reasons.1 = true,
                        },
                    }
                }

                proptest::prop_assert_eq!(&complete, &every);
                let occurred = [
                    matches.0,
                    matches.1,
                    every.len() < total,
                    reasons.0,
                    reasons.1,
                ];
                for (count, occurred) in seen.iter().zip(occurred) {
                    count.set(count.get() + u32::from(occurred));
                }
                Ok(())
            })
            .unwrap();

        let seen = seen.map(std::cell::Cell::into_inner);
        println!("free, binding, doomed, deletesNeeded, violatesConstraint: {seen:?}");
        assert!(seen.iter().all(|&count| count >= 400), "{seen:?}");
    }

    // --- send + sync ---

    fn assert_send_sync<T: Send + Sync>() {}

    #[test]
    fn public_types_are_send_and_sync() {
        assert_send_sync::<PlanningSuccess>();
        assert_send_sync::<PlanningFailure>();
        assert_send_sync::<PlanningDiagnostics>();
        assert_send_sync::<PlanningFailureKind>();
        assert_send_sync::<UngroundedStep>();
    }
}

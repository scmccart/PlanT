//! The regressive A* planner: [`plan`] is the single entry point, searching backward from a goal
//! toward the initial state exactly as `docs/designs/planner.md`'s pseudocode describes — resolve
//! against the initial state, regress through standardized-apart operator schemas, prepending
//! each instantiated step so the final plan is already in execution order. A free function: every
//! piece of search state (the open list, the node sequence counter, the elapsed-time clock) is
//! local to one call, so concurrent calls need no locking.

use std::cmp::Reverse;
use std::collections::BinaryHeap;
use std::collections::HashMap;
use std::fmt;
use std::time::{Duration, Instant};

use plant_fact_store::State;
use plant_unification::{Constant, Fact, GroundFact, Substitution, Term, Variable, unify_facts};

use crate::cost::Cost;
use crate::goal::Goal;
use crate::options::PlannerOptions;
use crate::plan::{Plan, PlanStep};
use crate::schema::OperatorSchema;
use crate::schema_set::SchemaSet;

/// How a bounded planning call ended without producing a plan. Every kind is paired with
/// [`PlanningDiagnostics`] in [`PlanningFailure`] describing how far the search got.
///
/// Exhaustive by design: this is a closed, ADR-governed contract (ADR-0002, ADR-0005); hosts must
/// be able to match completely.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum PlanningFailureKind {
    /// The open list emptied with no solution node found (not even an unground one — see
    /// [`Self::UngroundPlanStep`]): the planner's reachable search space holds no plan for this
    /// goal under these schemas within the given bounds. It is reported separately from a tripped
    /// bound because the search finished rather than stopped early. It is **not** proof that no
    /// plan exists: regression discharges only the selected condition, and the clobber check is
    /// conservative, so some solvable goals end here (see Epic 14). A
    /// [`PlannerOptions::max_plan_length`] cut can also cause it
    /// ([`PlanningDiagnostics::plan_length_bound_pruned`]).
    SearchExhausted,
    /// [`PlannerOptions::max_iterations`] was reached before a solution node was found.
    IterationLimitReached,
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
            Self::IterationLimitReached => "iteration limit reached before a plan was found",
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

/// Search effort and progress from one planning call, attached to both [`PlanningSuccess`] and
/// [`PlanningFailure`] — nodes-expanded is needed in machine-readable form for successful calls
/// too, not only failed ones.
#[derive(Clone, Debug, PartialEq)]
pub struct PlanningDiagnostics {
    nodes_expanded: u64,
    elapsed: Duration,
    closest_goal_set: Vec<Fact>,
    closest_partial_plan_length: usize,
    plan_length_bound_pruned: bool,
}

impl PlanningDiagnostics {
    /// How many search nodes were popped from the open list and expanded.
    #[must_use]
    pub fn nodes_expanded(&self) -> u64 {
        self.nodes_expanded
    }

    /// Wall-clock time spent in the search loop, measured via the call's configured
    /// [`crate::options::Clock`].
    #[must_use]
    pub fn elapsed(&self) -> Duration {
        self.elapsed
    }

    /// The open (not-yet-accounted-for) condition set of the best node seen — lowest heuristic
    /// estimate, ties broken by lowest total cost so far. Empty on success, since a solution
    /// node's open set is empty by definition; on failure, the closer this is to the original
    /// goal's conditions, the less progress the search made.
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
    kind: PlanningFailureKind,
    diagnostics: PlanningDiagnostics,
    // Populated only for `PlanningFailureKind::UngroundPlanStep`; `None` for every other kind.
    ungrounded: Option<UngroundedStep>,
}

impl PlanningFailure {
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
        self.ungrounded.as_ref()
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
    plan: Plan,
    diagnostics: PlanningDiagnostics,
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

// --- internal search machinery (docs/designs/11-rust-port-design.md, "Internal search machinery") ---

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
#[derive(Clone)]
struct SearchNode {
    open: Vec<Fact>,
    protected: Vec<Fact>,
    theta: Substitution,
    plan: Vec<OperatorSchema>,
    g: f64,
    sequence: u64,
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
}

impl Search {
    fn next_sequence(&mut self) -> u64 {
        let sequence = self.sequence;
        self.sequence += 1;
        sequence
    }

    #[allow(clippy::float_cmp)] // mirrors the C# `h == bestH` tie-break exactly; heuristics never
    // produce NaN (documented host contract), so exact comparison is meaningful here.
    fn consider(
        &mut self,
        node: SearchNode,
        heuristic: &crate::options::PlanningHeuristic,
        initial_state: &State,
    ) {
        let h = heuristic(&node.open, &node.theta, initial_state);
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
        self.heap.push(Reverse(HeapEntry { key, node }));
    }

    fn diagnostics(&self, elapsed: Duration) -> PlanningDiagnostics {
        PlanningDiagnostics {
            nodes_expanded: self.nodes_expanded,
            elapsed,
            closest_goal_set: self.best_open.clone(),
            closest_partial_plan_length: self.best_plan_length,
            plan_length_bound_pruned: self.plan_length_bound_pruned,
        }
    }
}

/// Searches for a plan achieving `goal` from `initial_state` using `schemas`. Returns a
/// `Result` whose success side carries the ground [`Plan`] plus [`PlanningDiagnostics`], and
/// whose failure side carries the [`PlanningFailureKind`] plus the same diagnostics shape.
/// "No plan found" is always a returned value, never a panic.
///
/// A free function: every piece of search state is local to this call, so concurrent calls need
/// no locking.
///
/// # Errors
///
/// Returns [`PlanningFailure`] when the search is cancelled ([`PlanningFailureKind::Cancelled`]),
/// exceeds [`PlannerOptions::max_iterations`]
/// ([`PlanningFailureKind::IterationLimitReached`]), exceeds [`PlannerOptions::timeout`]
/// ([`PlanningFailureKind::TimeoutReached`]), or exhausts the open list with no solution found
/// ([`PlanningFailureKind::SearchExhausted`]) or with only unground solutions found
/// ([`PlanningFailureKind::UngroundPlanStep`]).
#[must_use = "a planning call's result must be inspected: a failure is a normal, silent-by-default outcome"]
pub fn plan(
    initial_state: &State,
    schemas: &SchemaSet,
    goal: &Goal,
    options: &PlannerOptions,
) -> Result<PlanningSuccess, PlanningFailure> {
    let start = options.clock().now();

    // Goal-already-satisfied fast path: an empty plan, trivially.
    if goal.is_satisfied_by(initial_state).is_some() {
        let diagnostics = PlanningDiagnostics {
            nodes_expanded: 0,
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

    // One O(n) pass each, computed once for the whole search: fewest-candidates-first condition
    // selection is an upper-bound estimate, not an exact unification count.
    let state_buckets = build_functor_arity_counts_ground(initial_state.facts());
    let add_effect_buckets =
        build_functor_arity_counts(schemas.schemas().iter().flat_map(OperatorSchema::add_list));

    let mut search = Search {
        heap: BinaryHeap::new(),
        sequence: 0,
        nodes_expanded: 0,
        plan_length_bound_pruned: false,
        best_open: goal.conditions().to_vec(),
        best_plan_length: 0,
        best_h: f64::INFINITY,
        best_f: f64::INFINITY,
    };

    let root = SearchNode {
        open: goal.conditions().to_vec(),
        protected: Vec::new(),
        theta: Substitution::EMPTY,
        plan: Vec::new(),
        g: 0.0,
        sequence: search.next_sequence(),
    };
    search.consider(root, options.heuristic(), initial_state);

    // The first solution node that failed to ground, with its plan length, reported only if the
    // search exhausts.
    let mut first_ungrounded: Option<(UngroundedStep, usize)> = None;

    loop {
        // Bound checkpoints at the top of every iteration, pinned order: cancellation →
        // iterations → timeout (clock consulted only when a timeout is set) → exhaustion.
        if let Some(failure) = check_bounds(&search, options, start) {
            return Err(failure);
        }

        let Some(Reverse(entry)) = search.heap.pop() else {
            return Err(match first_ungrounded {
                // Exhaustion's counters, but the closest node is the skipped solution itself: an
                // empty goal set and that solution's own plan length.
                Some((ungrounded, plan_length)) => {
                    let mut failure = make_failure(
                        PlanningFailureKind::UngroundPlanStep,
                        &search,
                        options,
                        start,
                    );
                    failure.diagnostics.closest_goal_set = Vec::new();
                    failure.diagnostics.closest_partial_plan_length = plan_length;
                    failure.ungrounded = Some(ungrounded);
                    failure
                }
                None => make_failure(
                    PlanningFailureKind::SearchExhausted,
                    &search,
                    options,
                    start,
                ),
            });
        };
        let node = entry.node;
        search.nodes_expanded += 1;

        if node.open.is_empty() {
            match extract_solution(&node, goal, initial_state) {
                Ok(solution) => {
                    // A solution node's own diagnostics: the open (goal) set is empty by
                    // definition, and the closest partial plan length is the solution's own step
                    // count.
                    let diagnostics = PlanningDiagnostics {
                        nodes_expanded: search.nodes_expanded,
                        elapsed: options.clock().now().duration_since(start),
                        closest_goal_set: Vec::new(),
                        closest_partial_plan_length: node.plan.len(),
                        plan_length_bound_pruned: search.plan_length_bound_pruned,
                    };
                    return Ok(PlanningSuccess {
                        plan: solution,
                        diagnostics,
                    });
                }
                // Per ADR-0005's amended Decision 2, an unground solution is skipped like a
                // pruned branch: a groundable solution may still follow. Only the first is kept
                // (lowest f, then insertion order), for reporting if the search exhausts.
                Err(ungrounded) => {
                    first_ungrounded.get_or_insert((ungrounded, node.plan.len()));
                    continue;
                }
            }
        }

        expand_node(
            &node,
            initial_state,
            schemas,
            options,
            &state_buckets,
            &add_effect_buckets,
            &mut search,
        );
    }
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
    PlanningFailure {
        kind,
        diagnostics: search.diagnostics(options.clock().now().duration_since(start)),
        ungrounded: None,
    }
}

// One node's expansion: select the fewest-candidates-first open condition, then branch on both
// the RESOLVE move (against the initial state) and the REGRESS move (through every schema),
// pushing every legal child onto `search`'s open list.
#[allow(clippy::too_many_arguments)] // each parameter is a genuinely independent piece of
// call-local search state (the node, the two static lookup tables, the mutable search state);
// bundling them into a struct would only relocate this list, not shorten it.
fn expand_node(
    node: &SearchNode,
    initial_state: &State,
    schemas: &SchemaSet,
    options: &PlannerOptions,
    state_buckets: &HashMap<(String, usize), usize>,
    add_effect_buckets: &HashMap<(String, usize), usize>,
    search: &mut Search,
) {
    let condition_index = select_condition(&node.open, state_buckets, add_effect_buckets);
    let condition = node.open[condition_index].clone();
    let mut open_without_condition = node.open.clone();
    open_without_condition.remove(condition_index);

    resolve_move(
        node,
        &condition,
        &open_without_condition,
        initial_state,
        options,
        search,
    );
    regress_move(
        node,
        &condition,
        &open_without_condition,
        initial_state,
        schemas,
        options,
        search,
    );
}

// Move 1: RESOLVE against the initial state — the condition moves open → protected.
fn resolve_move(
    node: &SearchNode,
    condition: &Fact,
    open_without_condition: &[Fact],
    initial_state: &State,
    options: &PlannerOptions,
    search: &mut Search,
) {
    for query_match in initial_state.matches(condition, &node.theta, options.candidate_ordering()) {
        let mut protected = node.protected.clone();
        protected.push(condition.clone());
        let child = SearchNode {
            open: open_without_condition.to_vec(),
            protected,
            theta: query_match.bindings,
            plan: node.plan.clone(),
            g: node.g,
            sequence: search.next_sequence(),
        };
        search.consider(child, options.heuristic(), initial_state);
    }
}

// Move 2: REGRESS through an operator whose add list achieves the condition. The clobber check is
// against the conditions the rest of the plan still depends on — (open − c) ∪ protected — which
// does not vary by schema or add effect, so it is computed once per node here rather than inside
// the inner loops.
#[allow(clippy::too_many_arguments)] // see `expand_node`.
fn regress_move(
    node: &SearchNode,
    condition: &Fact,
    open_without_condition: &[Fact],
    initial_state: &State,
    schemas: &SchemaSet,
    options: &PlannerOptions,
    search: &mut Search,
) {
    let mut needed_conditions = open_without_condition.to_vec();
    needed_conditions.extend(node.protected.iter().cloned());

    for schema in schemas.schemas() {
        // standardize_apart ONCE per (node, schema) expansion — every add-list effect below
        // shares this one fresh-variable copy.
        let standardized = schema.standardize_apart();

        for effect in standardized.add_list() {
            let Some(theta_prime) = unify_facts(condition, effect, &node.theta) else {
                continue;
            };

            // Clobber check: probe unifications are discarded, never merged into θ′.
            if clobbers(standardized.delete_list(), &needed_conditions, &theta_prime) {
                continue;
            }

            // MaxPlanLength prunes the branch rather than aborting the call: a plan of exactly the
            // cap length is legal, so the check is on the length the child WOULD have, one step
            // longer than its parent.
            if let Some(max_plan_length) = options.max_plan_length() {
                if node.plan.len() + 1 > max_plan_length {
                    search.plan_length_bound_pruned = true;
                    continue;
                }
            }

            let mut open = open_without_condition.to_vec();
            open.extend(standardized.preconditions().iter().cloned());

            let mut child_plan = Vec::with_capacity(node.plan.len() + 1);
            child_plan.push(standardized.clone());
            child_plan.extend(node.plan.iter().cloned());

            let g = node.g
                + standardized
                    .cost()
                    .evaluate(&theta_prime, initial_state)
                    .value();

            let child = SearchNode {
                open,
                protected: node.protected.clone(),
                theta: theta_prime,
                plan: child_plan,
                g,
                sequence: search.next_sequence(),
            };
            search.consider(child, options.heuristic(), initial_state);
        }
    }
}

// Fewest-candidates-first: the candidate count for a condition is an upper bound — the size of
// its functor/arity bucket in the initial state plus the number of add effects sharing that
// functor/arity across all schemas — never an exact unification count, which would run the very
// unifications this selection exists to avoid. Functor and arity are invariant under
// substitution (only argument identity can change), so the counts computed once at call start
// from the raw schema/state shapes stay valid for every node; no per-node re-application of θ is
// needed. Ties keep the earliest condition in `open`, deterministic without adding another
// ordering knob.
fn select_condition(
    open: &[Fact],
    state_buckets: &HashMap<(String, usize), usize>,
    add_effect_buckets: &HashMap<(String, usize), usize>,
) -> usize {
    let mut best_index = 0;
    let mut best_count = usize::MAX;

    for (index, condition) in open.iter().enumerate() {
        let key = (condition.functor().to_string(), condition.arity());
        let count = state_buckets.get(&key).copied().unwrap_or(0)
            + add_effect_buckets.get(&key).copied().unwrap_or(0);

        if count < best_count {
            best_count = count;
            best_index = index;
        }
    }

    best_index
}

// The clobber check (docs/designs/planner.md's "The Clobber Check"): each delete effect of the
// candidate operator is unified against every condition the plan still depends on, as a probe
// only — the substitution a successful probe would produce is discarded here, never merged into
// θ′, which is exactly what keeps a clobber check from silently altering the real search state.
// Any single hit prunes the whole branch. This is sound but conservative by design: a delete
// effect that is merely unifiable with a needed condition is rejected even if the two would
// ultimately bind to different objects.
fn clobbers(delete_list: &[Fact], needed_conditions: &[Fact], theta: &Substitution) -> bool {
    delete_list.iter().any(|delete| {
        needed_conditions
            .iter()
            .any(|needed| unify_facts(delete, needed, theta).is_some())
    })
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
        let add_list = ground_facts(schema, schema.add_list(), &node.theta)?;
        let delete_list = ground_facts(schema, schema.delete_list(), &node.theta)?;

        // Two-phase cost scheme: g accumulated the regress-time estimate; the reported step cost
        // re-evaluates under the final, fully ground substitution.
        let cost = schema.cost().evaluate(&node.theta, initial_state);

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

    use plant_fact_store::State;
    use plant_unification::{Constant, Fact, GroundFact, Term, Variable};

    use super::*;
    use crate::options::{CancellationToken, Clock, PlannerOptions};
    use crate::schema::ActionCost;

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

    // The `mature/1` bucket's default (unordered) enumeration is not pinned across process runs
    // (the fact store documents the same nondeterminism for `State::matches` directly). The
    // worked trace names oak3 specifically, so this ordering pins candidate order the same way a
    // host would (`PlannerOptions::candidate_ordering`) rather than asserting on an unspecified
    // enumeration — mirrors the C# `PlannerTests.PreferOak3` comparer exactly.
    fn prefer_oak3() -> plant_fact_store::CandidateOrdering {
        plant_fact_store::CandidateOrdering::new(|a, b| b.to_string().cmp(&a.to_string()))
    }

    #[test]
    fn firewood_worked_trace_produces_the_exact_plan_at_cost_seven() {
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let options = PlannerOptions::default().with_candidate_ordering(Some(prefer_oak3()));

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
        assert!(steps[0].delete_list().is_empty());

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
        let options = PlannerOptions::default();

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
        let options = PlannerOptions::default();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        let chop = success
            .plan()
            .steps()
            .iter()
            .find(|step| step.schema_name() == "ChopLog")
            .expect("expected a ChopLog step");
        assert_eq!(chop.arguments().len(), 1);
        let bound_tree = &chop.arguments()[0];
        assert!(
            bound_tree == &Constant::str("oak3").unwrap()
                || bound_tree == &Constant::str("birch7").unwrap()
        );
    }

    // --- determinism ---

    #[test]
    fn identical_inputs_produce_identical_plans_across_two_runs() {
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let options = PlannerOptions::default();

        let first = plan(&state, &schemas, &goal, &options).expect("expected a plan");
        let second = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        assert_eq!(first.plan(), second.plan());
        assert_eq!(
            first.diagnostics().nodes_expanded(),
            second.diagnostics().nodes_expanded()
        );
    }

    // --- goal-already-satisfied fast path ---

    #[test]
    fn goal_already_satisfied_returns_an_empty_plan_at_zero_cost() {
        let state = State::from_facts([gfact("hasFirewood", &[])]);
        let schemas = SchemaSet::create([]).unwrap();
        let goal = firewood_goal();
        let options = PlannerOptions::default();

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
        let options = PlannerOptions::default();

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
    }

    #[test]
    fn goal_with_no_applicable_schema_exhausts_the_search() {
        let state = State::from_facts([gfact("mature", &["oak3"])]);
        let schemas = firewood_schemas();
        let goal = Goal::of([fact("hasWings", vec![])]);
        let options = PlannerOptions::default();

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
        let options = PlannerOptions::default();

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
        let options = PlannerOptions::default().with_max_iterations(Some(1));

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
        let options = PlannerOptions::default()
            .with_timeout(Some(Duration::from_millis(1)))
            .with_clock(clock);

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::TimeoutReached);
    }

    // A `Clock` test double with no real waiting: `now()` returns `start + 0ms, start + 1ms,
    // start + 2ms, ...` on successive calls, one call per loop iteration's timeout check (`start`
    // itself is established by one extra call before the loop begins), so a caller can predict
    // exactly how many iterations it takes to cross a given timeout — mirrors C#'s
    // `SteppingTimeProvider` and `Plan_TimeoutElapses_ReturnsTimeoutReachedWithNoRealWaiting`.
    struct SteppingClock(std::sync::atomic::AtomicU64, std::time::Instant);
    impl Clock for SteppingClock {
        fn now(&self) -> std::time::Instant {
            self.1 + Duration::from_millis(self.0.fetch_add(1, AtomicOrdering::Relaxed))
        }
    }

    #[test]
    fn timeout_trips_after_exactly_the_predicted_number_of_expansions_with_no_real_waiting() {
        // One `now()` call establishes `start`; from then on, exactly one more call happens per
        // loop iteration's timeout check (`max_iterations` is disabled so it never
        // short-circuits first). Iteration k's check reads `start + k` ms, so a 3ms budget trips
        // at k = 3 — i.e. after exactly 2 nodes have already been popped and expanded.
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let clock = Arc::new(SteppingClock(AtomicU64::new(0), std::time::Instant::now()));
        let options = PlannerOptions::default()
            .with_max_iterations(None)
            .with_timeout(Some(Duration::from_millis(3)))
            .with_clock(clock);

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::TimeoutReached);
        assert_eq!(failure.diagnostics().nodes_expanded(), 2);
    }

    // --- cancellation ---

    #[test]
    fn pre_cancelled_token_reports_cancelled_before_any_expansion() {
        let state = State::empty();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let token = CancellationToken::new();
        token.cancel();
        let options = PlannerOptions::default().with_cancellation(token);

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
        let options = PlannerOptions::default()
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
        let options = PlannerOptions::default().with_max_plan_length(Some(1));

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
        assert!(failure.diagnostics().plan_length_bound_pruned());
    }

    #[test]
    fn max_plan_length_exactly_sufficient_still_succeeds() {
        let state = firewood_initial_state();
        let schemas = firewood_schemas();
        let goal = firewood_goal();
        let options = PlannerOptions::default().with_max_plan_length(Some(3));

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
        let options = PlannerOptions::default();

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
        let options = PlannerOptions::default();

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
        let options = PlannerOptions::default();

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
        let options = PlannerOptions::default().with_max_iterations(Some(3));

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
        let options = PlannerOptions::default();

        let success = plan(&state, &schemas, &goal, &options).expect("expected a plan");

        assert!(!success.plan().is_empty());
    }

    #[test]
    fn every_other_failure_kind_carries_no_ungrounded_payload() {
        let state = State::empty();
        let schemas = SchemaSet::create([]).unwrap();
        let goal = Goal::of([fact("hasFirewood", vec![])]);
        let options = PlannerOptions::default();

        let failure = plan(&state, &schemas, &goal, &options).expect_err("expected a failure");

        assert_eq!(failure.kind(), PlanningFailureKind::SearchExhausted);
        assert!(failure.ungrounded().is_none());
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

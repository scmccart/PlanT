//! Per-call planner configuration: bounds, heuristic, candidate ordering, clock, and cancellation.

use std::fmt;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::{Duration, Instant};

use plant_fact_store::{CandidateOrdering, State};
use plant_unification::{Fact, Substitution};

use crate::heuristics;
use crate::search_event::SearchObserver;

/// A pluggable search-ordering strategy: given the conditions still open at a search node, the
/// bindings accumulated so far, and the initial state the plan must start from, estimates how far
/// that node is from a solution. Higher values mean "farther"; `0.0` means "looks solved".
///
/// Host contract, documented rather than policed (a misbehaving implementation degrades search
/// ordering, never soundness — the clobber check and resolve/regress legality do not depend on
/// this value): the function must be pure (same inputs, same result, no side effects) and must
/// never return a negative value. [`heuristics::unsatisfied_condition_count`] is the documented
/// default.
pub type PlanningHeuristic = Arc<dyn Fn(&[Fact], &Substitution, &State) -> f64 + Send + Sync>;

/// A source of wall-clock time, abstracted so planning tests can drive [`PlannerOptions::timeout`]
/// deterministically without sleeping.
pub trait Clock: Send + Sync {
    /// The current instant, per this clock's notion of "now".
    fn now(&self) -> Instant;
}

/// The real system clock: [`Clock::now`] delegates to [`Instant::now`]. The default
/// [`PlannerOptions::clock`].
#[derive(Clone, Copy, Debug, Default)]
pub struct SystemClock;

impl Clock for SystemClock {
    fn now(&self) -> Instant {
        Instant::now()
    }
}

/// Cooperative cancellation for a planning call: a cheaply-cloned handle over a shared flag.
/// Cloning shares the same underlying flag — cancelling any clone cancels every clone, and the
/// caller that holds one can signal a search running with another. The default constructs a token
/// that is never cancelled.
///
/// Per ADR-0002, a cancelled token is an expected, bounded-search outcome, not a defect:
/// [`crate::planner::plan`] polls it at the same per-iteration checkpoint as every other bound and
/// exits through [`crate::planner::PlanningFailureKind::Cancelled`] with full diagnostics,
/// deliberately never panicking.
#[derive(Clone, Debug)]
pub struct CancellationToken(Arc<AtomicBool>);

impl CancellationToken {
    /// Constructs a token that is not cancelled.
    #[must_use]
    pub fn new() -> Self {
        Self(Arc::new(AtomicBool::new(false)))
    }

    /// Signals cancellation. Every clone of this token observes it via [`Self::is_cancelled`].
    pub fn cancel(&self) {
        self.0.store(true, Ordering::Relaxed);
    }

    /// Whether this token (or any clone of it) has been cancelled.
    #[must_use]
    pub fn is_cancelled(&self) -> bool {
        self.0.load(Ordering::Relaxed)
    }
}

impl Default for CancellationToken {
    fn default() -> Self {
        Self::new()
    }
}

/// Per-invocation configuration for a [`crate::planner::plan`] call: performance bounds, the
/// search heuristic, candidate ordering, the clock bounds are measured against, and an optional
/// search observer.
///
/// `#[non_exhaustive]` and constructed only via [`PlannerOptions::default`] plus consuming
/// `with_*` setters — a host can call the planner with no options at all
/// (`PlannerOptions::default()`), and every field has a documented, sensible default: a
/// safety-backstop [`Self::max_iterations`] and [`Self::max_nodes_created`], with
/// [`Self::timeout`] and [`Self::max_plan_length`] unbounded until a host opts in.
#[derive(Clone)]
#[non_exhaustive]
pub struct PlannerOptions {
    max_iterations: Option<u64>,
    max_nodes_created: Option<u64>,
    timeout: Option<Duration>,
    max_plan_length: Option<usize>,
    max_selection_revisits: Option<u64>,
    heuristic: PlanningHeuristic,
    candidate_ordering: Option<CandidateOrdering>,
    clock: Arc<dyn Clock>,
    cancellation: CancellationToken,
    branch_over_tied_conditions: bool,
    observer: Option<SearchObserver>,
}

impl PlannerOptions {
    /// Safety backstop on nodes expanded before the search gives up; `None` means unbounded.
    /// Defaults to `Some(20_000)`.
    #[must_use]
    pub fn max_iterations(&self) -> Option<u64> {
        self.max_iterations
    }

    /// Returns a copy of this options value with [`Self::max_iterations`] replaced.
    #[must_use]
    pub fn with_max_iterations(mut self, max_iterations: Option<u64>) -> Self {
        self.max_iterations = max_iterations;
        self
    }

    /// Cap on the nodes the search may create, which is the nodes it pushes onto the open list, the
    /// root included; `None` means no limit. Defaults to `Some(200_000)`.
    ///
    /// [`Self::max_iterations`] caps the nodes popped, and one popped node can push any number of
    /// children, so this is the bound on how much a call holds in memory. It bounds a count, not
    /// bytes: a node grows with its open conditions and its plan. The limit is exact. The search
    /// never creates more nodes than this, and it fails with
    /// [`crate::planner::PlanningFailureKind::NodeLimitReached`] only when a node that passed
    /// every other check could not be pushed. `Some(0)` fails any call whose goal does not
    /// already hold, before the root is pushed.
    #[must_use]
    pub fn max_nodes_created(&self) -> Option<u64> {
        self.max_nodes_created
    }

    /// Returns a copy of this options value with [`Self::max_nodes_created`] replaced.
    #[must_use]
    pub fn with_max_nodes_created(mut self, max_nodes_created: Option<u64>) -> Self {
        self.max_nodes_created = max_nodes_created;
        self
    }

    /// Wall-clock budget for the whole call, measured via [`Self::clock`]; `None` (the default)
    /// means unbounded. It is checked before each node is expanded and, inside an expansion,
    /// before each condition is selected and before each candidate is examined.
    #[must_use]
    pub fn timeout(&self) -> Option<Duration> {
        self.timeout
    }

    /// Returns a copy of this options value with [`Self::timeout`] replaced.
    #[must_use]
    pub fn with_timeout(mut self, timeout: Option<Duration>) -> Self {
        self.timeout = timeout;
        self
    }

    /// Maximum steps a candidate plan may reach before its branch is pruned; `None` (the default)
    /// means unbounded.
    #[must_use]
    pub fn max_plan_length(&self) -> Option<usize> {
        self.max_plan_length
    }

    /// Returns a copy of this options value with [`Self::max_plan_length`] replaced.
    #[must_use]
    pub fn with_max_plan_length(mut self, max_plan_length: Option<usize>) -> Self {
        self.max_plan_length = max_plan_length;
        self
    }

    /// How many moves on a path may be made for a condition other than the preferred one; `None`
    /// (the default) means no limit.
    ///
    /// At each node the planner prefers one open condition. The achiever of the condition it works
    /// on becomes the last step of the remaining plan, so a search that never tries another
    /// condition misses every plan that ends differently. The planner therefore searches in passes
    /// that allow 0, 1, 2 and then any number of such revisits, and that share
    /// [`Self::max_iterations`] (docs/designs/planner.md, "Preferred Conditions and Alternatives").
    ///
    /// With no limit, [`crate::planner::PlanningFailureKind::SearchExhausted`] means that the goal
    /// has no plan within [`Self::max_plan_length`]. The price is that a goal with no plan takes
    /// longer to report, and can trip a bound instead. `Some(0)` runs the first pass alone, under
    /// the whole iteration cap: a faster "no" that means only that this search found no plan.
    #[must_use]
    pub fn max_selection_revisits(&self) -> Option<u64> {
        self.max_selection_revisits
    }

    /// Returns a copy of this options value with [`Self::max_selection_revisits`] replaced.
    #[must_use]
    pub fn with_max_selection_revisits(mut self, max_selection_revisits: Option<u64>) -> Self {
        self.max_selection_revisits = max_selection_revisits;
        self
    }

    /// The search-ordering heuristic; defaults to
    /// [`heuristics::unsatisfied_condition_count`].
    #[must_use]
    pub fn heuristic(&self) -> &PlanningHeuristic {
        &self.heuristic
    }

    /// Returns a copy of this options value with [`Self::heuristic`] replaced.
    #[must_use]
    pub fn with_heuristic(mut self, heuristic: PlanningHeuristic) -> Self {
        self.heuristic = heuristic;
        self
    }

    /// Per-call candidate ordering: the order in which the planner tries the facts that match a
    /// condition. `None` (the default) falls back to the initial state's own default ordering
    /// ([`plant_fact_store::State::default_ordering`]). Facts the ordering ranks equal, and all
    /// facts when there is no ordering at all, are tried in the canonical condition order,
    /// ascending, so the result never depends on how the state was built.
    #[must_use]
    pub fn candidate_ordering(&self) -> Option<&CandidateOrdering> {
        self.candidate_ordering.as_ref()
    }

    /// Returns a copy of this options value with [`Self::candidate_ordering`] replaced.
    #[must_use]
    pub fn with_candidate_ordering(
        mut self,
        candidate_ordering: Option<CandidateOrdering>,
    ) -> Self {
        self.candidate_ordering = candidate_ordering;
        self
    }

    /// The time source [`Self::timeout`] is measured against; defaults to [`SystemClock`]. Tests
    /// substitute a fake so timeout behavior is exercised without waiting in real time.
    #[must_use]
    pub fn clock(&self) -> &Arc<dyn Clock> {
        &self.clock
    }

    /// Returns a copy of this options value with [`Self::clock`] replaced.
    #[must_use]
    pub fn with_clock(mut self, clock: Arc<dyn Clock>) -> Self {
        self.clock = clock;
        self
    }

    /// The cooperative cancellation token, polled wherever [`Self::timeout`] is checked and before
    /// it; defaults to a token that is never cancelled.
    #[must_use]
    pub fn cancellation(&self) -> &CancellationToken {
        &self.cancellation
    }

    /// Returns a copy of this options value with [`Self::cancellation`] replaced.
    #[must_use]
    pub fn with_cancellation(mut self, cancellation: CancellationToken) -> Self {
        self.cancellation = cancellation;
        self
    }

    /// Whether the planner prefers every condition tied for the fewest candidates, instead of the
    /// single consumer-first winner. Defaults to `false`.
    ///
    /// It changes the order of the search, not whether a plan can be reached: that is what
    /// [`Self::max_selection_revisits`] decides (ADR-0020). It can find a cheaper plan in the
    /// first pass, at a cost the host chooses to pay. The design's measured figures: turning this
    /// on moves `survival-agent` from 164 to 6,653 nodes expanded and `blocks-world-sussman` from
    /// 17 to 730 — do not enable it on a hot path without measuring.
    #[must_use]
    pub fn branch_over_tied_conditions(&self) -> bool {
        self.branch_over_tied_conditions
    }

    /// Returns a copy of this options value with [`Self::branch_over_tied_conditions`] replaced.
    #[must_use]
    pub fn with_branch_over_tied_conditions(mut self, branch_over_tied_conditions: bool) -> Self {
        self.branch_over_tied_conditions = branch_over_tied_conditions;
        self
    }

    /// The observer told what the search does; `None` (the default) means nothing watches it. See
    /// [`SearchObserver`] for the host contract.
    #[must_use]
    pub fn observer(&self) -> Option<&SearchObserver> {
        self.observer.as_ref()
    }

    /// Returns a copy of this options value with [`Self::observer`] replaced.
    #[must_use]
    pub fn with_observer(mut self, observer: Option<SearchObserver>) -> Self {
        self.observer = observer;
        self
    }
}

impl Default for PlannerOptions {
    fn default() -> Self {
        Self {
            max_iterations: Some(20_000),
            max_nodes_created: Some(200_000),
            timeout: None,
            max_plan_length: None,
            max_selection_revisits: None,
            heuristic: Arc::new(heuristics::unsatisfied_condition_count),
            candidate_ordering: None,
            clock: Arc::new(SystemClock),
            cancellation: CancellationToken::default(),
            branch_over_tied_conditions: false,
            observer: None,
        }
    }
}

impl fmt::Debug for PlannerOptions {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.debug_struct("PlannerOptions")
            .field("max_iterations", &self.max_iterations)
            .field("max_nodes_created", &self.max_nodes_created)
            .field("timeout", &self.timeout)
            .field("max_plan_length", &self.max_plan_length)
            .field("max_selection_revisits", &self.max_selection_revisits)
            .field("heuristic", &"<fn>")
            .field("candidate_ordering", &self.candidate_ordering.is_some())
            .field("clock", &"<dyn Clock>")
            .field("cancellation", &self.cancellation.is_cancelled())
            .field(
                "branch_over_tied_conditions",
                &self.branch_over_tied_conditions,
            )
            .field("observer", &self.observer.is_some())
            .finish()
    }
}

#[cfg(test)]
#[allow(clippy::float_cmp)] // exact heuristic-value round-tripping is the point here.
mod tests {
    use super::*;

    fn assert_send_sync<T: Send + Sync>() {}

    #[test]
    fn public_types_are_send_and_sync() {
        assert_send_sync::<PlannerOptions>();
        assert_send_sync::<CancellationToken>();
        assert_send_sync::<SystemClock>();
    }

    // --- defaults ---

    #[test]
    fn default_max_iterations_is_twenty_thousand() {
        assert_eq!(PlannerOptions::default().max_iterations(), Some(20_000));
    }

    #[test]
    fn default_max_nodes_created_is_two_hundred_thousand() {
        assert_eq!(PlannerOptions::default().max_nodes_created(), Some(200_000));
    }

    #[test]
    fn with_max_nodes_created_replaces_the_default_and_none_removes_the_limit() {
        let options = PlannerOptions::default().with_max_nodes_created(Some(243));
        assert_eq!(options.max_nodes_created(), Some(243));
        // A limit of zero is representable: it is a limit, not "unbounded".
        let options = options.with_max_nodes_created(Some(0));
        assert_eq!(options.max_nodes_created(), Some(0));
        let options = options.with_max_nodes_created(None);
        assert_eq!(options.max_nodes_created(), None);
    }

    #[test]
    fn with_max_nodes_created_leaves_the_other_bounds_alone() {
        let options = PlannerOptions::default().with_max_nodes_created(Some(7));
        assert_eq!(options.max_iterations(), Some(20_000));
        assert_eq!(options.timeout(), None);
        assert_eq!(options.max_plan_length(), None);
    }

    #[test]
    fn default_timeout_is_unbounded() {
        assert_eq!(PlannerOptions::default().timeout(), None);
    }

    #[test]
    fn default_max_plan_length_is_unbounded() {
        assert_eq!(PlannerOptions::default().max_plan_length(), None);
    }

    #[test]
    fn with_max_selection_revisits_replaces_the_default_and_none_removes_the_limit() {
        // A negative limit is unrepresentable: the type is unsigned.
        assert_eq!(PlannerOptions::default().max_selection_revisits(), None);
        let options = PlannerOptions::default().with_max_selection_revisits(Some(3));
        assert_eq!(options.max_selection_revisits(), Some(3));
        let options = options.with_max_selection_revisits(Some(0));
        assert_eq!(options.max_selection_revisits(), Some(0));
        let options = options.with_max_selection_revisits(None);
        assert_eq!(options.max_selection_revisits(), None);
    }

    #[test]
    fn default_candidate_ordering_is_none() {
        assert!(PlannerOptions::default().candidate_ordering().is_none());
    }

    #[test]
    fn default_cancellation_is_not_cancelled() {
        assert!(!PlannerOptions::default().cancellation().is_cancelled());
    }

    #[test]
    fn default_branch_over_tied_conditions_is_false() {
        assert!(!PlannerOptions::default().branch_over_tied_conditions());
    }

    #[test]
    fn default_observer_is_none() {
        assert!(PlannerOptions::default().observer().is_none());
    }

    #[test]
    fn default_heuristic_is_unsatisfied_condition_count() {
        use plant_fact_store::State;
        use plant_unification::{Constant, Fact, GroundFact, Substitution, Term};

        let state =
            State::from_facts([
                GroundFact::new("mature", [Constant::str("oak3").unwrap()]).unwrap()
            ]);
        let open = [Fact::new("mature", [Term::Constant(Constant::str("oak3").unwrap())]).unwrap()];

        let value = (PlannerOptions::default().heuristic())(&open, &Substitution::EMPTY, &state);

        assert_eq!(value, 0.0);
    }

    // --- with_* setters chain ---

    #[test]
    fn with_max_iterations_replaces_the_default() {
        let options = PlannerOptions::default().with_max_iterations(Some(5));
        assert_eq!(options.max_iterations(), Some(5));
    }

    #[test]
    fn with_max_iterations_none_means_unbounded() {
        let options = PlannerOptions::default().with_max_iterations(None);
        assert_eq!(options.max_iterations(), None);
    }

    #[test]
    fn with_timeout_replaces_the_default() {
        let options = PlannerOptions::default().with_timeout(Some(Duration::from_secs(5)));
        assert_eq!(options.timeout(), Some(Duration::from_secs(5)));
    }

    #[test]
    fn with_max_plan_length_replaces_the_default() {
        let options = PlannerOptions::default().with_max_plan_length(Some(3));
        assert_eq!(options.max_plan_length(), Some(3));
    }

    #[test]
    fn with_clock_replaces_the_default() {
        struct FixedClock(Instant);
        impl Clock for FixedClock {
            fn now(&self) -> Instant {
                self.0
            }
        }

        let fixed = Instant::now();
        let options = PlannerOptions::default().with_clock(Arc::new(FixedClock(fixed)));

        assert_eq!(options.clock().now(), fixed);
    }

    #[test]
    fn with_cancellation_replaces_the_default() {
        let token = CancellationToken::new();
        token.cancel();
        let options = PlannerOptions::default().with_cancellation(token);

        assert!(options.cancellation().is_cancelled());
    }

    #[test]
    fn with_branch_over_tied_conditions_replaces_the_default() {
        let options = PlannerOptions::default().with_branch_over_tied_conditions(true);
        assert!(options.branch_over_tied_conditions());
    }

    #[test]
    fn with_observer_replaces_the_default() {
        let observer: SearchObserver = Arc::new(|_| {});
        let options = PlannerOptions::default().with_observer(Some(Arc::clone(&observer)));
        assert!(Arc::ptr_eq(options.observer().unwrap(), &observer));
        assert!(options.with_observer(None).observer().is_none());
    }

    #[test]
    fn debug_output_says_whether_there_is_an_observer() {
        let expected = |observer: bool| {
            format!(
                "PlannerOptions {{ max_iterations: Some(20000), \
                 max_nodes_created: Some(200000), timeout: None, \
                 max_plan_length: None, max_selection_revisits: None, \
                 heuristic: \"<fn>\", candidate_ordering: false, clock: \"<dyn Clock>\", cancellation: false, \
                 branch_over_tied_conditions: false, observer: {observer} }}"
            )
        };
        let options = PlannerOptions::default();
        assert_eq!(format!("{options:?}"), expected(false));
        let options = options.with_observer(Some(Arc::new(|_| {})));
        assert_eq!(format!("{options:?}"), expected(true));
    }

    #[test]
    fn setters_chain_fluently() {
        let options = PlannerOptions::default()
            .with_max_iterations(Some(1))
            .with_max_nodes_created(Some(2))
            .with_timeout(Some(Duration::from_secs(1)))
            .with_max_plan_length(Some(1))
            .with_branch_over_tied_conditions(true);

        assert_eq!(options.max_iterations(), Some(1));
        assert_eq!(options.max_nodes_created(), Some(2));
        assert_eq!(options.timeout(), Some(Duration::from_secs(1)));
        assert_eq!(options.max_plan_length(), Some(1));
        assert!(options.branch_over_tied_conditions());
    }

    // --- CancellationToken ---

    #[test]
    fn cancellation_token_default_is_not_cancelled() {
        assert!(!CancellationToken::default().is_cancelled());
    }

    #[test]
    fn cancellation_token_cancel_is_observed() {
        let token = CancellationToken::new();
        assert!(!token.is_cancelled());
        token.cancel();
        assert!(token.is_cancelled());
    }

    #[test]
    fn cancellation_token_clone_shares_the_flag() {
        let token = CancellationToken::new();
        let clone = token.clone();

        token.cancel();

        assert!(clone.is_cancelled());
    }

    // --- SystemClock ---

    #[test]
    fn system_clock_now_advances() {
        let clock = SystemClock;
        let first = clock.now();
        let second = clock.now();
        assert!(second >= first);
    }
}

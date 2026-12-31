//! Per-call planner configuration: strategy, bounds, clock, cancellation, and observer.

use std::fmt;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::{Duration, Instant};

use crate::search_event::SearchObserver;
use crate::strategy::PlanningStrategy;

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

/// Per-invocation configuration for a [`crate::planner::plan`] call: the strategy, the performance
/// bounds, the clock they are measured against, and an optional search observer.
///
/// `#[non_exhaustive]` and constructed only via [`PlannerOptions::default`] plus consuming
/// `with_*` setters — a host can call the planner with no options at all
/// (`PlannerOptions::default()`), and every field has a documented, sensible default: a
/// safety-backstop [`Self::max_iterations`], [`Self::max_nodes_created`] and
/// [`Self::max_ground_steps`], with [`Self::timeout`] and [`Self::max_plan_length`] unbounded until
/// a host opts in.
#[derive(Clone)]
#[non_exhaustive]
pub struct PlannerOptions {
    strategy: PlanningStrategy,
    max_iterations: Option<u64>,
    max_nodes_created: Option<u64>,
    max_ground_steps: Option<u64>,
    timeout: Option<Duration>,
    max_plan_length: Option<usize>,
    clock: Arc<dyn Clock>,
    cancellation: CancellationToken,
    observer: Option<SearchObserver>,
}

impl PlannerOptions {
    /// The search the call runs. Defaults to [`PlanningStrategy::Forward`], which returns the
    /// cheapest plan and exhausts only when there is no plan.
    #[must_use]
    pub fn strategy(&self) -> &PlanningStrategy {
        &self.strategy
    }

    /// Returns a copy of this options value with [`Self::strategy`] replaced. Accepts a
    /// [`BackwardSettings`](crate::BackwardSettings) as the backward strategy with those settings.
    #[must_use]
    pub fn with_strategy(mut self, strategy: impl Into<PlanningStrategy>) -> Self {
        self.strategy = strategy.into();
        self
    }

    /// Safety backstop on nodes expanded before the search gives up; `None` means unbounded.
    /// Defaults to `Some(20_000)`. An expanded node is one popped from the open list under the
    /// backward strategy, and a state whose steps were tried under the forward ones.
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
    /// [`Self::max_iterations`] caps the nodes expanded, and one expansion can push any number of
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

    /// Cap on the ground steps a forward strategy lists before it searches; `None` means no limit.
    /// Defaults to `Some(500_000)`. The backward strategy does not read it.
    ///
    /// A ground step is an operator with a value for each of its variables. A forward strategy
    /// lists every one that could ever apply, so a model with operators that pair many objects
    /// needs many. The limit is exact: a model with as many steps as the limit is searched, and one
    /// more fails with [`crate::planner::PlanningFailureKind::GroundStepLimitReached`] before any
    /// node is created. [`crate::planner::PlanningDiagnostics::ground_steps`] reports the count.
    #[must_use]
    pub fn max_ground_steps(&self) -> Option<u64> {
        self.max_ground_steps
    }

    /// Returns a copy of this options value with [`Self::max_ground_steps`] replaced.
    #[must_use]
    pub fn with_max_ground_steps(mut self, max_ground_steps: Option<u64>) -> Self {
        self.max_ground_steps = max_ground_steps;
        self
    }

    /// Wall-clock budget for the whole call, measured via [`Self::clock`]; `None` (the default)
    /// means unbounded. It is checked before each node is expanded and before each candidate is
    /// examined inside an expansion. A forward strategy also checks it throughout its setup.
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

    /// The observer told what a backward search does; `None` (the default) means nothing watches
    /// it. The events describe backward regression, so a call that uses a forward strategy delivers
    /// none: name [`PlanningStrategy::Backward`] to watch a search. See [`SearchObserver`] for the
    /// host contract.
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
            strategy: PlanningStrategy::Forward,
            max_iterations: Some(20_000),
            max_nodes_created: Some(200_000),
            max_ground_steps: Some(500_000),
            timeout: None,
            max_plan_length: None,
            clock: Arc::new(SystemClock),
            cancellation: CancellationToken::default(),
            observer: None,
        }
    }
}

impl fmt::Debug for PlannerOptions {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.debug_struct("PlannerOptions")
            .field("strategy", &self.strategy)
            .field("max_iterations", &self.max_iterations)
            .field("max_nodes_created", &self.max_nodes_created)
            .field("max_ground_steps", &self.max_ground_steps)
            .field("timeout", &self.timeout)
            .field("max_plan_length", &self.max_plan_length)
            .field("clock", &"<dyn Clock>")
            .field("cancellation", &self.cancellation.is_cancelled())
            .field("observer", &self.observer.is_some())
            .finish()
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::strategy::{BackwardSettings, StrategyName};

    fn assert_send_sync<T: Send + Sync>() {}

    #[test]
    fn public_types_are_send_and_sync() {
        assert_send_sync::<PlannerOptions>();
        assert_send_sync::<CancellationToken>();
        assert_send_sync::<SystemClock>();
    }

    // --- defaults ---

    #[test]
    fn default_strategy_is_forward() {
        let options = PlannerOptions::default();
        assert_eq!(options.strategy().name(), StrategyName::Forward);
    }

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
    fn with_max_ground_steps_replaces_the_default_and_none_removes_the_limit() {
        // A negative limit is unrepresentable: the type is unsigned.
        assert_eq!(PlannerOptions::default().max_ground_steps(), Some(500_000));
        let options = PlannerOptions::default().with_max_ground_steps(Some(0));
        assert_eq!(options.max_ground_steps(), Some(0));
        let options = options.with_max_ground_steps(None);
        assert_eq!(options.max_ground_steps(), None);
    }

    #[test]
    fn with_strategy_replaces_the_strategy_and_keeps_the_bounds() {
        let options = PlannerOptions::default()
            .with_max_iterations(Some(5))
            .with_strategy(PlanningStrategy::ForwardFast);
        assert_eq!(options.strategy().name(), StrategyName::ForwardFast);
        assert_eq!(options.max_iterations(), Some(5));
    }

    #[test]
    fn with_strategy_accepts_backward_settings() {
        let options = PlannerOptions::default()
            .with_strategy(BackwardSettings::default().with_max_selection_revisits(Some(0)));
        let PlanningStrategy::Backward(settings) = options.strategy() else {
            panic!("expected the backward strategy");
        };
        assert_eq!(settings.max_selection_revisits(), Some(0));
    }

    #[test]
    fn default_cancellation_is_not_cancelled() {
        assert!(!PlannerOptions::default().cancellation().is_cancelled());
    }

    #[test]
    fn default_observer_is_none() {
        assert!(PlannerOptions::default().observer().is_none());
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
                "PlannerOptions {{ strategy: Forward, max_iterations: Some(20000), \
                 max_nodes_created: Some(200000), max_ground_steps: Some(500000), \
                 timeout: None, max_plan_length: None, clock: \"<dyn Clock>\", \
                 cancellation: false, observer: {observer} }}"
            )
        };
        let options = PlannerOptions::default().with_strategy(PlanningStrategy::Forward);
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
            .with_max_ground_steps(Some(3));

        assert_eq!(options.max_iterations(), Some(1));
        assert_eq!(options.max_nodes_created(), Some(2));
        assert_eq!(options.timeout(), Some(Duration::from_secs(1)));
        assert_eq!(options.max_plan_length(), Some(1));
        assert_eq!(options.max_ground_steps(), Some(3));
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

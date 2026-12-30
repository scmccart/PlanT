//! The pluggable candidate-ordering hook for state queries.

use std::cmp::Ordering;
use std::fmt;
use std::sync::Arc;

use planter_unification::GroundFact;

/// A pluggable comparator over candidate facts, used only to control the enumeration order of a
/// [`State::matches`](crate::State::matches) bucket — never the result set, and never consulted
/// on the ground-pattern fast path.
///
/// Cheaply `Clone`-able (an `Arc` around the comparison function) and deliberately excluded from
/// [`State`](crate::State)'s equality and hash: it is query configuration, not state.
#[derive(Clone)]
pub struct CandidateOrdering(Arc<CompareFn>);

/// The comparator signature [`CandidateOrdering`] wraps; factored out to keep clippy's
/// `type_complexity` lint quiet about the raw `Arc<dyn Fn(...) -> ... + Send + Sync>` spelling.
type CompareFn = dyn Fn(&GroundFact, &GroundFact) -> Ordering + Send + Sync;

impl CandidateOrdering {
    /// Wraps `compare` as a candidate ordering.
    #[must_use]
    pub fn new(
        compare: impl Fn(&GroundFact, &GroundFact) -> Ordering + Send + Sync + 'static,
    ) -> Self {
        Self(Arc::new(compare))
    }

    /// Compares two candidates, as [`Ord::cmp`] would.
    #[must_use]
    pub fn compare(&self, a: &GroundFact, b: &GroundFact) -> Ordering {
        (self.0)(a, b)
    }
}

impl fmt::Debug for CandidateOrdering {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str("CandidateOrdering(..)")
    }
}

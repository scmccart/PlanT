//! Planning strategies: which search a planning call runs (ADR-0016).

use std::fmt;
use std::sync::Arc;

use planter_fact_store::{CandidateOrdering, State};
use planter_unification::{Fact, Substitution};

use crate::heuristics;

/// The search a planning call runs, chosen by the host for each call.
///
/// The planner never replaces the strategy, runs two for one call, or picks one by looking at the
/// model. Every strategy returns only valid plans. They differ in what else they guarantee, as long
/// as no limit, timeout or cancellation stops the call:
///
/// | Strategy | Returns the cheapest plan | Finds a plan whenever one exists | `SearchExhausted` proves there is no plan within the plan-length limit |
/// |---|---|---|---|
/// | [`Self::Forward`] | yes | yes | yes |
/// | [`Self::ForwardFast`] | no | yes | yes |
/// | [`Self::Backward`] | no | no | yes, with [`BackwardSettings::max_selection_revisits`] unbounded |
///
/// The forward strategies refuse a model that has an operator with a parameter that none of its
/// preconditions mentions
/// ([`PlanningFailureKind::StrategyCannotHandleModel`](crate::PlanningFailureKind::StrategyCannotHandleModel)).
/// The backward strategy refuses none.
///
/// Exhaustive by design: ADR-0016 makes the built-in strategies a closed set, with the same names
/// in every port.
#[derive(Clone, Debug)]
pub enum PlanningStrategy {
    /// Searches states from the start state, with an estimate that is never too high.
    ///
    /// Returns the cheapest plan, finds a plan whenever one exists, and exhausts only when there is
    /// none. "Cheapest" is as exact as adding the costs as `f64`s is.
    Forward,
    /// Searches states from the start state, with an estimate that can be too high.
    ///
    /// Often expands fewer states than [`Self::Forward`]. The plan need not be the cheapest. It
    /// finds a plan whenever one exists, and exhausts only when there is none.
    ForwardFast,
    /// Searches goal sets from the goal, regressing them through operators.
    ///
    /// The plan need not be the cheapest. The search can miss a plan by ending in
    /// [`PlanningFailureKind::UngroundPlanStep`](crate::PlanningFailureKind::UngroundPlanStep).
    /// Exhaustion proves that there is no plan only while
    /// [`BackwardSettings::max_selection_revisits`] is unbounded. It needs no setup, which can make
    /// it faster in a large store when a few steps reach the goal.
    Backward(BackwardSettings),
}

impl PlanningStrategy {
    /// [`Self::Backward`] with every setting at its default.
    #[must_use]
    pub fn backward() -> Self {
        Self::Backward(BackwardSettings::default())
    }

    /// The strategy's name, without its settings.
    #[must_use]
    pub fn name(&self) -> StrategyName {
        match self {
            Self::Forward => StrategyName::Forward,
            Self::ForwardFast => StrategyName::ForwardFast,
            Self::Backward(_) => StrategyName::Backward,
        }
    }
}

impl From<BackwardSettings> for PlanningStrategy {
    fn from(settings: BackwardSettings) -> Self {
        Self::Backward(settings)
    }
}

/// The name of a [`PlanningStrategy`]. Its text form is the name every port and every shared data
/// file uses: `forward`, `forwardFast` or `backward`.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum StrategyName {
    /// [`PlanningStrategy::Forward`].
    Forward,
    /// [`PlanningStrategy::ForwardFast`].
    ForwardFast,
    /// [`PlanningStrategy::Backward`].
    Backward,
}

impl fmt::Display for StrategyName {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(match self {
            Self::Forward => "forward",
            Self::ForwardFast => "forwardFast",
            Self::Backward => "backward",
        })
    }
}

/// A pluggable search-ordering function for [`PlanningStrategy::Backward`]: given the conditions
/// still open at a search node, the bindings accumulated so far, and the initial state the plan must
/// start from, estimates how far that node is from a solution. Higher values mean "farther"; `0.0`
/// means "looks solved".
///
/// Host contract, documented rather than policed (a misbehaving implementation degrades search
/// ordering, never soundness — the clobber check and resolve/regress legality do not depend on
/// this value): the function must be pure (same inputs, same result, no side effects) and must
/// never return a negative value. [`heuristics::unsatisfied_condition_count`] is the documented
/// default.
pub type PlanningHeuristic = Arc<dyn Fn(&[Fact], &Substitution, &State) -> f64 + Send + Sync>;

/// The settings that only [`PlanningStrategy::Backward`] reads. They live on the strategy, so a host
/// cannot set one for a call that would ignore it.
///
/// Constructed via [`BackwardSettings::default`] plus consuming `with_*` setters.
#[derive(Clone)]
#[non_exhaustive]
pub struct BackwardSettings {
    heuristic: PlanningHeuristic,
    candidate_ordering: Option<CandidateOrdering>,
    branch_over_tied_conditions: bool,
    max_selection_revisits: Option<u64>,
}

impl BackwardSettings {
    /// The search-ordering heuristic; defaults to
    /// [`heuristics::unsatisfied_condition_count`].
    #[must_use]
    pub fn heuristic(&self) -> &PlanningHeuristic {
        &self.heuristic
    }

    /// Returns a copy of these settings with [`Self::heuristic`] replaced.
    #[must_use]
    pub fn with_heuristic(mut self, heuristic: PlanningHeuristic) -> Self {
        self.heuristic = heuristic;
        self
    }

    /// Per-call candidate ordering: the order in which the planner tries the facts that match a
    /// condition. `None` (the default) falls back to the initial state's own default ordering
    /// ([`planter_fact_store::State::default_ordering`]). Facts the ordering ranks equal, and all
    /// facts when there is no ordering at all, are tried in the canonical condition order,
    /// ascending, so the result never depends on how the state was built.
    #[must_use]
    pub fn candidate_ordering(&self) -> Option<&CandidateOrdering> {
        self.candidate_ordering.as_ref()
    }

    /// Returns a copy of these settings with [`Self::candidate_ordering`] replaced.
    #[must_use]
    pub fn with_candidate_ordering(
        mut self,
        candidate_ordering: Option<CandidateOrdering>,
    ) -> Self {
        self.candidate_ordering = candidate_ordering;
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

    /// Returns a copy of these settings with [`Self::branch_over_tied_conditions`] replaced.
    #[must_use]
    pub fn with_branch_over_tied_conditions(mut self, branch_over_tied_conditions: bool) -> Self {
        self.branch_over_tied_conditions = branch_over_tied_conditions;
        self
    }

    /// How many moves on a path may be made for a condition other than the preferred one; `None`
    /// (the default) means no limit.
    ///
    /// At each node the planner prefers one open condition. The achiever of the condition it works
    /// on becomes the last step of the remaining plan, so a search that never tries another
    /// condition misses every plan that ends differently. The planner therefore searches in passes
    /// that allow 0, 1, 2 and then any number of such revisits, and that share
    /// [`PlannerOptions::max_iterations`](crate::PlannerOptions::max_iterations)
    /// (docs/designs/planner.md, "Preferred Conditions and Alternatives").
    ///
    /// With no limit,
    /// [`PlanningFailureKind::SearchExhausted`](crate::PlanningFailureKind::SearchExhausted) means
    /// that the goal has no plan within
    /// [`PlannerOptions::max_plan_length`](crate::PlannerOptions::max_plan_length). The price is that
    /// a goal with no plan takes longer to report, and can trip a bound instead. `Some(0)` runs the
    /// first pass alone, under the whole iteration cap: a faster "no" that means only that this
    /// search found no plan.
    #[must_use]
    pub fn max_selection_revisits(&self) -> Option<u64> {
        self.max_selection_revisits
    }

    /// Returns a copy of these settings with [`Self::max_selection_revisits`] replaced.
    #[must_use]
    pub fn with_max_selection_revisits(mut self, max_selection_revisits: Option<u64>) -> Self {
        self.max_selection_revisits = max_selection_revisits;
        self
    }
}

impl Default for BackwardSettings {
    fn default() -> Self {
        Self {
            heuristic: Arc::new(heuristics::unsatisfied_condition_count),
            candidate_ordering: None,
            branch_over_tied_conditions: false,
            max_selection_revisits: None,
        }
    }
}

impl fmt::Debug for BackwardSettings {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.debug_struct("BackwardSettings")
            .field("heuristic", &"<fn>")
            .field("candidate_ordering", &self.candidate_ordering.is_some())
            .field(
                "branch_over_tied_conditions",
                &self.branch_over_tied_conditions,
            )
            .field("max_selection_revisits", &self.max_selection_revisits)
            .finish()
    }
}

#[cfg(test)]
#[allow(clippy::float_cmp)] // exact heuristic-value round-tripping is the point here.
mod tests {
    use super::*;

    #[test]
    fn backward_carries_the_default_settings() {
        let PlanningStrategy::Backward(settings) = PlanningStrategy::backward() else {
            panic!("expected the backward strategy");
        };
        assert_eq!(settings.max_selection_revisits(), None);
        assert!(!settings.branch_over_tied_conditions());
        assert!(settings.candidate_ordering().is_none());
    }

    #[test]
    fn each_strategy_has_its_shared_name() {
        let names = [
            (PlanningStrategy::Forward, "forward"),
            (PlanningStrategy::ForwardFast, "forwardFast"),
            (PlanningStrategy::backward(), "backward"),
        ];
        for (strategy, name) in names {
            assert_eq!(strategy.name().to_string(), name);
        }
    }

    #[test]
    fn default_heuristic_is_unsatisfied_condition_count() {
        use planter_unification::{Constant, GroundFact, Term};

        let oak3 = || Constant::str("oak3").unwrap();
        let state = State::from_facts([GroundFact::new("mature", [oak3()]).unwrap()]);
        let open = [Fact::new("mature", [Term::Constant(oak3())]).unwrap()];

        let value = (BackwardSettings::default().heuristic())(&open, &Substitution::EMPTY, &state);

        assert_eq!(value, 0.0);
    }

    #[test]
    fn setters_replace_one_setting_each() {
        // A negative revisit limit is unrepresentable: the type is unsigned.
        let settings = BackwardSettings::default()
            .with_max_selection_revisits(Some(3))
            .with_branch_over_tied_conditions(true)
            .with_candidate_ordering(Some(CandidateOrdering::new(|_, _| {
                std::cmp::Ordering::Equal
            })))
            .with_heuristic(Arc::new(|_, _, _| 7.0));
        assert_eq!(settings.max_selection_revisits(), Some(3));
        assert!(settings.branch_over_tied_conditions());
        assert!(settings.candidate_ordering().is_some());
        assert_eq!(
            (settings.heuristic())(&[], &Substitution::EMPTY, &State::empty()),
            7.0
        );
        let settings = settings.with_max_selection_revisits(None);
        assert_eq!(settings.max_selection_revisits(), None);
    }

    #[test]
    fn debug_output_shows_the_settings() {
        assert_eq!(
            format!("{:?}", PlanningStrategy::backward()),
            "Backward(BackwardSettings { heuristic: \"<fn>\", candidate_ordering: false, \
             branch_over_tied_conditions: false, max_selection_revisits: None })"
        );
    }
}

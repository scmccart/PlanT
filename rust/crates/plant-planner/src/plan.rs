//! Plan values: [`PlanStep`], [`Plan`], and the simulate/validate operations built on them.
//!
//! A `Plan` is returned data, not a live process: it is simulated against a candidate initial
//! state ([`Plan::simulate`]) or validated against a possibly-drifted current state
//! ([`Plan::validate`]) by folding [`plant_fact_store::State::apply`] over its steps — the same
//! `result = (state − deletes) ∪ adds` fold the planner design specifies for search itself, now
//! available as a first-class, side-effect-free plan-value operation. Neither operation ever
//! mutates its input state or the plan; both are read-only over immutable values.

use std::fmt;
use std::sync::Arc;

use plant_fact_store::State;
use plant_unification::{Constant, Fact, GroundFact, Substitution, Symbol, TermError};

use crate::cost::Cost;
use crate::goal::Goal;

/// One ground operator instance in a returned plan: a schema name, its constant arguments in
/// schema parameter order, the ground preconditions/add/delete lists under the plan's final
/// substitution, and the cost actually incurred by applying it.
///
/// Construction ([`PlanStep::new`]) validates only local *shape* — a non-empty name — mirroring
/// [`crate::schema::OperatorSchema`]; the planner (later tasks' search) is the only producer and
/// is responsible for the semantic guarantee that every list here is ground.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct PlanStep {
    schema_name: Symbol,
    arguments: Arc<[Constant]>,
    preconditions: Arc<[GroundFact]>,
    add_list: Arc<[GroundFact]>,
    delete_list: Arc<[GroundFact]>,
    cost: Cost,
}

impl PlanStep {
    /// Constructs a plan step, validating only local shape — see the type documentation for the
    /// groundness guarantee this relies on its producer to uphold.
    ///
    /// # Errors
    ///
    /// Returns [`TermError::EmptySymbol`] if `schema_name` is empty or whitespace-only.
    pub fn new(
        schema_name: &str,
        arguments: impl IntoIterator<Item = Constant>,
        preconditions: impl IntoIterator<Item = GroundFact>,
        add_list: impl IntoIterator<Item = GroundFact>,
        delete_list: impl IntoIterator<Item = GroundFact>,
        cost: Cost,
    ) -> Result<Self, TermError> {
        let schema_name = Symbol::new(schema_name)?;
        Ok(Self {
            schema_name,
            arguments: arguments.into_iter().collect(),
            preconditions: preconditions.into_iter().collect(),
            add_list: add_list.into_iter().collect(),
            delete_list: delete_list.into_iter().collect(),
            cost,
        })
    }

    /// The originating schema's name.
    #[must_use]
    pub fn schema_name(&self) -> &str {
        &self.schema_name
    }

    /// The ground arguments, in schema parameter order.
    #[must_use]
    pub fn arguments(&self) -> &[Constant] {
        &self.arguments
    }

    /// The ground preconditions under the plan's final substitution.
    #[must_use]
    pub fn preconditions(&self) -> &[GroundFact] {
        &self.preconditions
    }

    /// The ground add list under the plan's final substitution.
    #[must_use]
    pub fn add_list(&self) -> &[GroundFact] {
        &self.add_list
    }

    /// The ground delete list under the plan's final substitution.
    #[must_use]
    pub fn delete_list(&self) -> &[GroundFact] {
        &self.delete_list
    }

    /// The cost actually incurred by applying this step.
    #[must_use]
    pub fn cost(&self) -> Cost {
        self.cost
    }

    // Shared by `Plan::simulate`/`Plan::validate`: checks this step's preconditions against
    // `state` as ground membership (no unification — a plan's steps are ground by the planner's
    // invariant) and, if satisfied, applies its effects. Returns the missing preconditions
    // (empty iff the step applied) rather than a bool, so both callers can report them directly.
    fn try_apply(&self, state: &State) -> Result<State, Vec<GroundFact>> {
        let missing: Vec<GroundFact> = self
            .preconditions
            .iter()
            .filter(|fact| !state.contains(fact))
            .cloned()
            .collect();

        if !missing.is_empty() {
            return Err(missing);
        }

        Ok(state.apply(
            self.delete_list.iter().cloned(),
            self.add_list.iter().cloned(),
        ))
    }
}

impl fmt::Display for PlanStep {
    /// Renders reference notation: `ChopLog(oak3)`, or just the schema name when zero-arity.
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        if self.arguments.is_empty() {
            write!(f, "{}", self.schema_name)
        } else {
            write!(f, "{}(", self.schema_name)?;
            for (index, argument) in self.arguments.iter().enumerate() {
                if index > 0 {
                    write!(f, ", ")?;
                }
                write!(f, "{argument}")?;
            }
            write!(f, ")")
        }
    }
}

/// A returned plan: ground [`PlanStep`]s in execution order, the [`Goal`] they achieve, and the
/// total cost of applying them. An empty plan ([`Plan::is_empty`]) is a legal result — the goal
/// already held in the initial state, so no step was needed.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Plan {
    steps: Arc<[PlanStep]>,
    goal: Goal,
    total_cost: Cost,
}

impl Plan {
    /// Constructs a plan from its steps, the goal they achieve, and their total cost.
    #[must_use]
    pub fn new(steps: impl IntoIterator<Item = PlanStep>, goal: Goal, total_cost: Cost) -> Self {
        Self {
            steps: steps.into_iter().collect(),
            goal,
            total_cost,
        }
    }

    /// The plan's steps, in execution order.
    #[must_use]
    pub fn steps(&self) -> &[PlanStep] {
        &self.steps
    }

    /// The goal this plan achieves.
    #[must_use]
    pub fn goal(&self) -> &Goal {
        &self.goal
    }

    /// The total cost of applying every step.
    #[must_use]
    pub fn total_cost(&self) -> Cost {
        self.total_cost
    }

    /// True when the goal was already satisfied and no step was needed.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.steps.is_empty()
    }

    /// Applies this plan's steps to `initial` in order, folding
    /// `state = state.apply(step.delete_list, step.add_list)` after checking each step's
    /// preconditions hold as ground membership in the current state (no unification needed at
    /// simulate time — a plan's steps are ground by the planner's invariant). Returns every state
    /// passed through, starting state first (see [`SimulationTrace`]), or a [`SimulationFailure`]
    /// naming the first step whose preconditions did not hold, the missing facts, and the states
    /// reached before it. Never mutates `initial` or this plan — everything involved is
    /// immutable.
    ///
    /// # Errors
    ///
    /// Returns [`SimulationFailure`] at the first step whose ground preconditions do not all hold
    /// in the state reached so far.
    #[allow(clippy::result_large_err)] // SimulationFailure's shape (a PlanStep plus two state
    // vectors) is the design-mandated diagnostic payload; boxing would only relocate, not
    // reduce, the cost of an operation the design already documents as allocation-bearing.
    pub fn simulate(&self, initial: &State) -> Result<SimulationTrace, SimulationFailure> {
        let mut states = Vec::with_capacity(self.steps.len() + 1);
        states.push(initial.clone());
        let mut state = initial.clone();

        for (index, step) in self.steps.iter().enumerate() {
            match step.try_apply(&state) {
                Ok(next) => {
                    state = next;
                    states.push(state.clone());
                }
                Err(missing) => {
                    return Err(SimulationFailure {
                        failed_step_index: index,
                        failed_step: step.clone(),
                        missing_preconditions: missing,
                        states_before_failure: states,
                    });
                }
            }
        }

        Ok(SimulationTrace { states })
    }

    /// Checks this plan against `current` — a current, possibly-drifted state, as opposed to
    /// [`Self::simulate`]'s "does this plan work at all" question — without materializing a
    /// trace. Walks the steps exactly like [`Self::simulate`]; if every step's preconditions hold
    /// in turn, additionally checks [`Self::goal`] against the final state — a goal condition the
    /// planner resolved directly against the original initial state (never re-established by any
    /// step) can drift false even though every step still executes cleanly, and executability
    /// alone would miss that. Returns a [`PlanValidity`] either way: "invalid" is a successful
    /// answer, not an error. Never mutates `current` or this plan.
    #[must_use]
    pub fn validate(&self, current: &State) -> PlanValidity {
        let mut state = current.clone();

        for (index, step) in self.steps.iter().enumerate() {
            match step.try_apply(&state) {
                Ok(next) => state = next,
                Err(missing) => {
                    return PlanValidity::PreconditionsNotMet {
                        first_failing_step: index,
                        missing,
                    };
                }
            }
        }

        if self.goal.is_satisfied_by(&state).is_some() {
            return PlanValidity::Valid;
        }

        // Report every goal condition with no match at all in the final state. If every
        // condition individually matches but the conjunction still fails — only possible when
        // conditions share a variable and no single binding satisfies all of them at once — no
        // individual condition is "the" culprit, so every goal condition is reported instead of
        // guessing which one to blame.
        let unmatched: Vec<Fact> = self
            .goal
            .conditions()
            .iter()
            .filter(|condition| {
                state
                    .matches(condition, &Substitution::EMPTY, None)
                    .next()
                    .is_none()
            })
            .cloned()
            .collect();

        let missing = if unmatched.is_empty() {
            self.goal.conditions().to_vec()
        } else {
            unmatched
        };

        PlanValidity::GoalNotSatisfied { missing }
    }
}

impl fmt::Display for Plan {
    /// Renders reference notation: steps joined with `" → "` (each via [`PlanStep`]'s own
    /// `Display`, e.g. `"GetAxe → ChopLog(oak3) → MakeFirewood(oak3)"`), or
    /// `"∅ (goal already satisfied)"` for an empty plan. Logging/debugging output only —
    /// deliberately not a stable machine format; nothing parses this back.
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        if self.is_empty() {
            write!(f, "∅ (goal already satisfied)")
        } else {
            for (index, step) in self.steps.iter().enumerate() {
                if index > 0 {
                    write!(f, " → ")?;
                }
                write!(f, "{step}")?;
            }
            Ok(())
        }
    }
}

/// The successful result of [`Plan::simulate`]: every state passed through, starting state
/// first — `states().len() == steps.len() + 1`. Never empty: [`Plan::simulate`] is the only
/// producer, and it always seeds the vector with the initial state before folding any step.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SimulationTrace {
    states: Vec<State>,
}

impl SimulationTrace {
    /// Every state passed through, starting state first.
    #[must_use]
    pub fn states(&self) -> &[State] {
        &self.states
    }

    /// The last state reached — the state after every step applied.
    ///
    /// # Panics
    ///
    /// Never: a `SimulationTrace` is never empty (see the type documentation).
    #[must_use]
    pub fn final_state(&self) -> &State {
        self.states.last().expect("SimulationTrace is never empty")
    }
}

/// The failure result of [`Plan::simulate`]: the first step whose preconditions did not hold, the
/// missing facts, and the states reached before it. `states_before_failure` is never empty — it
/// always contains at least the starting state.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SimulationFailure {
    failed_step_index: usize,
    failed_step: PlanStep,
    missing_preconditions: Vec<GroundFact>,
    states_before_failure: Vec<State>,
}

impl SimulationFailure {
    /// The index, within [`Plan::steps`], of the first step whose preconditions did not hold.
    #[must_use]
    pub fn failed_step_index(&self) -> usize {
        self.failed_step_index
    }

    /// The step that failed.
    #[must_use]
    pub fn failed_step(&self) -> &PlanStep {
        &self.failed_step
    }

    /// The ground preconditions of [`Self::failed_step`] that were not present in the state
    /// reached just before it. Never empty.
    #[must_use]
    pub fn missing_preconditions(&self) -> &[GroundFact] {
        &self.missing_preconditions
    }

    /// The states reached before the failing step, starting state first. Never empty.
    #[must_use]
    pub fn states_before_failure(&self) -> &[State] {
        &self.states_before_failure
    }
}

/// The answer [`Plan::validate`] gives against a current state: valid, or invalid with the
/// first-failure detail. Deliberately a plain enum, not an error type — "invalid" is an expected,
/// successful answer to "is this plan still executable?", not a failure to compute one. The enum
/// shape itself makes an illegal combination (e.g. a goal failure carrying a step index, or an
/// invalidity naming no missing condition) unrepresentable.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum PlanValidity {
    /// The plan is still fully valid against the state it was checked against.
    Valid,
    /// A step's ground preconditions no longer all hold in the state reached so far.
    PreconditionsNotMet {
        /// The index, within [`Plan::steps`], of the first step whose preconditions failed.
        first_failing_step: usize,
        /// The missing ground preconditions of that step. Never empty.
        missing: Vec<GroundFact>,
    },
    /// Every step executed cleanly, but the plan's own [`Plan::goal`] does not hold in the final
    /// simulated state — a goal condition the planner resolved directly against the original
    /// initial state (protected, never re-established by any step) drifted false in the current
    /// state.
    GoalNotSatisfied {
        /// The goal conditions the invalidity is about: every condition with no individual match
        /// in the final state, or — when every condition individually matches but the conjunction
        /// still fails — every goal condition. Never empty.
        missing: Vec<Fact>,
    },
}

impl PlanValidity {
    /// Whether this is [`PlanValidity::Valid`].
    #[must_use]
    pub fn is_valid(&self) -> bool {
        matches!(self, Self::Valid)
    }
}

#[cfg(test)]
mod tests {
    use plant_unification::{Constant, Fact, Term, Variable};

    use super::*;
    use crate::goal::Goal;

    fn gfact(functor: &str, args: &[&str]) -> GroundFact {
        GroundFact::new(functor, args.iter().map(|a| Constant::str(a).unwrap())).unwrap()
    }

    fn pattern(functor: &str, args: Vec<Term>) -> Fact {
        Fact::new(functor, args).unwrap()
    }

    fn cost(value: f64) -> Cost {
        Cost::new(value).unwrap()
    }

    fn axe_available() -> GroundFact {
        gfact("axeAvailable", &[])
    }

    fn has_axe() -> GroundFact {
        gfact("hasAxe", &[])
    }

    fn mature(tree: &str) -> GroundFact {
        gfact("mature", &[tree])
    }

    fn log(tree: &str) -> GroundFact {
        gfact("log", &[tree])
    }

    fn felled(tree: &str) -> GroundFact {
        gfact("felled", &[tree])
    }

    fn has_firewood() -> GroundFact {
        gfact("hasFirewood", &[])
    }

    // GetAxe: pre axeAvailable; add hasAxe; del (none); cost 2.
    fn get_axe() -> PlanStep {
        PlanStep::new("GetAxe", [], [axe_available()], [has_axe()], [], cost(2.0)).unwrap()
    }

    // ChopLog(tree): pre mature(tree), hasAxe; add log(tree), felled(tree); del mature(tree);
    // cost 4.
    fn chop_log(tree: &str) -> PlanStep {
        PlanStep::new(
            "ChopLog",
            [Constant::str(tree).unwrap()],
            [mature(tree), has_axe()],
            [log(tree), felled(tree)],
            [mature(tree)],
            cost(4.0),
        )
        .unwrap()
    }

    // MakeFirewood(tree): pre log(tree); add hasFirewood; del log(tree); cost 1.
    fn make_firewood(tree: &str) -> PlanStep {
        PlanStep::new(
            "MakeFirewood",
            [Constant::str(tree).unwrap()],
            [log(tree)],
            [has_firewood()],
            [log(tree)],
            cost(1.0),
        )
        .unwrap()
    }

    fn firewood_initial_state() -> State {
        State::from_facts([mature("oak3"), mature("birch7"), axe_available()])
    }

    fn firewood_plan() -> Plan {
        Plan::new(
            [get_axe(), chop_log("oak3"), make_firewood("oak3")],
            Goal::of([pattern("hasFirewood", vec![])]),
            cost(7.0),
        )
    }

    // --- PlanStep: construction ---

    #[test]
    fn plan_step_constructor_round_trips_all_components() {
        let step = chop_log("oak3");

        assert_eq!(step.schema_name(), "ChopLog");
        assert_eq!(step.arguments(), [Constant::str("oak3").unwrap()]);
        assert_eq!(step.preconditions(), [mature("oak3"), has_axe()]);
        assert_eq!(step.add_list(), [log("oak3"), felled("oak3")]);
        assert_eq!(step.delete_list(), [mature("oak3")]);
        assert_eq!(step.cost(), cost(4.0));
    }

    #[test]
    fn plan_step_constructor_rejects_empty_or_whitespace_name() {
        assert!(PlanStep::new("", [], [], [], [], cost(1.0)).is_err());
        assert!(PlanStep::new("   ", [], [], [], [], cost(1.0)).is_err());
    }

    // --- PlanStep: equality ---

    #[test]
    fn plan_steps_built_separately_are_equal_with_same_hash() {
        use std::collections::hash_map::DefaultHasher;
        use std::hash::{Hash, Hasher};

        let a = chop_log("oak3");
        let b = chop_log("oak3");

        assert_eq!(a, b);

        let mut hasher_a = DefaultHasher::new();
        a.hash(&mut hasher_a);
        let mut hasher_b = DefaultHasher::new();
        b.hash(&mut hasher_b);
        assert_eq!(hasher_a.finish(), hasher_b.finish());
    }

    #[test]
    fn plan_steps_differing_by_arguments_are_not_equal() {
        assert_ne!(chop_log("oak3"), chop_log("birch7"));
    }

    #[test]
    fn plan_steps_differing_by_cost_are_not_equal() {
        let a = PlanStep::new("ChopLog", [], [], [], [], cost(4.0)).unwrap();
        let b = PlanStep::new("ChopLog", [], [], [], [], cost(5.0)).unwrap();
        assert_ne!(a, b);
    }

    #[test]
    fn plan_steps_differing_by_preconditions_are_not_equal() {
        let a = PlanStep::new("GetAxe", [], [axe_available()], [has_axe()], [], cost(2.0)).unwrap();
        let b = PlanStep::new(
            "GetAxe",
            [],
            [gfact("otherPrecondition", &[])],
            [has_axe()],
            [],
            cost(2.0),
        )
        .unwrap();
        assert_ne!(a, b);
    }

    // --- PlanStep: Display ---

    #[test]
    fn plan_step_display_zero_arity_renders_schema_name_only() {
        assert_eq!(get_axe().to_string(), "GetAxe");
    }

    #[test]
    fn plan_step_display_single_argument_renders_reference_notation() {
        assert_eq!(chop_log("oak3").to_string(), "ChopLog(oak3)");
    }

    #[test]
    fn plan_step_display_multi_argument_renders_reference_notation() {
        let step = PlanStep::new(
            "MoveTo",
            [
                Constant::str("agent").unwrap(),
                Constant::str("camp").unwrap(),
            ],
            [],
            [],
            [],
            cost(1.0),
        )
        .unwrap();

        assert_eq!(step.to_string(), "MoveTo(agent, camp)");
    }

    // --- Plan: construction / accessors ---

    #[test]
    fn plan_constructor_round_trips_all_components() {
        let steps = [get_axe(), chop_log("oak3")];
        let goal = Goal::of([pattern("hasFirewood", vec![])]);
        let plan = Plan::new(steps.clone(), goal.clone(), cost(6.0));

        assert_eq!(plan.steps(), steps);
        assert_eq!(plan.goal(), &goal);
        assert_eq!(plan.total_cost(), cost(6.0));
    }

    #[test]
    fn plan_with_no_steps_is_empty() {
        let plan = Plan::new([], Goal::of([pattern("hasFirewood", vec![])]), cost(0.0));
        assert!(plan.is_empty());
    }

    #[test]
    fn plan_with_steps_is_not_empty() {
        let plan = Plan::new(
            [get_axe()],
            Goal::of([pattern("hasAxe", vec![])]),
            cost(2.0),
        );
        assert!(!plan.is_empty());
    }

    // --- Plan: equality ---

    #[test]
    fn plans_built_separately_are_equal() {
        let goal = Goal::of([pattern("hasFirewood", vec![])]);
        let a = Plan::new([get_axe(), chop_log("oak3")], goal.clone(), cost(6.0));
        let b = Plan::new([get_axe(), chop_log("oak3")], goal, cost(6.0));
        assert_eq!(a, b);
    }

    #[test]
    fn plans_differing_by_steps_are_not_equal() {
        let goal = Goal::of([pattern("hasFirewood", vec![])]);
        let a = Plan::new([get_axe()], goal.clone(), cost(2.0));
        let b = Plan::new([get_axe(), chop_log("oak3")], goal, cost(6.0));
        assert_ne!(a, b);
    }

    #[test]
    fn plans_differing_by_total_cost_are_not_equal() {
        let goal = Goal::of([pattern("hasAxe", vec![])]);
        let a = Plan::new([get_axe()], goal.clone(), cost(2.0));
        let b = Plan::new([get_axe()], goal, cost(3.0));
        assert_ne!(a, b);
    }

    #[test]
    fn plans_differing_by_goal_are_not_equal() {
        let a = Plan::new(
            [get_axe()],
            Goal::of([pattern("hasAxe", vec![])]),
            cost(2.0),
        );
        let b = Plan::new(
            [get_axe()],
            Goal::of([pattern("hasFirewood", vec![])]),
            cost(2.0),
        );
        assert_ne!(a, b);
    }

    // --- Plan: Display ---

    #[test]
    fn plan_display_multi_step_renders_steps_joined_with_arrows() {
        let plan = firewood_plan();
        assert_eq!(
            plan.to_string(),
            "GetAxe → ChopLog(oak3) → MakeFirewood(oak3)"
        );
    }

    #[test]
    fn plan_display_single_zero_arity_step_renders_the_bare_schema_name() {
        let plan = Plan::new(
            [get_axe()],
            Goal::of([pattern("hasAxe", vec![])]),
            cost(2.0),
        );
        assert_eq!(plan.to_string(), "GetAxe");
    }

    #[test]
    fn plan_display_empty_plan_renders_the_already_satisfied_marker() {
        let plan = Plan::new([], Goal::of([pattern("axeAvailable", vec![])]), cost(0.0));
        assert_eq!(plan.to_string(), "∅ (goal already satisfied)");
    }

    // --- simulate: happy path ---

    #[test]
    fn simulate_firewood_happy_path_trace_matches_hand_computed_transitions_and_satisfies_goal() {
        let plan = firewood_plan();
        let initial = firewood_initial_state();

        let trace = plan.simulate(&initial).expect("simulation should succeed");

        assert_eq!(trace.states().len(), plan.steps().len() + 1);
        assert_eq!(trace.states().last(), Some(trace.final_state()));

        let mut expected = initial.clone();
        assert_eq!(trace.states()[0], expected);
        for (index, step) in plan.steps().iter().enumerate() {
            expected = expected.apply(step.delete_list().to_vec(), step.add_list().to_vec());
            assert_eq!(trace.states()[index + 1], expected);
        }

        assert!(plan.goal().is_satisfied_by(trace.final_state()).is_some());
    }

    #[test]
    fn simulate_broken_world_at_step_zero_reports_the_missing_fact_and_only_the_starting_state() {
        let plan = firewood_plan();
        let initial = firewood_initial_state();
        let broken = initial.remove(&axe_available());

        let failure = plan.simulate(&broken).expect_err("simulation should fail");

        assert_eq!(failure.failed_step_index(), 0);
        assert_eq!(failure.failed_step(), &plan.steps()[0]);
        assert_eq!(failure.missing_preconditions(), [axe_available()]);
        assert_eq!(failure.states_before_failure(), [broken]);
    }

    #[test]
    fn simulate_deeper_failure_reports_the_partial_prefix() {
        let plan = firewood_plan();
        let initial = firewood_initial_state();
        let broken = initial.remove(&mature("oak3"));

        let failure = plan.simulate(&broken).expect_err("simulation should fail");

        assert_eq!(failure.failed_step_index(), 1);
        assert_eq!(failure.failed_step(), &plan.steps()[1]);
        assert_eq!(failure.missing_preconditions(), [mature("oak3")]);

        assert_eq!(failure.states_before_failure().len(), 2);
        assert_eq!(failure.states_before_failure()[0], broken);
        assert_eq!(
            failure.states_before_failure()[1],
            broken.apply(
                plan.steps()[0].delete_list().to_vec(),
                plan.steps()[0].add_list().to_vec()
            )
        );
    }

    #[test]
    fn simulate_input_state_and_plan_are_unchanged_and_repeated_simulation_agrees() {
        let plan = firewood_plan();
        let initial = firewood_initial_state();
        let expected_initial = firewood_initial_state();

        let first = plan.simulate(&initial).expect("simulation should succeed");
        let second = plan.simulate(&initial).expect("simulation should succeed");

        assert_eq!(first, second);
        assert_eq!(initial, expected_initial);
        assert_eq!(plan.steps().len(), 3);
        assert_eq!(plan.total_cost(), cost(7.0));
    }

    #[test]
    fn simulate_empty_plan_trace_is_just_the_starting_state() {
        let goal = Goal::of([pattern("axeAvailable", vec![])]);
        let empty_plan = Plan::new([], goal, cost(0.0));
        let initial = firewood_initial_state();

        let trace = empty_plan
            .simulate(&initial)
            .expect("simulation should succeed");

        assert_eq!(trace.states().len(), 1);
        assert_eq!(trace.states()[0], initial);
        assert_eq!(trace.final_state(), &initial);
    }

    // --- validate ---

    #[test]
    fn validate_against_the_original_state_is_valid_with_no_failure_detail() {
        let plan = firewood_plan();
        let initial = firewood_initial_state();

        let validity = plan.validate(&initial);

        assert_eq!(validity, PlanValidity::Valid);
        assert!(validity.is_valid());
    }

    #[test]
    fn validate_destroyed_mid_plan_precondition_names_the_step_and_the_missing_condition() {
        let plan = firewood_plan();
        let initial = firewood_initial_state();
        let broken = initial.remove(&mature("oak3"));

        let validity = plan.validate(&broken);

        assert_eq!(
            validity,
            PlanValidity::PreconditionsNotMet {
                first_failing_step: 1,
                missing: vec![mature("oak3")],
            }
        );
    }

    #[test]
    fn validate_goal_protected_condition_drifted_all_steps_executable_reports_goal_not_satisfied() {
        // "dayIsSunny" is a bystander fact: present initially, named in the goal, but touched by
        // no step's precondition/add/delete list at all. Every step's own precondition
        // (axeAvailable, mature(oak3)+hasAxe, log(oak3)) is still present in the drifted state, so
        // all three steps still execute cleanly — only the goal-protected condition is gone from
        // the final state.
        let initial = firewood_initial_state().add(gfact("dayIsSunny", &[]));
        let goal = Goal::of([
            pattern("hasFirewood", vec![]),
            pattern("dayIsSunny", vec![]),
        ]);
        let plan = Plan::new(
            [get_axe(), chop_log("oak3"), make_firewood("oak3")],
            goal,
            cost(7.0),
        );
        let drifted = initial.remove(&gfact("dayIsSunny", &[]));

        let validity = plan.validate(&drifted);

        assert_eq!(
            validity,
            PlanValidity::GoalNotSatisfied {
                missing: vec![pattern("dayIsSunny", vec![])],
            }
        );

        // Confirm the premise directly: simulation itself must succeed (every step executable).
        assert!(plan.simulate(&drifted).is_ok());
    }

    #[test]
    fn validate_goal_with_shared_variable_across_conditions_conjunction_fails_reports_every_condition()
     {
        // mature(x) individually matches (x -> oak3) and felled(x) individually matches
        // (x -> birch7), but no single x satisfies both at once — the conjunction requires. No
        // single condition is "the" culprit here, so every goal condition is reported.
        let x = Term::Variable(Variable::new("x").unwrap());
        let state = State::from_facts([mature("oak3"), felled("birch7")]);
        let goal = Goal::of([
            pattern("mature", vec![x.clone()]),
            pattern("felled", vec![x]),
        ]);
        let plan = Plan::new([], goal.clone(), cost(0.0));

        let validity = plan.validate(&state);

        assert_eq!(
            validity,
            PlanValidity::GoalNotSatisfied {
                missing: goal.conditions().to_vec(),
            }
        );
    }

    #[test]
    fn validate_empty_plan_valid_if_and_only_if_goal_is_satisfied() {
        let goal = Goal::of([pattern("axeAvailable", vec![])]);
        let empty_plan = Plan::new([], goal, cost(0.0));
        let initial = firewood_initial_state();

        let when_satisfied = empty_plan.validate(&initial);
        assert_eq!(when_satisfied, PlanValidity::Valid);

        let without_axe = initial.remove(&axe_available());
        let when_not_satisfied = empty_plan.validate(&without_axe);
        assert_eq!(
            when_not_satisfied,
            PlanValidity::GoalNotSatisfied {
                missing: vec![pattern("axeAvailable", vec![])],
            }
        );
    }

    // --- purity: simulate/validate never mutate inputs ---

    #[test]
    fn validate_repeated_calls_yield_equal_results_and_inputs_are_unchanged() {
        let plan = firewood_plan();
        let initial = firewood_initial_state();
        let expected_initial = firewood_initial_state();

        let first = plan.validate(&initial);
        let second = plan.validate(&initial);

        assert_eq!(first, second);
        assert_eq!(initial, expected_initial);
        assert_eq!(plan.steps().len(), 3);
        assert_eq!(plan.total_cost(), cost(7.0));
    }

    #[test]
    fn agreement_property_holds_on_the_invalid_failure_side_not_just_the_happy_path() {
        let plan = firewood_plan();
        let initial = firewood_initial_state();
        let broken = initial.remove(&mature("oak3"));

        let validity = plan.validate(&broken);
        let simulation = plan.simulate(&broken);

        assert!(!validity.is_valid());
        assert!(simulation.is_err());
    }
}

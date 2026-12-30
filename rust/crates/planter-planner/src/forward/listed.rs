//! The model of a planning call whose steps setup has listed: one in which no operator adds a sum.

use planter_unification::Constant;

use super::Model;
use super::estimate::{Estimate, Estimator};
use super::setup::{Guard, Problem, Step};
use crate::planner::PlanningFailureKind;

pub(super) struct Listed<'a> {
    problem: &'a Problem,
    estimator: Estimator<'a>,
    // The facts of the state being looked at.
    holds: Vec<bool>,
}

impl<'a> Listed<'a> {
    pub(super) fn new(problem: &'a Problem, estimate: Estimate) -> Self {
        Self {
            problem,
            estimator: Estimator::new(problem, estimate),
            holds: vec![false; problem.fact_count],
        }
    }

    fn mark(&mut self, state: &[u32], value: bool) {
        for &fact in state {
            self.holds[fact as usize] = value;
        }
    }
}

impl Model for Listed<'_> {
    fn start(&self) -> Vec<u32> {
        self.problem.start.clone()
    }

    fn estimate(
        &mut self,
        state: &[u32],
        _guard: Guard,
    ) -> Result<Option<f64>, PlanningFailureKind> {
        Ok(self.estimator.of(state))
    }

    fn open(&mut self, _state: &[u32], _guard: Guard) -> Result<(), PlanningFailureKind> {
        Ok(())
    }

    fn applicable(&mut self, state: &[u32]) -> Vec<usize> {
        self.mark(state, true);
        let holds = &self.holds;
        let steps = self
            .problem
            .steps
            .iter()
            .enumerate()
            .filter(|(_, step)| step.needs.iter().all(|&fact| holds[fact as usize]))
            .map(|(position, _)| position)
            .collect();
        self.mark(state, false);
        steps
    }

    fn step(&self, position: usize) -> &Step {
        &self.problem.steps[position]
    }

    fn first_in_situation(&self, state: &[u32]) -> Vec<bool> {
        self.problem.alike.first_in_situation(state)
    }

    fn missing_conditions(&self, state: &[u32]) -> Vec<usize> {
        let mut met: Vec<bool> = self.problem.conditions.iter().map(|c| c.always).collect();
        for &fact in state {
            for &condition in self.problem.conditions_of.of(fact) {
                met[condition as usize] = true;
            }
        }
        (0..met.len()).filter(|&c| !met[c]).collect()
    }

    fn is_goal(&mut self, state: &[u32], guard: Guard) -> Result<bool, PlanningFailureKind> {
        self.mark(state, true);
        let Problem {
            goal,
            constants,
            conditions,
            ..
        } = self.problem;
        let satisfied = goal.is_satisfied(constants, conditions, &self.holds, guard);
        self.mark(state, false);
        satisfied
    }

    fn ground_steps(&self) -> u64 {
        self.problem.ground_steps
    }

    fn constants(&self) -> &[Constant] {
        &self.problem.constants
    }
}

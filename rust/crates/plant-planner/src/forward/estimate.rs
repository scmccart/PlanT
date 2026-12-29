//! The two estimates of forward progression (design "Forward Progression", "The estimates"): how
//! much is still to be paid from a state, with deletes ignored.

use std::cmp::{Ordering, Reverse};
use std::collections::BinaryHeap;

use super::setup::{Problem, Step};
use super::{add_capped, index};

/// How several facts together are priced.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum Estimate {
    /// By their dearest member. Never more than the true cost.
    Max,
    /// By the sum of their members. Can be too high.
    Sum,
}

impl Estimate {
    /// The price of several facts together, given in declared order.
    pub(super) fn together(self, prices: impl Iterator<Item = f64>) -> f64 {
        match self {
            Self::Max => prices.fold(0.0, f64::max),
            Self::Sum => prices.fold(0.0, add_capped),
        }
    }
}

/// Works out estimates. Its lists are kept from state to state only to save allocating them.
pub(super) struct Estimator<'a> {
    problem: &'a Problem,
    estimate: Estimate,
    // The least price found so far for each fact, or infinity. A price itself is always finite.
    prices: Vec<f64>,
    // How many preconditions of each step have no settled price yet.
    missing: Vec<u32>,
    missing_at_first: Vec<u32>,
    // The steps with no changeable precondition.
    free: Vec<u32>,
    queue: BinaryHeap<Reverse<Priced>>,
}

#[derive(PartialEq)]
struct Priced {
    price: f64,
    fact: u32,
}

impl Eq for Priced {}

impl PartialOrd for Priced {
    fn partial_cmp(&self, other: &Self) -> Option<Ordering> {
        Some(self.cmp(other))
    }
}

impl Ord for Priced {
    fn cmp(&self, other: &Self) -> Ordering {
        self.price
            .total_cmp(&other.price)
            .then(self.fact.cmp(&other.fact))
    }
}

impl<'a> Estimator<'a> {
    pub(super) fn new(problem: &'a Problem, estimate: Estimate) -> Self {
        let missing_at_first: Vec<u32> = problem
            .steps
            .iter()
            .map(|step| index(step.needs.len()))
            .collect();
        Self {
            problem,
            estimate,
            prices: vec![f64::INFINITY; problem.fact_count],
            missing: missing_at_first.clone(),
            free: (0..problem.steps.len())
                .filter(|&step| missing_at_first[step] == 0)
                .map(index)
                .collect(),
            missing_at_first,
            queue: BinaryHeap::new(),
        }
    }

    /// The estimate for a state, or `None` when the goal cannot be reached from it.
    ///
    /// Facts are settled cheapest first. A step costs at least as much as each fact it needs, so a
    /// fact's price is final when it leaves the queue, and it is the price of a finite chain of
    /// steps from the state. The work stops when every goal condition has its price.
    pub(super) fn of(&mut self, state: &[u32]) -> Option<f64> {
        let problem = self.problem;
        self.prices.fill(f64::INFINITY);
        self.missing.copy_from_slice(&self.missing_at_first);
        self.queue.clear();

        let mut goal: Vec<Option<f64>> = problem
            .conditions
            .iter()
            .map(|condition| condition.always.then_some(0.0))
            .collect();
        let mut unpriced = goal.iter().filter(|price| price.is_none()).count();

        for &fact in state {
            self.offer(fact, 0.0);
        }
        for step in 0..self.free.len() {
            self.apply(&problem.steps[self.free[step] as usize]);
        }
        while unpriced > 0 {
            let Reverse(Priced { price, fact }) = self.queue.pop()?;
            if price > self.prices[fact as usize] {
                continue; // a cheaper offer has already been settled
            }
            for &condition in problem.conditions_of.of(fact) {
                let known = &mut goal[condition as usize];
                if known.is_none() {
                    *known = Some(price);
                    unpriced -= 1;
                }
            }
            for &step in problem.needed_by.of(fact) {
                let missing = &mut self.missing[step as usize];
                *missing -= 1;
                if *missing == 0 {
                    self.apply(&problem.steps[step as usize]);
                }
            }
        }
        Some(self.estimate.together(goal.into_iter().flatten()))
    }

    // Offers the effects of a step whose preconditions all have their prices.
    fn apply(&mut self, step: &Step) {
        let needs = step.needs.iter().map(|&fact| self.prices[fact as usize]);
        let price = add_capped(self.estimate.together(needs), step.cost);
        for &fact in &step.adds {
            self.offer(fact, price);
        }
    }

    fn offer(&mut self, fact: u32, price: f64) {
        if price < self.prices[fact as usize] {
            self.prices[fact as usize] = price;
            self.queue.push(Reverse(Priced { price, fact }));
        }
    }
}

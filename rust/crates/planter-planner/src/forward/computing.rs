//! The model of a planning call in which some operator adds a sum (design "Models That Compute").
//! The facts it can reach may have no end, so nothing is listed first. Steps are made as facts
//! become known, and the estimate prices facts in order and can stop early.
//!
//! Which facts become known is part of the contract that the ports share, because it decides how
//! many steps are made.

use std::cmp::{Ordering, Reverse};
use std::collections::BinaryHeap;
use std::rc::Rc;

use planter_fact_store::State;
use planter_unification::{Constant, Fact};

use super::alike::Alike;
use super::estimate::Estimate;
use super::setup::{
    Condition, ConditionMatch, Facts, Found, GoalTest, Guard, Join, Operator, Step,
    compares_or_computes, instantiate, price, users,
};
use super::{Model, Tuning, add_capped, index};
use crate::goal::Goal;
use crate::planner::{PlanningFailureKind, compare_conditions, compare_constants};
use crate::schema::{ActionCost, OperatorSchema};

/// How many facts beyond the state's own an estimate prices before it stops. A constant that the
/// ports share, because it decides node counts.
pub(super) const CUT_OFF: usize = 1_000;

// What is kept for each fact met, known or not.
struct Entry {
    known: bool,
    // Whether the state being looked at holds it.
    holds: bool,
    // The goal conditions it meets, each on its own.
    meets: Vec<usize>,
    // The steps that need it.
    needed_by: Vec<u32>,
    // Its price or the lowest offer for one, in the estimate numbered `offered`. The price is
    // settled in the estimate numbered `settled`.
    price: f64,
    offered: u64,
    settled: u64,
    // For the canonical condition order, which breaks ties between offers.
    spelled: Rc<Fact>,
}

// How many preconditions of a step have no price yet, in the estimate numbered `estimate`.
#[derive(Clone, Copy, Default)]
struct Missing {
    estimate: u64,
    count: usize,
}

struct Offer {
    price: f64,
    fact: u32,
    spelled: Rc<Fact>,
}

impl PartialEq for Offer {
    fn eq(&self, other: &Self) -> bool {
        self.cmp(other) == Ordering::Equal
    }
}

impl Eq for Offer {}

impl PartialOrd for Offer {
    fn partial_cmp(&self, other: &Self) -> Option<Ordering> {
        Some(self.cmp(other))
    }
}

impl Ord for Offer {
    fn cmp(&self, other: &Self) -> Ordering {
        self.price
            .total_cmp(&other.price)
            .then_with(|| compare_conditions(&self.spelled, &other.spelled))
    }
}

pub(super) struct Computing<'a> {
    schemas: &'a [OperatorSchema],
    initial_state: &'a State,
    estimate: Estimate,
    cut_off: usize,
    facts: Facts,
    operators: Vec<Operator>,
    goal: GoalTest,
    alike: Alike,
    // The useful operators without a precondition.
    free_operators: Vec<usize>,
    // The preconditions of useful operators that each functor's facts can match.
    users: Vec<Vec<(usize, usize)>>,
    // Whether a useful operator adds or deletes facts of each functor.
    changeable: Vec<bool>,
    // The start facts, split by that.
    start: Vec<u32>,
    fixed: Vec<u32>,
    // The price of each goal condition when only the fixed facts have one.
    goal_at_first: Vec<Option<f64>>,
    // Whether the fixed facts are known and the steps without preconditions made.
    begun: bool,
    entries: Vec<Entry>,
    // Every step made, as the joins found it and as the search uses it.
    found: Found,
    steps: Vec<Step>,
    missing: Vec<Missing>,
    // The steps with no changeable precondition.
    free: Vec<u32>,
    // The number of the last estimate.
    estimates: u64,
    offers: BinaryHeap<Reverse<Offer>>,
}

impl<'a> Computing<'a> {
    pub(super) fn new(
        initial_state: &'a State,
        schemas: &'a [OperatorSchema],
        goal: &Goal,
        guard: Guard,
        estimate: Estimate,
        tuning: Tuning,
    ) -> Result<Self, PlanningFailureKind> {
        let numeric = compares_or_computes(schemas, goal);
        let mut facts = Facts::starting_with(initial_state);
        let operators: Vec<Operator> = schemas.iter().map(|s| facts.operator(s)).collect();
        let goal = GoalTest::new(&mut facts, goal);

        let useful = useful(&operators, &goal, facts.functor_count());
        let mut changeable = vec![false; facts.functor_count()];
        for (operator, _) in operators.iter().zip(&useful).filter(|&(_, &useful)| useful) {
            let adds = operator.adds.iter().map(|add| add.functor);
            for functor in adds.chain(operator.deletes.iter().map(|delete| delete.functor)) {
                changeable[functor as usize] = true;
            }
        }
        let (start, fixed) = (0..index(facts.start_count))
            .partition(|&fact| changeable[facts.functor_of(fact as usize) as usize]);

        // A cost function is given constants that are not known yet, so it rules out every group.
        let prices_an_object = schemas.iter().zip(&useful).any(|(schema, &useful)| {
            let computed = matches!(schema.cost(), ActionCost::Computed(_));
            useful && computed && !schema.parameters().is_empty()
        });
        let alike = if tuning.detect_alike && !prices_an_object {
            let priced = std::iter::empty();
            Alike::detect(&facts, &operators, &goal.patterns, priced, numeric, guard)?
        } else {
            Alike::none()
        };

        let mut model = Self {
            schemas,
            initial_state,
            estimate,
            cut_off: tuning.cut_off,
            goal_at_first: vec![None; goal.patterns.len()],
            free_operators: (0..operators.len())
                .filter(|&id| useful[id] && operators[id].needs.is_empty())
                .collect(),
            users: users(&facts, &operators, |id| useful[id]),
            facts,
            operators,
            goal,
            alike,
            changeable,
            start,
            fixed,
            begun: false,
            entries: Vec::new(),
            found: Found::default(),
            steps: Vec::new(),
            missing: Vec::new(),
            free: Vec::new(),
            estimates: 0,
            offers: BinaryHeap::new(),
        };
        model.enter_new_facts();
        let mut goal = std::mem::take(&mut model.goal_at_first);
        for &fact in &model.fixed {
            model.meet(fact, 0.0, &mut goal);
        }
        model.goal_at_first = goal;
        Ok(model)
    }

    // Makes an entry for each fact that has none yet.
    fn enter_new_facts(&mut self) {
        for fact in index(self.entries.len())..index(self.facts.len()) {
            let functor = self.facts.functor_of(fact as usize);
            self.alike.list(functor, self.facts.args_of(fact as usize));
            let conditions = 0..self.goal.patterns.len();
            self.entries.push(Entry {
                known: false,
                holds: false,
                meets: conditions
                    .filter(|&condition| self.goal.is_met_by(condition, fact, &self.facts))
                    .collect(),
                needed_by: Vec::new(),
                price: 0.0,
                offered: 0,
                settled: 0,
                spelled: Rc::new(self.facts.spelled(fact)),
            });
        }
    }

    // Makes the fact known, and every step whose preconditions are all known with it.
    fn learn(&mut self, fact: u32, guard: Guard) -> Result<(), PlanningFailureKind> {
        if std::mem::replace(&mut self.entries[fact as usize].known, true) {
            return Ok(());
        }
        self.facts.publish(fact);
        for &(id, position) in &self.users[self.facts.functor_of(fact as usize) as usize] {
            let found = &mut self.found;
            Join::new(&self.facts, &self.operators, id, guard, found).run(fact, position)?;
        }
        self.make_steps(guard)
    }

    // Completes the steps that joins have found since the last call.
    fn make_steps(&mut self, guard: Guard) -> Result<(), PlanningFailureKind> {
        for id in self.steps.len()..self.found.len() {
            let schema = self.found.operator[id] as usize;
            let operator = &self.operators[schema];
            let values = self.found.values(id, &self.operators);
            let cost = price(
                &self.schemas[schema],
                operator,
                values,
                &self.facts,
                self.initial_state,
                guard,
            )?;

            let mut needs: Vec<u32> = Vec::new();
            for &fact in self.found.needs(id, &self.operators) {
                let functor = self.facts.functor_of(fact as usize);
                if self.changeable[functor as usize] && !needs.contains(&fact) {
                    needs.push(fact);
                }
            }
            let mut adds: Vec<u32> = Vec::new();
            for add in &operator.adds {
                adds.push(self.facts.add_effect(add, operator, values));
            }
            adds.sort_unstable();
            adds.dedup();
            // Also one that no step has added yet: a later one may.
            let mut deletes: Vec<u32> = Vec::new();
            for delete in &operator.deletes {
                let args = instantiate(delete, values);
                deletes.push(self.facts.add(delete.functor, args));
            }
            deletes.sort_unstable();
            deletes.dedup();
            deletes.retain(|fact| adds.binary_search(fact).is_err());

            let step = Step {
                schema,
                values: values.into(),
                cost,
                needs: needs.into(),
                adds: adds.into(),
                deletes: deletes.into(),
                member: self.alike.member_of(values),
            };
            self.enter_new_facts();
            for &fact in &step.needs {
                self.entries[fact as usize].needed_by.push(index(id));
            }
            if step.needs.is_empty() {
                self.free.push(index(id));
            }
            self.steps.push(step);
            self.missing.push(Missing::default());
        }
        Ok(())
    }

    fn settle(&mut self, fact: u32, price: f64) {
        let entry = &mut self.entries[fact as usize];
        entry.price = price;
        entry.settled = self.estimates;
    }

    fn is_settled(&self, fact: u32) -> bool {
        self.entries[fact as usize].settled == self.estimates
    }

    // Offers the effects of a step whose preconditions all have their prices.
    fn apply(&mut self, id: u32) {
        let step = &self.steps[id as usize];
        let needs = step.needs.iter();
        let needs = needs.map(|&fact| self.entries[fact as usize].price);
        let price = add_capped(self.estimate.together(needs), step.cost);
        for &fact in &step.adds {
            let entry = &mut self.entries[fact as usize];
            let is_better = entry.offered != self.estimates || price < entry.price;
            if entry.settled != self.estimates && is_better {
                entry.price = price;
                entry.offered = self.estimates;
                self.offers.push(Reverse(Offer {
                    price,
                    fact,
                    spelled: Rc::clone(&entry.spelled),
                }));
            }
        }
    }

    // Applies each step made before `end` for which this fact was the last without a price.
    fn count_down(&mut self, fact: u32, end: usize) {
        for position in 0..self.entries[fact as usize].needed_by.len() {
            let id = self.entries[fact as usize].needed_by[position];
            if id as usize >= end {
                break; // the list is ascending
            }
            let missing = &mut self.missing[id as usize];
            if missing.estimate != self.estimates {
                *missing = Missing {
                    estimate: self.estimates,
                    count: self.steps[id as usize].needs.len(),
                };
            }
            missing.count -= 1;
            if missing.count == 0 {
                self.apply(id);
            }
        }
    }

    // The unpriced fact with the lowest offer.
    fn next_offer(&mut self) -> Option<(u32, f64)> {
        while let Some(Reverse(Offer { price, fact, .. })) = self.offers.pop() {
            if !self.is_settled(fact) {
                return Some((fact, price));
            }
        }
        None
    }

    fn meet(&self, fact: u32, price: f64, goal: &mut [Option<f64>]) {
        for &condition in &self.entries[fact as usize].meets {
            goal[condition].get_or_insert(price);
        }
    }
}

// The operators that add a predicate which the goal or a useful operator reads.
fn useful(operators: &[Operator], goal: &GoalTest, functor_count: usize) -> Vec<bool> {
    let mut wanted = vec![false; functor_count];
    for pattern in &goal.patterns {
        wanted[pattern.functor as usize] = true;
    }
    let mut useful = vec![false; operators.len()];
    loop {
        let mut changed = false;
        for (operator, useful) in operators.iter().zip(&mut useful) {
            let adds = &operator.adds;
            if !*useful && adds.iter().any(|add| wanted[add.functor as usize]) {
                *useful = true;
                changed = true;
                for need in &operator.needs {
                    wanted[need.functor as usize] = true;
                }
            }
        }
        if !changed {
            return useful;
        }
    }
}

impl Model for Computing<'_> {
    fn start(&self) -> Vec<u32> {
        self.start.clone()
    }

    fn estimate(
        &mut self,
        state: &[u32],
        guard: Guard,
    ) -> Result<Option<f64>, PlanningFailureKind> {
        self.estimates += 1;
        self.offers.clear();
        let mut goal = self.goal_at_first.clone();
        for &fact in state {
            self.settle(fact, 0.0);
            self.meet(fact, 0.0, &mut goal);
        }
        if goal.iter().all(Option::is_some) {
            return Ok(Some(0.0));
        }

        self.open(state, guard)?;
        for position in 0..self.free.len() {
            self.apply(self.free[position]);
        }
        for &fact in state {
            self.count_down(fact, self.steps.len());
        }

        let mut priced = 0;
        loop {
            let Some((fact, price)) = self.next_offer() else {
                return Ok(None);
            };
            if priced == self.cut_off {
                return Ok(Some(match self.estimate {
                    // Prices never fall, so no price found is above this one.
                    Estimate::Max => price,
                    Estimate::Sum => self
                        .estimate
                        .together(goal.into_iter().map(|known| known.unwrap_or(price))),
                }));
            }
            priced += 1;
            self.settle(fact, price);
            self.meet(fact, price, &mut goal);
            if goal.iter().all(Option::is_some) {
                return Ok(Some(self.estimate.together(goal.into_iter().flatten())));
            }

            let made_before = self.steps.len();
            self.learn(fact, guard)?;
            self.count_down(fact, made_before);
            // A new step's other preconditions were known, but may have no price in this estimate.
            for id in made_before..self.steps.len() {
                let needs = self.steps[id].needs.iter();
                let count = needs.filter(|&&need| !self.is_settled(need)).count();
                self.missing[id] = Missing {
                    estimate: self.estimates,
                    count,
                };
                if count == 0 {
                    self.apply(index(id));
                }
            }
        }
    }

    fn open(&mut self, state: &[u32], guard: Guard) -> Result<(), PlanningFailureKind> {
        if !std::mem::replace(&mut self.begun, true) {
            for &id in &self.free_operators {
                let found = &mut self.found;
                Join::new(&self.facts, &self.operators, id, guard, found).run_without_needs()?;
            }
            self.make_steps(guard)?;
            for position in 0..self.fixed.len() {
                self.learn(self.fixed[position], guard)?;
            }
        }
        for &fact in state {
            self.learn(fact, guard)?;
        }
        Ok(())
    }

    fn applicable(&mut self, state: &[u32]) -> Vec<usize> {
        for &fact in state {
            self.entries[fact as usize].holds = true;
        }
        let mut applicable: Vec<usize> = self.free.iter().map(|&id| id as usize).collect();
        for &fact in state {
            for &id in &self.entries[fact as usize].needed_by {
                let needs = &self.steps[id as usize].needs;
                // Each step is looked at once, at its first precondition.
                if needs[0] == fact && needs.iter().all(|&need| self.entries[need as usize].holds) {
                    applicable.push(id as usize);
                }
            }
        }
        for &fact in state {
            self.entries[fact as usize].holds = false;
        }

        let constant = |id: u32| &self.facts.constants[id as usize];
        applicable.sort_unstable_by(|&a, &b| {
            let (a, b) = (&self.steps[a], &self.steps[b]);
            a.schema.cmp(&b.schema).then_with(|| {
                let pairs = a.values.iter().zip(&b.values);
                pairs
                    .map(|(&a, &b)| compare_constants(constant(a), constant(b)))
                    .find(|order| order.is_ne())
                    .unwrap_or(Ordering::Equal)
            })
        });
        applicable
    }

    fn step(&self, position: usize) -> &Step {
        &self.steps[position]
    }

    fn first_in_situation(&self, state: &[u32]) -> Vec<bool> {
        self.alike.first_in_situation(state)
    }

    fn missing_conditions(&self, state: &[u32]) -> Vec<usize> {
        let mut met = self.goal_at_first.clone();
        for &fact in state {
            self.meet(fact, 0.0, &mut met);
        }
        (0..met.len()).filter(|&c| met[c].is_none()).collect()
    }

    fn is_goal(&mut self, state: &[u32], guard: Guard) -> Result<bool, PlanningFailureKind> {
        let mut conditions: Vec<Condition> = Vec::new();
        for condition in 0..self.goal.patterns.len() {
            let facts = self.fixed.iter().chain(state);
            let meeting = facts.filter(|&&fact| {
                let meets = &self.entries[fact as usize].meets;
                meets.contains(&condition)
            });
            conditions.push(Condition {
                matches: meeting
                    .map(|&fact| ConditionMatch {
                        fact: None,
                        args: Rc::clone(&self.facts.args[fact as usize]),
                    })
                    .collect(),
                always: false,
            });
        }
        self.goal
            .is_satisfied(&self.facts.constants, &conditions, &[], guard)
    }

    fn ground_steps(&self) -> u64 {
        self.found.len() as u64
    }

    fn constants(&self) -> &[Constant] {
        &self.facts.constants
    }
}

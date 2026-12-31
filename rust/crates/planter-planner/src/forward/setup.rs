//! Setup (design "Forward Progression", "Setup"): lists the ground steps that can ever apply when
//! deletes are ignored, drops those that cannot contribute to the goal, prices the rest, and hands
//! the search a [`Problem`] in which every fact, step and object is a number. The matching of
//! operators against facts is shared with [`super::computing`], which lists no steps first.

use std::collections::HashMap;
use std::rc::Rc;
use std::time::Instant;

use planter_fact_store::State;
use planter_unification::{Constant, Fact, GroundFact, Term, Variable};

use super::alike::Alike;
use super::{Csr, index};
use crate::cost::Cost;
use crate::goal::Goal;
use crate::numbers::{Comparison, Effect, EffectArgument, Expression, Number};
use crate::options::PlannerOptions;
use crate::planner::{PlanningFailureKind, check_candidate, compare_constants};
use crate::schema::{ActionCost, OperatorSchema, StepArguments};

/// The number standing for a slot that has no value yet. No constant has it.
pub(super) const UNBOUND: u32 = u32::MAX;

/// Checks cancellation and then the timeout.
#[derive(Clone, Copy)]
pub(super) struct Guard<'a> {
    pub(super) options: &'a PlannerOptions,
    pub(super) start: Instant,
}

impl Guard<'_> {
    pub(super) fn check(self) -> Result<(), PlanningFailureKind> {
        check_candidate(self.options, self.start)
    }
}

/// How setup ended when it did not end in a [`Problem`]. `ground_steps` is the number held.
pub(super) struct SetupFailure {
    pub(super) kind: PlanningFailureKind,
    pub(super) ground_steps: u64,
}

/// One kept ground step.
pub(super) struct Step {
    /// Position of its operator in the schema set.
    pub(super) schema: usize,
    /// The constant of each of the operator's variables, in slot order (see [`Operator`]).
    pub(super) values: Box<[u32]>,
    pub(super) cost: f64,
    /// Its distinct changeable preconditions, in the order the operator first lists them.
    pub(super) needs: Box<[u32]>,
    /// The changeable facts it makes true, ascending.
    pub(super) adds: Box<[u32]>,
    /// The changeable facts it makes false, ascending, without any that it also adds.
    pub(super) deletes: Box<[u32]>,
    /// The interchangeable object it names, when it names exactly one distinct such object.
    pub(super) member: Option<u32>,
}

/// One goal condition, with every reached fact that meets it on its own and can hold in a state.
pub(super) struct Condition {
    pub(super) matches: Vec<ConditionMatch>,
    /// Whether a fixed fact meets it, so that it is met in every state.
    pub(super) always: bool,
}

pub(super) struct ConditionMatch {
    /// The changeable fact, or `None` for one that is known to hold.
    pub(super) fact: Option<u32>,
    pub(super) args: Rc<[u32]>,
}

/// The goal, with its variables replaced by slots.
pub(super) struct GoalTest {
    pub(super) patterns: Vec<Pattern>,
    slots: Vec<Variable>,
    comparisons: Vec<Comparison>,
    /// For each condition, the comparisons whose variables all occur in it.
    own: Vec<Vec<Comparison>>,
}

impl GoalTest {
    pub(super) fn new(facts: &mut Facts, goal: &Goal) -> Self {
        let mut slots = Vec::new();
        let patterns = goal
            .conditions()
            .iter()
            .map(|condition| facts.pattern(condition, &mut slots))
            .collect();
        Self {
            patterns,
            slots,
            comparisons: goal.comparisons().to_vec(),
            own: goal
                .conditions()
                .iter()
                .map(|condition| goal.comparisons_of(condition).cloned().collect())
                .collect(),
        }
    }

    /// Whether the fact meets the condition, taken on its own.
    pub(super) fn is_met_by(&self, condition: usize, fact: u32, facts: &Facts) -> bool {
        let pattern = &self.patterns[condition];
        if pattern.functor != facts.functor_of(fact as usize) {
            return false;
        }
        let mut values = vec![UNBOUND; self.slots.len()];
        let args = facts.args_of(fact as usize);
        bind(&pattern.args, args, &mut values, &mut Vec::new())
            && all_hold(&self.own[condition], &self.slots, &values, &facts.constants)
    }

    /// Whether one binding of the goal's variables makes every condition a fact of the state whose
    /// facts `holds` marks, and every comparison true. `conditions` lists the facts to try.
    /// Conditions that share variables can take exponentially many tries, so each one is a
    /// checkpoint. It backtracks on an explicit stack, so a goal may have any length.
    pub(super) fn is_satisfied(
        &self,
        constants: &[Constant],
        conditions: &[Condition],
        holds: &[bool],
        guard: Guard,
    ) -> Result<bool, PlanningFailureKind> {
        let mut values = vec![UNBOUND; self.slots.len()];
        let mut trail = Vec::new();
        // For each condition up to the one in hand: its next match to try, and the trail before it.
        let mut tries = vec![(0, 0)];
        while let Some(position) = tries.len().checked_sub(1) {
            let Some(condition) = conditions.get(position) else {
                if all_hold(&self.comparisons, &self.slots, &values, constants) {
                    return Ok(true);
                }
                tries.pop();
                continue;
            };
            let (next, depth) = tries[position];
            unbind(&mut values, &mut trail, depth);
            let Some(found) = condition.matches.get(next) else {
                tries.pop();
                continue;
            };
            tries[position].0 += 1;
            if found.fact.is_some_and(|fact| !holds[fact as usize]) {
                continue;
            }
            guard.check()?;
            let args = &self.patterns[position].args;
            if bind(args, &found.args, &mut values, &mut trail) {
                tries.push((0, trail.len()));
            }
        }
        Ok(false)
    }
}

/// A planning problem with only what the search needs. Facts are numbered from zero, and only
/// changeable facts have a number: a fixed fact has the same truth in every state.
pub(super) struct Problem {
    /// In step order.
    pub(super) steps: Vec<Step>,
    pub(super) fact_count: usize,
    /// The changeable facts of the start state, ascending.
    pub(super) start: Vec<u32>,
    pub(super) goal: GoalTest,
    pub(super) conditions: Vec<Condition>,
    /// The conditions that each changeable fact meets.
    pub(super) conditions_of: Csr,
    /// The steps that need each changeable fact.
    pub(super) needed_by: Csr,
    pub(super) alike: Alike,
    pub(super) ground_steps: u64,
    pub(super) constants: Vec<Constant>,
}

/// An argument of a pattern: a constant, or the slot of a variable.
#[derive(Clone, Copy, Debug)]
pub(super) enum Arg {
    Constant(u32),
    Slot(usize),
}

pub(super) struct Pattern {
    pub(super) functor: u32,
    pub(super) args: Vec<Arg>,
}

/// A fact that an operator adds.
pub(super) struct Add {
    pub(super) functor: u32,
    pub(super) args: Vec<AddArg>,
}

pub(super) enum AddArg {
    Plain(Arg),
    Sum(Expression),
}

/// An operator with its variables replaced by slots. The parameters come first, in order, then the
/// other variables in the order in which the preconditions first use them. So comparing two steps
/// of one operator by their values, slot by slot, is the design's step order.
pub(super) struct Operator {
    slots: Vec<Variable>,
    /// The slot of each parameter.
    pub(super) parameters: Vec<usize>,
    pub(super) needs: Vec<Pattern>,
    comparisons: Vec<Comparison>,
    pub(super) adds: Vec<Add>,
    pub(super) deletes: Vec<Pattern>,
}

impl Operator {
    // Whether these values, one for each slot, make a step: every comparison is true and every sum
    // gives a number.
    fn makes_step(&self, values: &[u32], constants: &[Constant]) -> bool {
        all_hold(&self.comparisons, &self.slots, values, constants)
            && self.adds.iter().flat_map(|add| &add.args).all(|arg| {
                let AddArg::Sum(sum) = arg else {
                    return true;
                };
                evaluate(sum, &self.slots, values, constants).is_some()
            })
    }

    /// The constants that the operator names outside its comparisons and sums.
    pub(super) fn named(&self) -> impl Iterator<Item = u32> {
        let patterns = self.needs.iter().chain(&self.deletes);
        let adds = self.adds.iter().flat_map(|add| &add.args);
        patterns
            .flat_map(|pattern| &pattern.args)
            .chain(adds.filter_map(|arg| match arg {
                AddArg::Plain(arg) => Some(arg),
                AddArg::Sum(_) => None,
            }))
            .filter_map(|arg| arg.constant())
    }
}

impl Arg {
    pub(super) fn constant(self) -> Option<u32> {
        match self {
            Self::Constant(constant) => Some(constant),
            Self::Slot(_) => None,
        }
    }
}

// The value of a variable, or `None` when its slot has none yet.
fn value_in(
    variable: &Variable,
    slots: &[Variable],
    values: &[u32],
    constants: &[Constant],
) -> Option<Constant> {
    let slot = slots.iter().position(|known| known == variable)?;
    constants.get(values[slot] as usize).cloned()
}

fn evaluate(
    sum: &Expression,
    slots: &[Variable],
    values: &[u32],
    constants: &[Constant],
) -> Option<Number> {
    sum.evaluate(|variable| value_in(variable, slots, values, constants))
}

fn all_hold(
    comparisons: &[Comparison],
    slots: &[Variable],
    values: &[u32],
    constants: &[Constant],
) -> bool {
    comparisons
        .iter()
        .all(|comparison| comparison.holds(|variable| value_in(variable, slots, values, constants)))
}

/// The constants and the facts met so far, numbered in the order they were met. A join matches only
/// the facts that were [published](Facts::publish).
#[derive(Default)]
pub(super) struct Facts {
    pub(super) constants: Vec<Constant>,
    constant_ids: HashMap<Constant, u32>,
    functor_ids: HashMap<(String, usize), u32>,
    functor_names: Vec<String>,
    functors: Vec<u32>,
    pub(super) args: Vec<Rc<[u32]>>,
    ids: HashMap<(u32, Rc<[u32]>), u32>,
    // The published facts, in the order they were published.
    by_functor: Vec<Vec<u32>>,
    by_argument: HashMap<(u32, u32, u32), Vec<u32>>,
    /// The start facts are the first ones.
    pub(super) start_count: usize,
}

impl Facts {
    /// The facts of the start state, none of them published.
    pub(super) fn starting_with(initial_state: &State) -> Self {
        let mut facts = Self::default();
        for fact in initial_state.facts() {
            let functor = facts.functor(fact.functor(), fact.arity());
            let args = fact.args().iter().map(|c| facts.constant(c)).collect();
            facts.add(functor, args);
        }
        facts.start_count = facts.len();
        facts
    }

    fn constant(&mut self, constant: &Constant) -> u32 {
        if let Some(&id) = self.constant_ids.get(constant) {
            return id;
        }
        let id = index(self.constants.len());
        self.constants.push(constant.clone());
        self.constant_ids.insert(constant.clone(), id);
        id
    }

    fn functor(&mut self, name: &str, arity: usize) -> u32 {
        let next = index(self.by_functor.len());
        let id = *self
            .functor_ids
            .entry((name.to_string(), arity))
            .or_insert(next);
        if id == next {
            self.by_functor.push(Vec::new());
            self.functor_names.push(name.to_string());
        }
        id
    }

    /// The number of a fact, which is a new one when it was not met before.
    pub(super) fn add(&mut self, functor: u32, args: Vec<u32>) -> u32 {
        let key = (functor, Rc::from(args));
        if let Some(&id) = self.ids.get(&key) {
            return id;
        }
        let id = index(self.functors.len());
        self.functors.push(functor);
        self.args.push(Rc::clone(&key.1));
        self.ids.insert(key, id);
        id
    }

    /// Lets joins match the fact from now on. Each fact is published at most once.
    pub(super) fn publish(&mut self, fact: u32) {
        let functor = self.functors[fact as usize];
        self.by_functor[functor as usize].push(fact);
        for (position, &constant) in self.args[fact as usize].iter().enumerate() {
            self.by_argument
                .entry((functor, index(position), constant))
                .or_default()
                .push(fact);
        }
    }

    /// Adds the effect of a step that [`Operator::makes_step`] allows.
    pub(super) fn add_effect(&mut self, add: &Add, operator: &Operator, values: &[u32]) -> u32 {
        let args = add
            .args
            .iter()
            .map(|arg| match arg {
                AddArg::Plain(arg) => value_of(*arg, values),
                AddArg::Sum(sum) => {
                    let number = evaluate(sum, &operator.slots, values, &self.constants)
                        .expect("a step is made only when its sums give numbers");
                    self.constant(number.constant())
                }
            })
            .collect();
        self.add(add.functor, args)
    }

    /// The fact as a host writes it.
    pub(super) fn spelled(&self, fact: u32) -> Fact {
        let name = &self.functor_names[self.functor_of(fact as usize) as usize];
        let args = self.args_of(fact as usize).iter();
        let args = args.map(|&constant| self.constants[constant as usize].clone().into());
        Fact::new(name, args).expect("the functor of a valid fact is valid")
    }

    pub(super) fn functor_count(&self) -> usize {
        self.by_functor.len()
    }

    pub(super) fn len(&self) -> usize {
        self.functors.len()
    }

    pub(super) fn functor_of(&self, fact: usize) -> u32 {
        self.functors[fact]
    }

    pub(super) fn args_of(&self, fact: usize) -> &[u32] {
        &self.args[fact]
    }

    /// Whether the start state holds this fact.
    pub(super) fn is_start_fact(&self, functor: u32, args: &[u32]) -> bool {
        self.ids
            .get(&(functor, Rc::from(args)))
            .is_some_and(|&id| (id as usize) < self.start_count)
    }

    fn pattern(&mut self, fact: &Fact, slots: &mut Vec<Variable>) -> Pattern {
        let functor = self.functor(fact.functor(), fact.arity());
        let args = fact
            .args()
            .iter()
            .map(|term| match term {
                Term::Constant(constant) => Arg::Constant(self.constant(constant)),
                Term::Variable(variable) => Arg::Slot(slot(variable, slots)),
            })
            .collect();
        Pattern { functor, args }
    }

    pub(super) fn operator(&mut self, schema: &OperatorSchema) -> Operator {
        let mut slots = Vec::new();
        let parameters = schema
            .parameters()
            .iter()
            .map(|parameter| slot(parameter, &mut slots))
            .collect();
        let mut patterns = |facts: &[Fact]| -> Vec<Pattern> {
            facts
                .iter()
                .map(|fact| self.pattern(fact, &mut slots))
                .collect()
        };
        let needs = patterns(schema.preconditions());
        let deletes = patterns(schema.delete_list());
        let adds = schema.add_list().iter();
        let adds = adds.map(|effect| self.effect(effect, &mut slots)).collect();
        Operator {
            slots,
            parameters,
            needs,
            comparisons: schema.comparisons().to_vec(),
            adds,
            deletes,
        }
    }

    fn effect(&mut self, effect: &Effect, slots: &mut Vec<Variable>) -> Add {
        match effect {
            Effect::Fact(fact) => {
                let Pattern { functor, args } = self.pattern(fact, slots);
                Add {
                    functor,
                    args: args.into_iter().map(AddArg::Plain).collect(),
                }
            }
            Effect::Computed(computed) => Add {
                functor: self.functor(computed.functor(), computed.args().len()),
                args: computed
                    .args()
                    .iter()
                    .map(|arg| match arg {
                        EffectArgument::Term(Term::Constant(constant)) => {
                            AddArg::Plain(Arg::Constant(self.constant(constant)))
                        }
                        EffectArgument::Term(Term::Variable(variable)) => {
                            AddArg::Plain(Arg::Slot(slot(variable, slots)))
                        }
                        EffectArgument::Sum(sum) => AddArg::Sum(sum.clone()),
                    })
                    .collect(),
            },
        }
    }

    // The fewest published facts that can match `pattern` under `values`, by one bound argument or by
    // none.
    fn candidates(&self, pattern: &Pattern, values: &[u32]) -> &[u32] {
        let mut best: &[u32] = &self.by_functor[pattern.functor as usize];
        for (position, &arg) in pattern.args.iter().enumerate() {
            let constant = value_of(arg, values);
            if constant == UNBOUND {
                continue;
            }
            let matching = self
                .by_argument
                .get(&(pattern.functor, index(position), constant))
                .map_or(&[][..], Vec::as_slice);
            if matching.len() < best.len() {
                best = matching;
            }
        }
        best
    }
}

fn slot(variable: &Variable, slots: &mut Vec<Variable>) -> usize {
    slots
        .iter()
        .position(|known| known == variable)
        .unwrap_or_else(|| {
            slots.push(variable.clone());
            slots.len() - 1
        })
}

fn value_of(arg: Arg, values: &[u32]) -> u32 {
    match arg {
        Arg::Constant(constant) => constant,
        Arg::Slot(slot) => values[slot],
    }
}

pub(super) fn instantiate(pattern: &Pattern, values: &[u32]) -> Vec<u32> {
    pattern
        .args
        .iter()
        .map(|&arg| value_of(arg, values))
        .collect()
}

// Matches `args` against a ground fact's, giving values to slots that have none and listing those
// slots in `trail`. On a mismatch the slots given so far stay in `trail` for the caller to undo.
fn bind(args: &[Arg], fact: &[u32], values: &mut [u32], trail: &mut Vec<usize>) -> bool {
    args.iter().zip(fact).all(|(&arg, &constant)| match arg {
        Arg::Constant(expected) => expected == constant,
        Arg::Slot(slot) if values[slot] == UNBOUND => {
            values[slot] = constant;
            trail.push(slot);
            true
        }
        Arg::Slot(slot) => values[slot] == constant,
    })
}

fn unbind(values: &mut [u32], trail: &mut Vec<usize>, keep: usize) {
    for slot in trail.drain(keep..) {
        values[slot] = UNBOUND;
    }
}

/// The ground steps found by joins, before any is dropped. The lists lie end to end: step `i` has
/// its values from `values_at[i]`, one for each slot of its operator, and so on.
#[derive(Default)]
pub(super) struct Found {
    pub(super) operator: Vec<u32>,
    values_at: Vec<usize>,
    values: Vec<u32>,
    needs_at: Vec<usize>,
    needs: Vec<u32>,
    // Filled by `add_effects`.
    adds_at: Vec<usize>,
    adds: Vec<u32>,
}

impl Found {
    pub(super) fn len(&self) -> usize {
        self.operator.len()
    }

    pub(super) fn values<'a>(&'a self, step: usize, operators: &[Operator]) -> &'a [u32] {
        let at = self.values_at[step];
        &self.values[at..at + operators[self.operator[step] as usize].slots.len()]
    }

    pub(super) fn needs<'a>(&'a self, step: usize, operators: &[Operator]) -> &'a [u32] {
        let at = self.needs_at[step];
        &self.needs[at..at + operators[self.operator[step] as usize].needs.len()]
    }

    fn adds<'a>(&'a self, step: usize, operators: &[Operator]) -> &'a [u32] {
        let at = self.adds_at[step];
        &self.adds[at..at + operators[self.operator[step] as usize].adds.len()]
    }
}

/// Finds the steps of one operator whose newest fact is `newest`, the fact published last, matched
/// by the precondition at `position`. Every other precondition is matched by a fact published
/// earlier, or by `newest` itself when it comes after `position`. So a match is found once, at the
/// first precondition that its newest fact matches, and no step is found twice.
pub(super) struct Join<'a> {
    facts: &'a Facts,
    operator: &'a Operator,
    operator_id: u32,
    newest: u32,
    position: usize,
    limit: Option<u64>,
    guard: Guard<'a>,
    found: &'a mut Found,
    values: Vec<u32>,
    matched: Vec<u32>,
    trail: Vec<usize>,
}

// One precondition of a join in progress: the facts to try for it, the next of them, and the length
// of the trail before any was tried.
struct Frame<'a> {
    need: usize,
    candidates: &'a [u32],
    next: usize,
    depth: usize,
}

impl<'a> Join<'a> {
    pub(super) fn new(
        facts: &'a Facts,
        operators: &'a [Operator],
        operator: usize,
        guard: Guard<'a>,
        found: &'a mut Found,
    ) -> Self {
        let operator_id = index(operator);
        let operator = &operators[operator];
        Self {
            facts,
            operator,
            operator_id,
            newest: UNBOUND,
            position: 0,
            limit: guard.options.max_ground_steps(),
            guard,
            found,
            values: vec![UNBOUND; operator.slots.len()],
            matched: vec![UNBOUND; operator.needs.len()],
            trail: Vec::new(),
        }
    }

    /// Finds the steps in which the precondition at `position` is the first that `newest` matches.
    pub(super) fn run(&mut self, newest: u32, position: usize) -> Result<(), PlanningFailureKind> {
        self.newest = newest;
        self.position = position;
        self.guard.check()?;
        let pattern = &self.operator.needs[self.position];
        let args = self.facts.args_of(self.newest as usize);
        if bind(&pattern.args, args, &mut self.values, &mut self.trail) {
            self.matched[self.position] = self.newest;
            self.extend()?;
        }
        Ok(())
    }

    /// Finds the one step of an operator with no precondition. It has no variable either, since the
    /// strategy refuses a parameter that no precondition binds.
    pub(super) fn run_without_needs(&mut self) -> Result<(), PlanningFailureKind> {
        self.guard.check()?;
        self.keep()
    }

    // Depth-first over the preconditions still to match, on an explicit stack, so an operator may
    // have any number of them.
    fn extend(&mut self) -> Result<(), PlanningFailureKind> {
        let mut stack = Vec::new();
        self.descend(&mut stack)?;
        while let Some(frame) = stack.last_mut() {
            let need = frame.need;
            self.matched[need] = UNBOUND;
            unbind(&mut self.values, &mut self.trail, frame.depth);
            // The newest fact is the last of them.
            let fact = frame
                .candidates
                .get(frame.next)
                .copied()
                .filter(|&fact| fact != self.newest || need >= self.position);
            let Some(fact) = fact else {
                stack.pop();
                continue;
            };
            frame.next += 1;
            self.guard.check()?;
            let args = self.facts.args_of(fact as usize);
            let pattern = &self.operator.needs[need];
            if bind(&pattern.args, args, &mut self.values, &mut self.trail) {
                self.matched[need] = fact;
                self.descend(&mut stack)?;
            }
        }
        Ok(())
    }

    // Goes on to the precondition with the fewest facts to try, or keeps the match when none is
    // left. The order changes how much work the join does and never what it finds.
    fn descend(&mut self, stack: &mut Vec<Frame<'a>>) -> Result<(), PlanningFailureKind> {
        let facts = self.facts;
        let operator = self.operator;
        let next = (0..operator.needs.len())
            .filter(|&need| self.matched[need] == UNBOUND)
            .map(|need| (need, facts.candidates(&operator.needs[need], &self.values)))
            .min_by_key(|(_, candidates)| candidates.len());
        let Some((need, candidates)) = next else {
            return self.keep();
        };
        stack.push(Frame {
            need,
            candidates,
            next: 0,
            depth: self.trail.len(),
        });
        Ok(())
    }

    fn keep(&mut self) -> Result<(), PlanningFailureKind> {
        let constants = &self.facts.constants;
        if !self.operator.makes_step(&self.values, constants) {
            return Ok(());
        }
        if self.limit == Some(self.found.len() as u64) {
            return Err(PlanningFailureKind::GroundStepLimitReached);
        }
        let found = &mut *self.found;
        found.operator.push(self.operator_id);
        found.values_at.push(found.values.len());
        found.values.extend_from_slice(&self.values);
        found.needs_at.push(found.needs.len());
        found.needs.extend_from_slice(&self.matched);
        Ok(())
    }
}

// Step 1 and 2 of setup: every ground step that applies when deletes are ignored.
fn reach(
    facts: &mut Facts,
    operators: &[Operator],
    found: &mut Found,
    guard: Guard,
) -> Result<(), PlanningFailureKind> {
    let users = users(facts, operators, |_| true);
    for (id, operator) in operators.iter().enumerate() {
        if operator.needs.is_empty() {
            Join::new(facts, operators, id, guard, found).run_without_needs()?;
        }
    }
    add_effects(facts, operators, found);

    let mut newest = 0;
    while newest < facts.len() {
        facts.publish(index(newest));
        for &(id, position) in &users[facts.functor_of(newest) as usize] {
            Join::new(facts, operators, id, guard, found).run(index(newest), position)?;
        }
        add_effects(facts, operators, found);
        newest += 1;
    }
    Ok(())
}

/// The preconditions that each functor's facts can match: an operator that `is_kept` accepts, and
/// the position in its list.
pub(super) fn users(
    facts: &Facts,
    operators: &[Operator],
    is_kept: impl Fn(usize) -> bool,
) -> Vec<Vec<(usize, usize)>> {
    let mut users = vec![Vec::new(); facts.functor_count()];
    let kept = operators.iter().enumerate().filter(|&(id, _)| is_kept(id));
    for (id, operator) in kept {
        for (position, need) in operator.needs.iter().enumerate() {
            users[need.functor as usize].push((id, position));
        }
    }
    users
}

// Adds the effects of the steps found since the last call to the facts reached.
fn add_effects(facts: &mut Facts, operators: &[Operator], found: &mut Found) {
    for step in found.adds_at.len()..found.len() {
        let operator = &operators[found.operator[step] as usize];
        let at = found.adds.len();
        found.adds_at.push(at);
        for add in &operator.adds {
            let fact = facts.add_effect(add, operator, found.values(step, operators));
            found.adds.push(fact);
        }
    }
}

// Step 4 of setup: the steps that can contribute to the goal.
fn contributing(
    facts: &Facts,
    operators: &[Operator],
    found: &Found,
    goal_facts: impl Iterator<Item = u32>,
) -> Vec<bool> {
    let adders = Csr::new(facts.len(), |add| {
        for step in 0..found.len() {
            for &fact in found.adds(step, operators) {
                add(fact, index(step));
            }
        }
    });
    let mut wanted = vec![false; facts.len()];
    let mut kept = vec![false; found.len()];
    let mut queue: Vec<u32> = goal_facts.collect();
    while let Some(fact) = queue.pop() {
        if std::mem::replace(&mut wanted[fact as usize], true) {
            continue;
        }
        for &step in adders.of(fact) {
            if !std::mem::replace(&mut kept[step as usize], true) {
                queue.extend_from_slice(found.needs(step as usize, operators));
            }
        }
    }
    kept
}

/// Runs setup. `detect_alike` is false only in tests, which check that grouping interchangeable
/// objects changes no answer.
#[allow(clippy::too_many_lines)] // the design's numbered steps, read top to bottom.
pub(super) fn prepare(
    initial_state: &State,
    schemas: &[OperatorSchema],
    goal: &Goal,
    guard: Guard,
    detect_alike: bool,
) -> Result<Problem, SetupFailure> {
    let numeric = compares_or_computes(schemas, goal);
    let mut facts = Facts::starting_with(initial_state);
    let operators: Vec<Operator> = schemas.iter().map(|s| facts.operator(s)).collect();
    let goal = GoalTest::new(&mut facts, goal);

    let mut found = Found::default();
    let reached = reach(&mut facts, &operators, &mut found, guard);
    let ground_steps = found.len() as u64;
    let failure = |kind| SetupFailure { kind, ground_steps };
    reached.map_err(failure)?;

    // Step 3: each condition on its own must be met by a reached fact.
    let mut goal_matches: Vec<Vec<u32>> = Vec::with_capacity(goal.patterns.len());
    for (condition, pattern) in goal.patterns.iter().enumerate() {
        let matching: Vec<u32> = facts.by_functor[pattern.functor as usize]
            .iter()
            .copied()
            .filter(|&fact| goal.is_met_by(condition, fact, &facts))
            .collect();
        if matching.is_empty() {
            return Err(failure(PlanningFailureKind::SearchExhausted));
        }
        goal_matches.push(matching);
    }

    let kept = contributing(
        &facts,
        &operators,
        &found,
        goal_matches.iter().flatten().copied(),
    );

    // Step order: operators in registration order, then the values, slot by slot.
    let rank = canonical_ranks(&facts.constants);
    let mut order: Vec<usize> = (0..found.len()).filter(|&step| kept[step]).collect();
    order.sort_unstable_by(|&a, &b| {
        found.operator[a].cmp(&found.operator[b]).then_with(|| {
            let ranks = |step| {
                found
                    .values(step, &operators)
                    .iter()
                    .map(|&constant| rank[constant as usize])
            };
            ranks(a).cmp(ranks(b))
        })
    });

    // A fact is changeable when a kept step adds or deletes it. Deleting a fact that is never
    // reached changes nothing.
    let reached_deletes = |step: usize| {
        let operator = &operators[found.operator[step] as usize];
        let values = found.values(step, &operators);
        operator
            .deletes
            .iter()
            .filter_map(|delete| {
                let args = Rc::from(instantiate(delete, values));
                facts.ids.get(&(delete.functor, args)).copied()
            })
            .collect::<Vec<u32>>()
    };
    let mut number = vec![UNBOUND; facts.len()];
    let mut changeable: Vec<u32> = Vec::new();
    let mut deletes_of: Vec<Vec<u32>> = Vec::with_capacity(order.len());
    for &step in &order {
        let deletes = reached_deletes(step);
        for &fact in found.adds(step, &operators).iter().chain(&deletes) {
            if number[fact as usize] == UNBOUND {
                number[fact as usize] = index(changeable.len());
                changeable.push(fact);
            }
        }
        deletes_of.push(deletes);
    }

    let mut steps = Vec::with_capacity(order.len());
    for (&step, deletes) in order.iter().zip(deletes_of) {
        let schema = found.operator[step] as usize;
        let values = found.values(step, &operators);
        let cost = price(
            &schemas[schema],
            &operators[schema],
            values,
            &facts,
            initial_state,
            guard,
        )
        .map_err(failure)?;
        let mut needs: Vec<u32> = Vec::new();
        for &fact in found.needs(step, &operators) {
            let fact = number[fact as usize];
            // A fixed precondition holds in every state: it is wanted, so were it not a start fact
            // a kept step would add it.
            if fact != UNBOUND && !needs.contains(&fact) {
                needs.push(fact);
            }
        }
        let numbered = |list: &[u32]| {
            let mut list: Vec<u32> = list.iter().map(|&fact| number[fact as usize]).collect();
            list.sort_unstable();
            list.dedup();
            list
        };
        let adds = numbered(found.adds(step, &operators));
        let mut deletes = numbered(&deletes);
        deletes.retain(|fact| adds.binary_search(fact).is_err());
        steps.push(Step {
            schema,
            values: values.into(),
            cost,
            needs: needs.into(),
            adds: adds.into(),
            deletes: deletes.into(),
            member: None,
        });
    }

    let mut alike = Alike::none();
    if detect_alike {
        // A cost function can tell two objects apart in a way that no fact shows.
        let priced = steps
            .iter()
            .filter(|step| matches!(schemas[step.schema].cost(), ActionCost::Computed(_)))
            .flat_map(|step| {
                let parameters = operators[step.schema].parameters.iter();
                parameters.map(|&slot| step.values[slot])
            });
        alike = Alike::detect(&facts, &operators, &goal.patterns, priced, numeric, guard)
            .map_err(failure)?;
        for step in &mut steps {
            step.member = alike.member_of(&step.values);
        }
    }
    for &fact in &changeable {
        alike.list(
            facts.functor_of(fact as usize),
            facts.args_of(fact as usize),
        );
    }

    let conditions: Vec<Condition> = goal_matches
        .into_iter()
        .map(|matching| {
            let matches: Vec<ConditionMatch> = matching
                .into_iter()
                .filter_map(|fact| {
                    let id = number[fact as usize];
                    let fixed = id == UNBOUND;
                    // A fixed fact that is not a start fact holds in no state.
                    (!fixed || (fact as usize) < facts.start_count).then(|| ConditionMatch {
                        fact: (!fixed).then_some(id),
                        args: Rc::clone(&facts.args[fact as usize]),
                    })
                })
                .collect();
            Condition {
                always: matches.iter().any(|found| found.fact.is_none()),
                matches,
            }
        })
        .collect();

    let mut start: Vec<u32> = (0..facts.start_count)
        .map(|fact| number[fact])
        .filter(|&fact| fact != UNBOUND)
        .collect();
    start.sort_unstable();
    let conditions_of = Csr::new(changeable.len(), |add| {
        for (id, condition) in conditions.iter().enumerate() {
            for fact in condition.matches.iter().filter_map(|found| found.fact) {
                add(fact, index(id));
            }
        }
    });
    let needed_by = Csr::new(changeable.len(), |add| {
        for (id, step) in steps.iter().enumerate() {
            for &fact in &step.needs {
                add(fact, index(id));
            }
        }
    });

    Ok(Problem {
        steps,
        fact_count: changeable.len(),
        start,
        goal,
        conditions,
        conditions_of,
        needed_by,
        alike,
        ground_steps,
        constants: facts.constants,
    })
}

/// Whether an operator or the goal compares or computes numbers, so that two numbers are not alike.
pub(super) fn compares_or_computes(schemas: &[OperatorSchema], goal: &Goal) -> bool {
    !goal.comparisons().is_empty()
        || schemas
            .iter()
            .any(|schema| schema.computes() || !schema.comparisons().is_empty())
}

/// Works out the cost of one step.
pub(super) fn price(
    schema: &OperatorSchema,
    operator: &Operator,
    values: &[u32],
    facts: &Facts,
    initial_state: &State,
    guard: Guard,
) -> Result<f64, PlanningFailureKind> {
    Ok(match schema.cost() {
        ActionCost::Static(cost) => cost.value(),
        computed @ ActionCost::Computed(_) => {
            guard.check()?;
            let arguments = StepArguments::new(
                schema.parameters().iter().cloned().zip(
                    operator
                        .parameters
                        .iter()
                        .map(|&slot| Some(facts.constants[values[slot] as usize].clone())),
                ),
            );
            computed.evaluate(&arguments, initial_state).value()
        }
    })
}

// Each constant's place in the canonical order of constants.
fn canonical_ranks(constants: &[Constant]) -> Vec<u32> {
    let mut order: Vec<usize> = (0..constants.len()).collect();
    order.sort_unstable_by(|&a, &b| compare_constants(&constants[a], &constants[b]));
    let mut rank = vec![0; constants.len()];
    for (place, constant) in order.into_iter().enumerate() {
        rank[constant] = index(place);
    }
    rank
}

/// The parts of a [`crate::plan::PlanStep`]: the arguments, preconditions, adds and deletes, as the
/// operator lists them.
pub(super) struct GroundLists {
    pub(super) arguments: Vec<Constant>,
    pub(super) preconditions: Vec<GroundFact>,
    pub(super) adds: Vec<GroundFact>,
    pub(super) deletes: Vec<GroundFact>,
    pub(super) cost: Cost,
}

impl GroundLists {
    pub(super) fn of(step: &Step, schema: &OperatorSchema, constants: &[Constant]) -> Self {
        // The same slots as `Facts::operator` gave the variables. A precondition or a parameter
        // names every one of them.
        let mut slots = Vec::new();
        for parameter in schema.parameters() {
            slot(parameter, &mut slots);
        }
        for term in schema.preconditions().iter().flat_map(Fact::args) {
            if let Term::Variable(variable) = term {
                slot(variable, &mut slots);
            }
        }
        let value = |variable: &Variable| {
            value_in(variable, &slots, &step.values, constants).expect("a step binds its variables")
        };
        let constant = |term: &Term| match term {
            Term::Constant(constant) => constant.clone(),
            Term::Variable(variable) => value(variable),
        };
        let fact = |fact: &Fact| {
            GroundFact::new(fact.functor(), fact.args().iter().map(constant))
                .expect("the functor of a valid fact is valid")
        };
        let effect = |effect: &Effect| match effect {
            Effect::Fact(plain) => fact(plain),
            Effect::Computed(computed) => {
                let args = computed.args().iter().map(|arg| match arg {
                    EffectArgument::Term(term) => constant(term),
                    EffectArgument::Sum(sum) => sum
                        .evaluate(|variable| Some(value(variable)))
                        .expect("a step is made only when its sums give numbers")
                        .constant()
                        .clone(),
                });
                GroundFact::new(computed.functor(), args)
                    .expect("the functor of a valid effect is valid")
            }
        };
        Self {
            arguments: schema.parameters().iter().map(value).collect(),
            preconditions: schema.preconditions().iter().map(fact).collect(),
            adds: schema.add_list().iter().map(effect).collect(),
            deletes: schema.delete_list().iter().map(fact).collect(),
            cost: Cost::new(step.cost).expect("the value of a valid cost is valid"),
        }
    }
}

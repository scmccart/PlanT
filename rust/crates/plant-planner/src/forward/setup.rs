//! Setup (design "Forward Progression", "Setup"): lists the ground steps that can ever apply when
//! deletes are ignored, drops those that cannot contribute to the goal, prices the rest, and hands
//! the search a [`Problem`] in which every fact, step and object is a number.

use std::collections::HashMap;
use std::rc::Rc;
use std::time::Instant;

use plant_fact_store::State;
use plant_unification::{Constant, Fact, GroundFact, Term, Variable};

use super::alike::Alike;
use super::{Csr, index};
use crate::cost::Cost;
use crate::goal::Goal;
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

/// One goal condition, with every reached fact that matches it on its own and can hold in a state.
pub(super) struct Condition {
    args: Vec<Arg>,
    matches: Vec<ConditionMatch>,
    /// Whether a fixed fact matches it, so that it is matched in every state.
    pub(super) always: bool,
}

struct ConditionMatch {
    /// The changeable fact, or `None` for a fixed fact, which holds in every state.
    fact: Option<u32>,
    args: Rc<[u32]>,
}

/// A planning problem with only what the search needs. Facts are numbered from zero, and only
/// changeable facts have a number: a fixed fact has the same truth in every state.
pub(super) struct Problem {
    /// In step order.
    pub(super) steps: Vec<Step>,
    pub(super) fact_count: usize,
    /// The changeable facts of the start state, ascending.
    pub(super) start: Vec<u32>,
    pub(super) conditions: Vec<Condition>,
    goal_slots: usize,
    /// The conditions that each changeable fact matches.
    pub(super) conditions_of: Csr,
    /// The steps that need each changeable fact.
    pub(super) needed_by: Csr,
    pub(super) alike: Alike,
    pub(super) ground_steps: u64,
    constants: Vec<Constant>,
}

impl Problem {
    pub(super) fn constant(&self, id: u32) -> &Constant {
        &self.constants[id as usize]
    }

    /// Whether one binding of the goal's variables makes every condition a fact of the state whose
    /// facts `holds` marks. Conditions that share variables can take exponentially many tries, so
    /// each one is a checkpoint. It backtracks on an explicit stack, so a goal may have any length.
    pub(super) fn is_satisfied(
        &self,
        holds: &[bool],
        guard: Guard,
    ) -> Result<bool, PlanningFailureKind> {
        let mut values = vec![UNBOUND; self.goal_slots];
        let mut trail = Vec::new();
        // For each condition up to the one in hand: its next match to try, and the trail before it.
        let mut tries = vec![(0, 0)];
        while let Some(position) = tries.len().checked_sub(1) {
            let Some(condition) = self.conditions.get(position) else {
                return Ok(true);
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
            if bind(&condition.args, &found.args, &mut values, &mut trail) {
                tries.push((0, trail.len()));
            }
        }
        Ok(false)
    }
}

/// An argument of a pattern: a constant, or the slot of a variable.
#[derive(Clone, Copy, Debug)]
pub(super) enum Arg {
    Constant(u32),
    Slot(usize),
}

pub(super) struct Pattern {
    functor: u32,
    pub(super) args: Vec<Arg>,
}

/// An operator with its variables replaced by slots. The parameters come first, in order, then the
/// other variables in the order in which the preconditions first use them. So comparing two steps
/// of one operator by their values, slot by slot, is the design's step order.
pub(super) struct Operator {
    slots: Vec<Variable>,
    /// The slot of each parameter.
    pub(super) parameters: Vec<usize>,
    pub(super) needs: Vec<Pattern>,
    pub(super) adds: Vec<Pattern>,
    pub(super) deletes: Vec<Pattern>,
}

/// The constants and the facts met so far, numbered in the order they were met.
#[derive(Default)]
pub(super) struct Facts {
    constants: Vec<Constant>,
    constant_ids: HashMap<Constant, u32>,
    functor_ids: HashMap<(String, usize), u32>,
    functors: Vec<u32>,
    args: Vec<Rc<[u32]>>,
    ids: HashMap<(u32, Rc<[u32]>), u32>,
    by_functor: Vec<Vec<u32>>,
    by_argument: HashMap<(u32, u32, u32), Vec<u32>>,
    /// The start facts are the first ones.
    pub(super) start_count: usize,
}

impl Facts {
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
        }
        id
    }

    fn add(&mut self, functor: u32, args: Vec<u32>) -> u32 {
        let key = (functor, Rc::from(args));
        if let Some(&id) = self.ids.get(&key) {
            return id;
        }
        let id = index(self.functors.len());
        let args = Rc::clone(&key.1);
        self.by_functor[functor as usize].push(id);
        for (position, &constant) in args.iter().enumerate() {
            self.by_argument
                .entry((functor, index(position), constant))
                .or_default()
                .push(id);
        }
        self.functors.push(functor);
        self.args.push(args);
        self.ids.insert(key, id);
        id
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

    pub(super) fn constant_count(&self) -> usize {
        self.constants.len()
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

    fn operator(&mut self, schema: &OperatorSchema) -> Operator {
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
        let adds = patterns(schema.plain_adds());
        let deletes = patterns(schema.delete_list());
        Operator {
            slots,
            parameters,
            needs,
            adds,
            deletes,
        }
    }

    // The fewest facts that can match `pattern` under `values`, by one bound argument or by none.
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

fn instantiate(pattern: &Pattern, values: &[u32]) -> Vec<u32> {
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

/// The ground steps found by reaching, before any is dropped. The lists lie end to end: step `i`
/// has its values from `values_at[i]`, one for each slot of its operator, and so on.
#[derive(Default)]
struct Found {
    operator: Vec<u32>,
    values_at: Vec<usize>,
    values: Vec<u32>,
    needs_at: Vec<usize>,
    needs: Vec<u32>,
    adds_at: Vec<usize>,
    adds: Vec<u32>,
}

impl Found {
    fn len(&self) -> usize {
        self.operator.len()
    }

    fn values<'a>(&'a self, step: usize, operators: &[Operator]) -> &'a [u32] {
        let at = self.values_at[step];
        &self.values[at..at + operators[self.operator[step] as usize].slots.len()]
    }

    fn needs<'a>(&'a self, step: usize, operators: &[Operator]) -> &'a [u32] {
        let at = self.needs_at[step];
        &self.needs[at..at + operators[self.operator[step] as usize].needs.len()]
    }

    fn adds<'a>(&'a self, step: usize, operators: &[Operator]) -> &'a [u32] {
        let at = self.adds_at[step];
        &self.adds[at..at + operators[self.operator[step] as usize].adds.len()]
    }
}

// Finds the matches of one operator whose newest fact is `newest`, matched by the precondition at
// `position`. Every other precondition is matched by an older fact, or by `newest` itself when it
// comes after `position`. So a match is found once, at the first precondition that its newest fact
// matches, and no step is found twice.
struct Join<'a> {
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
    fn run(&mut self) -> Result<(), PlanningFailureKind> {
        self.guard.check()?;
        let pattern = &self.operator.needs[self.position];
        let args = self.facts.args_of(self.newest as usize);
        if bind(&pattern.args, args, &mut self.values, &mut self.trail) {
            self.matched[self.position] = self.newest;
            self.extend()?;
        }
        Ok(())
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
            // Ascending, so after one that is too new the rest are as well.
            let fact = frame.candidates.get(frame.next).copied().filter(|&fact| {
                fact < self.newest || (fact == self.newest && need >= self.position)
            });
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
    let limit = guard.options.max_ground_steps();
    // The preconditions that each functor's facts can match.
    let mut users: Vec<Vec<(usize, usize)>> = vec![Vec::new(); facts.by_functor.len()];
    for (id, operator) in operators.iter().enumerate() {
        for (position, need) in operator.needs.iter().enumerate() {
            users[need.functor as usize].push((id, position));
        }
    }

    // An operator with no precondition has no variable either, since the strategy refuses a
    // parameter that no precondition binds. It is one step, which always applies.
    for (id, operator) in operators.iter().enumerate() {
        if operator.needs.is_empty() {
            guard.check()?;
            Join {
                facts,
                operator,
                operator_id: index(id),
                newest: 0,
                position: 0,
                limit,
                guard,
                found,
                values: Vec::new(),
                matched: Vec::new(),
                trail: Vec::new(),
            }
            .keep()?;
        }
    }
    add_effects(facts, operators, found);

    let mut newest = 0;
    while newest < facts.len() {
        for &(id, position) in &users[facts.functor_of(newest) as usize] {
            let operator = &operators[id];
            Join {
                facts,
                operator,
                operator_id: index(id),
                newest: index(newest),
                position,
                limit,
                guard,
                found,
                values: vec![UNBOUND; operator.slots.len()],
                matched: vec![UNBOUND; operator.needs.len()],
                trail: Vec::new(),
            }
            .run()?;
        }
        add_effects(facts, operators, found);
        newest += 1;
    }
    Ok(())
}

// Adds the effects of the steps found since the last call to the facts reached.
fn add_effects(facts: &mut Facts, operators: &[Operator], found: &mut Found) {
    for step in found.adds_at.len()..found.len() {
        let operator = &operators[found.operator[step] as usize];
        let at = found.adds.len();
        found.adds_at.push(at);
        for add in &operator.adds {
            let args = instantiate(add, found.values(step, operators));
            found.adds.push(facts.add(add.functor, args));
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
    let mut facts = Facts::default();
    for fact in initial_state.facts() {
        let functor = facts.functor(fact.functor(), fact.arity());
        let args = fact.args().iter().map(|c| facts.constant(c)).collect();
        facts.add(functor, args);
    }
    facts.start_count = facts.len();
    let operators: Vec<Operator> = schemas.iter().map(|s| facts.operator(s)).collect();
    let mut goal_slots = Vec::new();
    let goal_patterns: Vec<Pattern> = goal
        .conditions()
        .iter()
        .map(|condition| facts.pattern(condition, &mut goal_slots))
        .collect();

    let mut found = Found::default();
    let reached = reach(&mut facts, &operators, &mut found, guard);
    let ground_steps = found.len() as u64;
    let failure = |kind| SetupFailure { kind, ground_steps };
    reached.map_err(failure)?;

    // Step 3: each condition on its own must match a reached fact.
    let mut goal_matches: Vec<Vec<u32>> = Vec::with_capacity(goal_patterns.len());
    for pattern in &goal_patterns {
        let matching: Vec<u32> = facts.by_functor[pattern.functor as usize]
            .iter()
            .copied()
            .filter(|&fact| {
                let mut values = vec![UNBOUND; goal_slots.len()];
                let args = facts.args_of(fact as usize);
                bind(&pattern.args, args, &mut values, &mut Vec::new())
            })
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

    let alike = if detect_alike {
        Alike::detect(
            &facts,
            &operators,
            &goal_patterns,
            |schema| matches!(schemas[schema].cost(), ActionCost::Computed(_)),
            &mut steps,
            &changeable,
            &rank,
            guard,
        )
        .map_err(failure)?
    } else {
        Alike::none()
    };

    let conditions: Vec<Condition> = goal_patterns
        .into_iter()
        .zip(goal_matches)
        .map(|(pattern, matching)| {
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
                args: pattern.args,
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
        conditions,
        goal_slots: goal_slots.len(),
        conditions_of,
        needed_by,
        alike,
        ground_steps,
        constants: facts.constants,
    })
}

// Step 5 of setup, for one step.
fn price(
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

impl Problem {
    pub(super) fn ground(&self, step: &Step, schema: &OperatorSchema) -> GroundLists {
        // The same slots as `Facts::operator` gave the variables.
        let mut slots = Vec::new();
        let arguments = schema
            .parameters()
            .iter()
            .map(|parameter| {
                self.constant(step.values[slot(parameter, &mut slots)])
                    .clone()
            })
            .collect();
        let mut ground = |facts: &[Fact]| -> Vec<GroundFact> {
            facts
                .iter()
                .map(|fact| {
                    let args = fact.args().iter().map(|term| match term {
                        Term::Constant(constant) => constant.clone(),
                        Term::Variable(variable) => self
                            .constant(step.values[slot(variable, &mut slots)])
                            .clone(),
                    });
                    GroundFact::new(fact.functor(), args)
                        .expect("the functor of a valid fact is valid")
                })
                .collect()
        };
        GroundLists {
            arguments,
            preconditions: ground(schema.preconditions()),
            adds: ground(schema.plain_adds()),
            deletes: ground(schema.delete_list()),
            cost: Cost::new(step.cost).expect("the value of a valid cost is valid"),
        }
    }
}

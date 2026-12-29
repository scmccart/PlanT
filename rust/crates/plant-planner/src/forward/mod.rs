//! Forward progression: the search behind [`PlanningStrategy::Forward`] and
//! [`PlanningStrategy::ForwardFast`], as "Forward Progression" in `docs/designs/planner.md`
//! specifies it. [`setup`] lists the ground steps, [`estimate`] prices what is still to be done,
//! [`alike`] finds the interchangeable objects, and this module runs A* over the states.
//!
//! Every order in which something is tried is part of the contract that the ports share, because it
//! decides node counts.

mod alike;
mod estimate;
mod setup;
#[cfg(test)]
mod tests;

use std::cmp::{Ordering, Reverse};
use std::collections::{BinaryHeap, HashMap};
use std::rc::Rc;
use std::time::Instant;

use plant_fact_store::State;
use plant_unification::{Fact, Substitution, Term};

pub(crate) use estimate::Estimate;
use estimate::Estimator;
use setup::{Guard, Problem, Step, prepare};

use crate::cost::Cost;
use crate::goal::Goal;
use crate::options::PlannerOptions;
use crate::plan::{Plan, PlanStep};
use crate::planner::{
    PlanningDiagnostics, PlanningFailure, PlanningFailureKind, PlanningSuccess, RefusalReason,
    StrategyRefusal, compare_conditions,
};
use crate::schema::OperatorSchema;
use crate::schema_set::SchemaSet;

// The number of the next thing in a list. Every limit a host can set is far below this one, and a
// call that removed the limits would run out of memory first.
fn index(count: usize) -> u32 {
    u32::try_from(count).expect("a planning call holds fewer than 2^32 of anything")
}

// Adds two costs. A sum that passes the largest double is the largest double (design "Planning
// Strategies"), so no call fails on a step that no plan uses.
fn add_capped(a: f64, b: f64) -> f64 {
    (a + b).min(f64::MAX)
}

/// Lists of numbers, one list for each key, held end to end.
struct Csr {
    at: Vec<usize>,
    items: Vec<u32>,
}

impl Csr {
    /// `list` calls its argument with each key and item. It runs twice and must do the same both
    /// times.
    fn new(keys: usize, list: impl Fn(&mut dyn FnMut(u32, u32))) -> Self {
        let mut at = vec![0; keys + 1];
        list(&mut |key, _| at[key as usize + 1] += 1);
        for key in 0..keys {
            at[key + 1] += at[key];
        }
        let mut items = vec![0; at[keys]];
        let mut next = at.clone();
        list(&mut |key, item| {
            items[next[key as usize]] = item;
            next[key as usize] += 1;
        });
        Self { at, items }
    }

    fn of(&self, key: u32) -> &[u32] {
        &self.items[self.at[key as usize]..self.at[key as usize + 1]]
    }
}

/// Plans with forward progression, for a goal that does not already hold.
pub(crate) fn plan(
    initial_state: &State,
    schemas: &SchemaSet,
    goal: &Goal,
    options: &PlannerOptions,
    estimate: Estimate,
    start: Instant,
) -> Result<PlanningSuccess, PlanningFailure> {
    plan_with(initial_state, schemas, goal, options, estimate, start, true)
}

fn plan_with(
    initial_state: &State,
    schemas: &SchemaSet,
    goal: &Goal,
    options: &PlannerOptions,
    estimate: Estimate,
    start: Instant,
    detect_alike: bool,
) -> Result<PlanningSuccess, PlanningFailure> {
    let schemas = schemas.schemas();
    let guard = Guard { options, start };
    // What a failure before the first expansion reports: the start state is the closest one.
    let before_search = |kind, ground_steps| {
        let mut closest_goal_set: Vec<Fact> = goal
            .conditions()
            .iter()
            .filter(|condition| {
                initial_state
                    .matches_unordered(condition, &Substitution::EMPTY)
                    .next()
                    .is_none()
            })
            .cloned()
            .collect();
        closest_goal_set.sort_by(compare_conditions);
        PlanningFailure {
            kind,
            diagnostics: PlanningDiagnostics {
                nodes_expanded: 0,
                nodes_created: 0,
                ground_steps,
                elapsed: options.clock().now().duration_since(start),
                closest_goal_set,
                closest_partial_plan_length: 0,
                plan_length_bound_pruned: false,
            },
            ungrounded: None,
            refusal: None,
        }
    };

    if let Some(refusal) = refuse(schemas, options) {
        let mut failure = before_search(PlanningFailureKind::StrategyCannotHandleModel, 0);
        failure.refusal = Some(Box::new(refusal));
        return Err(failure);
    }
    let problem = prepare(initial_state, schemas, goal, guard, detect_alike)
        .map_err(|failure| before_search(failure.kind, failure.ground_steps))?;

    let mut search = Search::new(&problem, options);
    let outcome = search.run(estimate, guard);
    let elapsed = options.clock().now().duration_since(start);
    match outcome {
        Ok(node) => Ok(PlanningSuccess {
            diagnostics: search.diagnostics(elapsed, Vec::new(), search.nodes[node].length),
            plan: search.extract(node, schemas, goal),
        }),
        Err(kind) => {
            let mut closest_goal_set: Vec<Fact> = search
                .closest
                .missing
                .iter()
                .map(|&condition| goal.conditions()[condition].clone())
                .collect();
            closest_goal_set.sort_by(compare_conditions);
            Err(PlanningFailure {
                kind,
                diagnostics: search.diagnostics(elapsed, closest_goal_set, search.closest.length),
                ungrounded: None,
                refusal: None,
            })
        }
    }
}

// The first operator in registration order with a parameter that none of its preconditions
// mentions, and its first such parameter. Nothing would say which constants to try for it.
fn refuse(schemas: &[OperatorSchema], options: &PlannerOptions) -> Option<StrategyRefusal> {
    schemas.iter().find_map(|schema| {
        let parameter = schema.parameters().iter().find(|&parameter| {
            !schema
                .preconditions()
                .iter()
                .flat_map(Fact::args)
                .any(|term| matches!(term, Term::Variable(v) if v == parameter))
        })?;
        Some(StrategyRefusal {
            strategy: options.strategy().name(),
            operator: schema.name().to_string(),
            reason: RefusalReason::UnboundParameter {
                parameter: parameter.clone(),
            },
        })
    })
}

struct Node {
    state: usize,
    g: f64,
    h: f64,
    // Whether `h` has been worked out for this state, rather than carried over from the parent.
    settled: bool,
    length: usize,
    // The node and the step it was reached by. A link belongs to the node: a later route to the
    // parent's state does not change it.
    from: Option<(usize, usize)>,
}

// Queue order: smallest `g + h`, then smallest `h`, then the most recently created node.
#[derive(PartialEq)]
struct Entry {
    f: f64,
    h: f64,
    node: usize,
}

impl Eq for Entry {}

impl PartialOrd for Entry {
    fn partial_cmp(&self, other: &Self) -> Option<Ordering> {
        Some(self.cmp(other))
    }
}

impl Ord for Entry {
    fn cmp(&self, other: &Self) -> Ordering {
        self.f
            .total_cmp(&other.f)
            .then_with(|| self.h.total_cmp(&other.h))
            .then_with(|| other.node.cmp(&self.node))
    }
}

struct Route {
    g: f64,
    length: usize,
}

// The expanded state with the fewest goal conditions that no fact matches, or the start state.
struct Closest {
    missing: Vec<usize>,
    length: usize,
}

struct Search<'a> {
    problem: &'a Problem,
    options: &'a PlannerOptions,
    nodes: Vec<Node>,
    queue: BinaryHeap<Reverse<Entry>>,
    // The changeable facts of each state met, ascending.
    states: Vec<Rc<[u32]>>,
    state_ids: HashMap<Rc<[u32]>, usize>,
    // The routes to each state that no other known route is as good as.
    routes: Vec<Vec<Route>>,
    nodes_expanded: u64,
    plan_length_bound_pruned: bool,
    closest: Closest,
    // The facts of the state being looked at.
    holds: Vec<bool>,
}

impl<'a> Search<'a> {
    fn new(problem: &'a Problem, options: &'a PlannerOptions) -> Self {
        let mut search = Self {
            problem,
            options,
            nodes: Vec::new(),
            queue: BinaryHeap::new(),
            states: Vec::new(),
            state_ids: HashMap::new(),
            routes: Vec::new(),
            nodes_expanded: 0,
            plan_length_bound_pruned: false,
            closest: Closest {
                missing: Vec::new(),
                length: 0,
            },
            holds: vec![false; problem.fact_count],
        };
        let start = search.state_id(problem.start.clone());
        search.closest.missing = search.missing_conditions(start);
        search
    }

    // Runs until a goal state is popped, and gives its node, or until something stops it.
    fn run(&mut self, estimate: Estimate, guard: Guard) -> Result<usize, PlanningFailureKind> {
        let mut estimator = Estimator::new(self.problem, estimate);
        let start = self.state_id(self.problem.start.clone());
        self.push(Node {
            state: start,
            g: 0.0,
            h: 0.0,
            settled: false,
            length: 0,
            from: None,
        })?;

        loop {
            guard.check()?;
            let Some(Reverse(Entry { node: id, .. })) = self.queue.pop() else {
                return Err(PlanningFailureKind::SearchExhausted);
            };
            let node = &self.nodes[id];
            let (state, length) = (node.state, node.length);
            if self.is_beaten(node) {
                continue;
            }
            if !node.settled {
                let Some(worked_out) = estimator.of(&self.states[state]) else {
                    continue; // a dead end
                };
                let node = &mut self.nodes[id];
                let raised = worked_out > node.h;
                node.settled = true;
                node.h = match estimate {
                    Estimate::Max => node.h.max(worked_out),
                    Estimate::Sum => worked_out,
                };
                if raised {
                    self.enqueue(id);
                    continue;
                }
            }

            let missing = self.missing_conditions(state);
            if missing.is_empty() && self.is_goal(state, guard)? {
                return Ok(id);
            }
            if self.options.max_plan_length() == Some(length) {
                self.plan_length_bound_pruned = true;
                continue;
            }
            if self.options.max_iterations() == Some(self.nodes_expanded) {
                return Err(PlanningFailureKind::IterationLimitReached);
            }
            if self.nodes_expanded == 0 || missing.len() < self.closest.missing.len() {
                self.closest = Closest { missing, length };
            }
            self.nodes_expanded += 1;
            self.expand(id, guard)?;
        }
    }

    fn expand(&mut self, id: usize, guard: Guard) -> Result<(), PlanningFailureKind> {
        let problem = self.problem;
        let state = Rc::clone(&self.states[self.nodes[id].state]);
        let Node { g, h, length, .. } = self.nodes[id];
        let first = problem.alike.first_in_situation(&state);

        for position in self.applicable(&state) {
            let step = &problem.steps[position];
            if step.member.is_some_and(|member| !first[member as usize]) {
                continue;
            }
            guard.check()?;
            let child = Node {
                state: self.state_id(apply(&state, step)),
                g: add_capped(g, step.cost),
                h: (h - step.cost).max(0.0),
                settled: false,
                length: length + 1,
                from: Some((id, position)),
            };
            if self.has_route_as_good_as(&child) {
                continue;
            }
            self.push(child)?;
        }
        Ok(())
    }

    // The steps whose preconditions all hold in `state`, in step order.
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

    fn mark(&mut self, state: &[u32], value: bool) {
        for &fact in state {
            self.holds[fact as usize] = value;
        }
    }

    // The positions of the goal conditions that no fact of the state matches, each on its own.
    fn missing_conditions(&self, state: usize) -> Vec<usize> {
        let mut matched: Vec<bool> = self.problem.conditions.iter().map(|c| c.always).collect();
        for &fact in &*self.states[state] {
            for &condition in self.problem.conditions_of.of(fact) {
                matched[condition as usize] = true;
            }
        }
        (0..matched.len()).filter(|&c| !matched[c]).collect()
    }

    fn is_goal(&mut self, state: usize, guard: Guard) -> Result<bool, PlanningFailureKind> {
        let state = Rc::clone(&self.states[state]);
        self.mark(&state, true);
        let satisfied = self.problem.is_satisfied(&self.holds, guard);
        self.mark(&state, false);
        satisfied
    }

    fn state_id(&mut self, state: Vec<u32>) -> usize {
        let state: Rc<[u32]> = state.into();
        if let Some(&id) = self.state_ids.get(&state) {
            return id;
        }
        let id = self.states.len();
        self.states.push(Rc::clone(&state));
        self.state_ids.insert(state, id);
        self.routes.push(Vec::new());
        id
    }

    // Length counts only when a limit on it is set. Without one, a cheaper route is always better.
    fn is_as_good(&self, route: &Route, g: f64, length: usize) -> bool {
        route.g <= g && (self.options.max_plan_length().is_none() || route.length <= length)
    }

    fn has_route_as_good_as(&self, node: &Node) -> bool {
        self.routes[node.state]
            .iter()
            .any(|route| self.is_as_good(route, node.g, node.length))
    }

    // A queued node's own route stays on the list until another as good replaces it.
    #[allow(clippy::float_cmp)] // the route holds a copy of the node's own `g`.
    fn is_beaten(&self, node: &Node) -> bool {
        !self.routes[node.state]
            .iter()
            .any(|route| route.g == node.g && route.length == node.length)
    }

    // The push checkpoint, then the push. The caller has made sure that no known route is as good.
    fn push(&mut self, node: Node) -> Result<(), PlanningFailureKind> {
        if self.options.max_nodes_created() == Some(self.nodes.len() as u64) {
            return Err(PlanningFailureKind::NodeLimitReached);
        }
        let route = Route {
            g: node.g,
            length: node.length,
        };
        let mut routes = std::mem::take(&mut self.routes[node.state]);
        routes.retain(|known| !self.is_as_good(&route, known.g, known.length));
        routes.push(route);
        self.routes[node.state] = routes;
        self.nodes.push(node);
        self.enqueue(self.nodes.len() - 1);
        Ok(())
    }

    fn enqueue(&mut self, id: usize) {
        let node = &self.nodes[id];
        self.queue.push(Reverse(Entry {
            f: add_capped(node.g, node.h),
            h: node.h,
            node: id,
        }));
    }

    fn diagnostics(
        &self,
        elapsed: std::time::Duration,
        closest_goal_set: Vec<Fact>,
        closest_partial_plan_length: usize,
    ) -> PlanningDiagnostics {
        PlanningDiagnostics {
            nodes_expanded: self.nodes_expanded,
            nodes_created: self.nodes.len() as u64,
            ground_steps: self.problem.ground_steps,
            elapsed,
            closest_goal_set,
            closest_partial_plan_length,
            plan_length_bound_pruned: self.plan_length_bound_pruned,
        }
    }

    // Reads the plan back through the parent links.
    fn extract(&self, node: usize, schemas: &[OperatorSchema], goal: &Goal) -> Plan {
        let mut steps = Vec::with_capacity(self.nodes[node].length);
        let mut link = self.nodes[node].from;
        while let Some((parent, position)) = link {
            let step = &self.problem.steps[position];
            let schema = &schemas[step.schema];
            let ground = self.problem.ground(step, schema);
            steps.push(
                PlanStep::new(
                    schema.name(),
                    ground.arguments,
                    ground.preconditions,
                    ground.adds,
                    ground.deletes,
                    ground.cost,
                )
                .expect("the name of a valid schema is valid"),
            );
            link = self.nodes[parent].from;
        }
        steps.reverse();
        let total = Cost::new(self.nodes[node].g).expect("a capped sum of costs is a cost");
        Plan::new(steps, goal.clone(), total)
    }
}

// `(state − deletes) ∪ adds`. All three lists are ascending, and no delete is also an add.
fn apply(state: &[u32], step: &Step) -> Vec<u32> {
    let mut next = Vec::with_capacity(state.len() + step.adds.len());
    let mut adds = step.adds.iter().copied().peekable();
    for &fact in state {
        while let Some(add) = adds.next_if(|&add| add < fact) {
            next.push(add);
        }
        adds.next_if_eq(&fact);
        if step.deletes.binary_search(&fact).is_err() {
            next.push(fact);
        }
    }
    next.extend(adds);
    next
}

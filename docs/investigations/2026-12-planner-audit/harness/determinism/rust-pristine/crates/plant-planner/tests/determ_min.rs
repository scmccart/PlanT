//! Determinism audit (scratch only): plan one hand-written world given in WORLD and print the
//! whole observable outcome. Uses only the public API; no production code is changed.
//!
//! WORLD syntax, sections separated by `|`:
//!   init: p0(b) p0(c) p2(a)
//!   goal: p4(c) p3(?x)
//!   Name(?x) <cost> : <preconditions> > <adds> [> <deletes>]
#![allow(warnings, clippy::all, clippy::pedantic)]

use plant_fact_store::State;
use plant_planner::{ActionCost, Cost, Goal, OperatorSchema, PlannerOptions, SchemaSet};
use plant_unification::{Constant, Fact, GroundFact, Term, Variable};

fn atom(s: &str) -> (String, Vec<String>) {
    let s = s.trim();
    match s.find('(') {
        None => (s.to_string(), vec![]),
        Some(i) => (s[..i].to_string(), s[i + 1..s.len() - 1].split(',').map(|a| a.trim().to_string()).filter(|a| !a.is_empty()).collect()),
    }
}
fn term(a: &str) -> Term {
    if let Some(v) = a.strip_prefix('?') { Term::Variable(Variable::new(v).unwrap()) } else { Term::Constant(Constant::str(a).unwrap()) }
}
fn fact(s: &str) -> Fact { let (n, a) = atom(s); Fact::new(&n, a.iter().map(|x| term(x))).unwrap() }
fn gfact(s: &str) -> GroundFact { let (n, a) = atom(s); GroundFact::new(&n, a.iter().map(|x| Constant::str(x).unwrap())).unwrap() }
fn atoms(s: &str) -> Vec<&str> { s.split_whitespace().collect() }

#[test]
#[ignore]
fn world() {
    let w = std::env::var("WORLD").unwrap();
    let env = |k: &str| std::env::var(k).ok().and_then(|s| s.parse::<u64>().ok());
    let (mut init, mut goal, mut ops) = (vec![], vec![], vec![]);
    for sec in w.split('|') {
        let sec = sec.trim();
        if let Some(r) = sec.strip_prefix("init:") { init = atoms(r).into_iter().map(gfact).collect(); }
        else if let Some(r) = sec.strip_prefix("goal:") { goal = atoms(r).into_iter().map(fact).collect(); }
        else {
            let (head, body) = sec.split_once(':').unwrap();
            let mut h = head.split_whitespace();
            let (name, params) = atom(h.next().unwrap());
            let cost: f64 = h.next().unwrap().parse().unwrap();
            let mut parts = body.split('>');
            let pre: Vec<Fact> = atoms(parts.next().unwrap_or("")).into_iter().map(fact).collect();
            let add: Vec<Fact> = atoms(parts.next().unwrap_or("")).into_iter().map(fact).collect();
            let del: Vec<Fact> = atoms(parts.next().unwrap_or("")).into_iter().map(fact).collect();
            ops.push(OperatorSchema::new(&name, params.iter().map(|p| Variable::new(p.trim_start_matches('?')).unwrap()), pre, add, del).unwrap()
                .with_cost(ActionCost::Static(Cost::new(cost).unwrap())));
        }
    }
    let state = State::from_facts(init);
    let set = SchemaSet::create(ops).unwrap();
    let goal = Goal::of(goal);
    let mut o = PlannerOptions::default().with_max_iterations(env("MAXIT")).with_branch_over_tied_conditions(env("BRANCH") == Some(1));
    if let Some(l) = env("LEN") { o = o.with_max_plan_length(Some(l as usize)); }
    match plant_planner::plan(&state, &set, &goal, &o) {
        Ok(sol) => println!("OUT ok cost={} nodes={} plan=[{}]", sol.plan().total_cost().value(), sol.diagnostics().nodes_expanded(),
            sol.plan().steps().iter().map(|x| x.to_string()).collect::<Vec<_>>().join("; ")),
        Err(e) => println!("OUT FAIL {:?} nodes={} closest=[{}] partial_len={}", e.kind(), e.diagnostics().nodes_expanded(),
            e.diagnostics().closest_goal_set().iter().map(|x| x.to_string()).collect::<Vec<_>>().join(", "), e.diagnostics().closest_partial_plan_length()),
    }
}

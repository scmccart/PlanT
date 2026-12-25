//! Independent audit harness (2026-12-24 soundness audit). NOT derived from
//! `tests/differential_fuzz.rs`: own world model, own generator, own plan checker.
//!
//! The checker never calls `Plan::validate` / `Plan::simulate` and never trusts a step's stored
//! precondition/add/delete lists: it re-instantiates the named schema from the step's reported
//! arguments (recovering non-parameter variables by matching the schema's own precondition
//! patterns against the reported preconditions, then *verifying* every reported list is exactly
//! that instance) and applies `result = (state - deletes) U adds` on its own `BTreeSet` state.
#![allow(dead_code, missing_docs, clippy::all, clippy::pedantic)]

use std::collections::{BTreeMap, BTreeSet};
use std::fmt::Write as _;
use std::sync::Arc;

use plant_fact_store::{CandidateOrdering, State};
use plant_planner::{
    ActionCost, Cost, Goal, OperatorSchema, PlannerOptions, PlanningFailure, PlanningSuccess,
    SchemaSet, plan,
};
use plant_unification::{Constant, Fact, GroundFact, Term, Variable};

// ------------------------------------------------------------------ PRNG (splitmix64)

pub struct Rng(u64);

impl Rng {
    pub fn new(seed: u64) -> Self {
        Rng(seed.wrapping_mul(0xA24B_AED4_963E_E407).wrapping_add(0x9FB2_1C65_1E98_DF25))
    }
    pub fn next(&mut self) -> u64 {
        self.0 = self.0.wrapping_add(0x9E37_79B9_7F4A_7C15);
        let mut z = self.0;
        z = (z ^ (z >> 30)).wrapping_mul(0xBF58_476D_1CE4_E5B9);
        z = (z ^ (z >> 27)).wrapping_mul(0x94D0_49BB_1331_11EB);
        z ^ (z >> 31)
    }
    /// inclusive range
    pub fn range(&mut self, lo: usize, hi: usize) -> usize {
        lo + (self.next() % ((hi - lo + 1) as u64)) as usize
    }
    pub fn chance(&mut self, p: f64) -> bool {
        ((self.next() >> 11) as f64) / ((1u64 << 53) as f64) < p
    }
    pub fn pick<'a, T>(&mut self, xs: &'a [T]) -> &'a T {
        &xs[self.range(0, xs.len() - 1)]
    }
    pub fn weighted(&mut self, weights: &[u32]) -> usize {
        let total: u32 = weights.iter().sum();
        let mut r = (self.next() % u64::from(total)) as u32;
        for (i, w) in weights.iter().enumerate() {
            if r < *w {
                return i;
            }
            r -= *w;
        }
        weights.len() - 1
    }
}

// ------------------------------------------------------------------ world model

#[derive(Clone, Debug, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub enum Arg {
    C(String),
    V(String),
}

#[derive(Clone, Debug, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct Atom {
    pub pred: String,
    pub args: Vec<Arg>,
}

pub type GAtom = (String, Vec<String>);
pub type Bind = BTreeMap<String, String>;

#[derive(Clone, Debug, PartialEq)]
pub struct Sch {
    pub name: String,
    pub params: Vec<String>,
    pub pre: Vec<Atom>,
    pub add: Vec<Atom>,
    pub del: Vec<Atom>,
    pub cost: f64,
    /// register the cost as `ActionCost::Computed` (a closure returning `cost`) instead of Static
    pub computed: bool,
}

#[derive(Clone, Debug, PartialEq)]
pub struct World {
    pub schemas: Vec<Sch>,
    pub init: BTreeSet<GAtom>,
    pub goal: Vec<Atom>,
    pub max_len: Option<usize>,
}

impl Atom {
    pub fn vars(&self) -> impl Iterator<Item = &String> {
        self.args.iter().filter_map(|a| match a {
            Arg::V(v) => Some(v),
            Arg::C(_) => None,
        })
    }
    pub fn inst(&self, b: &Bind) -> Option<GAtom> {
        let mut out = Vec::with_capacity(self.args.len());
        for a in &self.args {
            match a {
                Arg::C(c) => out.push(c.clone()),
                Arg::V(v) => out.push(b.get(v)?.clone()),
            }
        }
        Some((self.pred.clone(), out))
    }
    /// one-way match of this pattern against a ground atom, extending `b`
    pub fn matches(&self, g: &GAtom, b: &Bind) -> Option<Bind> {
        if self.pred != g.0 || self.args.len() != g.1.len() {
            return None;
        }
        let mut b = b.clone();
        for (a, c) in self.args.iter().zip(&g.1) {
            match a {
                Arg::C(k) => {
                    if k != c {
                        return None;
                    }
                }
                Arg::V(v) => match b.get(v) {
                    Some(prev) => {
                        if prev != c {
                            return None;
                        }
                    }
                    None => {
                        b.insert(v.clone(), c.clone());
                    }
                },
            }
        }
        Some(b)
    }
}

/// every binding (extending `b`) under which all `pats` are in `state` — plain backtracking
pub fn all_matches(pats: &[Atom], state: &BTreeSet<GAtom>, b: &Bind, cap: usize, out: &mut Vec<Bind>) {
    if out.len() >= cap {
        return;
    }
    let Some((first, rest)) = pats.split_first() else {
        out.push(b.clone());
        return;
    };
    for g in state {
        if let Some(b2) = first.matches(g, b) {
            all_matches(rest, state, &b2, cap, out);
            if out.len() >= cap {
                return;
            }
        }
    }
}

pub fn conj_holds(pats: &[Atom], state: &BTreeSet<GAtom>) -> bool {
    let mut out = Vec::new();
    all_matches(pats, state, &Bind::new(), 1, &mut out);
    !out.is_empty()
}

// ------------------------------------------------------------------ text form (print + parse)

pub fn atom_text(a: &Atom) -> String {
    if a.args.is_empty() {
        return a.pred.clone();
    }
    let args: Vec<String> = a
        .args
        .iter()
        .map(|x| match x {
            Arg::C(c) => c.clone(),
            Arg::V(v) => format!("?{v}"),
        })
        .collect();
    format!("{}({})", a.pred, args.join(","))
}

pub fn gatom_text(g: &GAtom) -> String {
    if g.1.is_empty() {
        g.0.clone()
    } else {
        format!("{}({})", g.0, g.1.join(","))
    }
}

pub fn parse_atom(s: &str) -> Atom {
    let s = s.trim();
    match s.find('(') {
        None => Atom { pred: s.to_string(), args: vec![] },
        Some(i) => {
            let pred = s[..i].to_string();
            let inner = s[i + 1..].trim_end_matches(')');
            let args = inner
                .split(',')
                .map(str::trim)
                .filter(|t| !t.is_empty())
                .map(|t| match t.strip_prefix('?') {
                    Some(v) => Arg::V(v.to_string()),
                    None => Arg::C(t.to_string()),
                })
                .collect();
            Atom { pred, args }
        }
    }
}

fn parse_atoms(s: &str) -> Vec<Atom> {
    s.split_whitespace().map(parse_atom).collect()
}

fn section<'a>(line: &'a str, key: &str) -> &'a str {
    let tag = format!("{key}[");
    let Some(start) = line.find(&tag) else { return "" };
    let rest = &line[start + tag.len()..];
    let end = rest.find(']').expect("unterminated section");
    &rest[..end]
}

impl World {
    /// ```text
    /// init p(a,b) q(a)
    /// op Name(?x,?y) cost=2 pre[p(?x,?y) q(?z)] add[r(?x)] del[q(?z)]
    /// goal p(?x,a) q(b)
    /// maxlen 8
    /// ```
    pub fn parse(text: &str) -> World {
        let mut w = World { schemas: vec![], init: BTreeSet::new(), goal: vec![], max_len: None };
        for line in text.lines() {
            let line = line.trim();
            if line.is_empty() || line.starts_with('#') {
                continue;
            }
            let (head, rest) = line.split_once(char::is_whitespace).unwrap_or((line, ""));
            match head {
                "init" => {
                    for a in parse_atoms(rest) {
                        w.init.insert(a.inst(&Bind::new()).expect("init facts are ground"));
                    }
                }
                "goal" => w.goal.extend(parse_atoms(rest)),
                "maxlen" => w.max_len = Some(rest.trim().parse().unwrap()),
                "op" => {
                    let sig_end = rest.find(char::is_whitespace).unwrap_or(rest.len());
                    let sig = parse_atom(&rest[..sig_end]);
                    let params = sig.vars().cloned().collect();
                    let tail = &rest[sig_end..];
                    let mut cost = 1.0;
                    let mut computed = false;
                    for tok in tail.split_whitespace() {
                        if let Some(c) = tok.strip_prefix("cost=") {
                            cost = c.parse().unwrap();
                        }
                        if let Some(c) = tok.strip_prefix("ccost=") {
                            cost = c.parse().unwrap();
                            computed = true;
                        }
                    }
                    w.schemas.push(Sch {
                        name: sig.pred,
                        params,
                        pre: parse_atoms(section(tail, "pre")),
                        add: parse_atoms(section(tail, "add")),
                        del: parse_atoms(section(tail, "del")),
                        cost,
                        computed,
                    });
                }
                other => panic!("unknown world line kind {other:?}"),
            }
        }
        w
    }

    pub fn text(&self) -> String {
        let mut s = String::new();
        let init: Vec<String> = self.init.iter().map(gatom_text).collect();
        let _ = writeln!(s, "init {}", init.join(" "));
        for sch in &self.schemas {
            let params: Vec<String> = sch.params.iter().map(|p| format!("?{p}")).collect();
            let j = |v: &Vec<Atom>| v.iter().map(atom_text).collect::<Vec<_>>().join(" ");
            let _ = writeln!(
                s,
                "op {}({}) {}={} pre[{}] add[{}] del[{}]",
                sch.name,
                params.join(","),
                if sch.computed { "ccost" } else { "cost" },
                sch.cost,
                j(&sch.pre),
                j(&sch.add),
                j(&sch.del)
            );
        }
        let goal: Vec<String> = self.goal.iter().map(atom_text).collect();
        let _ = writeln!(s, "goal {}", goal.join(" "));
        if let Some(m) = self.max_len {
            let _ = writeln!(s, "maxlen {m}");
        }
        s
    }
}

// ------------------------------------------------------------------ PlanT construction

pub fn to_fact(a: &Atom) -> Fact {
    Fact::new(
        &a.pred,
        a.args.iter().map(|x| match x {
            Arg::C(c) => Term::Constant(Constant::str(c).unwrap()),
            Arg::V(v) => Term::Variable(Variable::new(v).unwrap()),
        }),
    )
    .unwrap()
}

pub fn to_gfact(g: &GAtom) -> GroundFact {
    GroundFact::new(&g.0, g.1.iter().map(|c| Constant::str(c).unwrap())).unwrap()
}

pub fn from_gfact(g: &GroundFact) -> GAtom {
    (
        g.functor().to_string(),
        g.args().iter().map(const_text).collect(),
    )
}

pub fn const_text(c: &Constant) -> String {
    match c {
        Constant::Str(s) => s.to_string(),
        other => format!("<non-str {other:?}>"),
    }
}

pub fn build_schemas(w: &World) -> Result<SchemaSet, String> {
    let mut out = Vec::new();
    for s in &w.schemas {
        let mut sch = OperatorSchema::new(
            &s.name,
            s.params.iter().map(|p| Variable::new(p).unwrap()),
            s.pre.iter().map(to_fact),
            s.add.iter().map(to_fact),
            s.del.iter().map(to_fact),
        )
        .map_err(|e| format!("{e:?}"))?;
        let cost = Cost::new(s.cost).unwrap();
        sch = if s.computed {
            sch.with_cost(ActionCost::Computed(Arc::new(move |_, _| cost)))
        } else {
            sch.with_cost(ActionCost::Static(cost))
        };
        out.push(sch);
    }
    SchemaSet::create(out).map_err(|e| format!("{e}"))
}

pub fn build_state(w: &World) -> State {
    State::from_facts(w.init.iter().map(to_gfact))
}

pub fn build_goal(w: &World, perm: Option<&[usize]>) -> Goal {
    match perm {
        None => Goal::of(w.goal.iter().map(to_fact)),
        Some(p) => Goal::of(p.iter().map(|&i| to_fact(&w.goal[i]))),
    }
}

/// A total, content-only order over ground facts (functor, arity, then argument text).
pub fn total_ordering() -> CandidateOrdering {
    CandidateOrdering::new(|a: &GroundFact, b: &GroundFact| {
        a.functor()
            .cmp(b.functor())
            .then_with(|| a.arity().cmp(&b.arity()))
            .then_with(|| {
                let ka: Vec<String> = a.args().iter().map(const_text).collect();
                let kb: Vec<String> = b.args().iter().map(const_text).collect();
                ka.cmp(&kb)
            })
    })
}

// ------------------------------------------------------------------ running the planner

#[derive(Clone, Debug, PartialEq)]
pub struct RStep {
    pub name: String,
    pub args: Vec<String>,
    pub pre: Vec<GAtom>,
    pub add: Vec<GAtom>,
    pub del: Vec<GAtom>,
    pub cost: f64,
}

#[derive(Clone, Debug, PartialEq)]
pub enum Outcome {
    Plan { steps: Vec<RStep>, total: f64 },
    Fail { kind: String, ungrounded: Option<(String, String)>, closest: Vec<String>, closest_len: usize, pruned: bool },
    Panic(String),
}

#[derive(Clone, Debug, PartialEq)]
pub struct Run {
    pub outcome: Outcome,
    pub nodes: u64,
    /// What the REPOSITORY's own `Plan::validate` + `Plan::simulate` say about a returned plan.
    /// Never used as the oracle; recorded only to compare the two checkers (target "plan validity").
    pub repo_valid: Option<bool>,
}

pub fn strip_generation(f: &Fact) -> String {
    let args: Vec<String> = f
        .args()
        .iter()
        .map(|t| match t {
            Term::Constant(c) => const_text(c),
            Term::Variable(v) => format!("?{}", v.name()),
        })
        .collect();
    format!("{}({})", f.functor(), args.join(","))
}

pub fn convert(result: Result<PlanningSuccess, PlanningFailure>) -> Run {
    match result {
        Ok(success) => {
            let steps = success
                .plan()
                .steps()
                .iter()
                .map(|s| RStep {
                    name: s.schema_name().to_string(),
                    args: s.arguments().iter().map(const_text).collect(),
                    pre: s.preconditions().iter().map(from_gfact).collect(),
                    add: s.add_list().iter().map(from_gfact).collect(),
                    del: s.delete_list().iter().map(from_gfact).collect(),
                    cost: s.cost().value(),
                })
                .collect();
            Run {
                outcome: Outcome::Plan { steps, total: success.plan().total_cost().value() },
                nodes: success.diagnostics().nodes_expanded(),
                repo_valid: None,
            }
        }
        Err(failure) => Run {
            outcome: Outcome::Fail {
                kind: format!("{:?}", failure.kind()),
                ungrounded: failure
                    .ungrounded()
                    .map(|u| (u.schema_name().to_string(), u.offending_symbol().to_string())),
                closest: failure.diagnostics().closest_goal_set().iter().map(strip_generation).collect(),
                closest_len: failure.diagnostics().closest_partial_plan_length(),
                pruned: failure.diagnostics().plan_length_bound_pruned(),
            },
            nodes: failure.diagnostics().nodes_expanded(),
            repo_valid: None,
        },
    }
}

#[derive(Clone, Copy, Debug)]
pub struct Cfg {
    pub branch: bool,
    pub total_order: bool,
    pub max_iter: u64,
}

pub fn options(w: &World, cfg: Cfg) -> PlannerOptions {
    let mut o = PlannerOptions::default()
        .with_max_iterations(Some(cfg.max_iter))
        .with_max_plan_length(w.max_len)
        .with_branch_over_tied_conditions(cfg.branch);
    if cfg.total_order {
        o = o.with_candidate_ordering(Some(total_ordering()));
    }
    o
}

/// Runs the planner, turning a panic (e.g. the rule-4 `debug_assert!`) into `Outcome::Panic`.
pub fn run_with(state: &State, schemas: &SchemaSet, goal: &Goal, opts: &PlannerOptions) -> Run {
    let result = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| plan(state, schemas, goal, opts)));
    match result {
        Ok(r) => {
            let repo_valid = r.as_ref().ok().map(|s| s.plan().validate(state).is_valid() && s.plan().simulate(state).is_ok());
            let mut run = convert(r);
            run.repo_valid = repo_valid;
            run
        }
        Err(payload) => {
            let msg = payload
                .downcast_ref::<String>()
                .cloned()
                .or_else(|| payload.downcast_ref::<&str>().map(|s| (*s).to_string()))
                .unwrap_or_else(|| "<non-string panic>".into());
            Run { outcome: Outcome::Panic(msg), nodes: 0, repo_valid: None }
        }
    }
}

pub fn run_world(w: &World, cfg: Cfg) -> Result<Run, String> {
    let schemas = build_schemas(w)?;
    let state = build_state(w);
    let goal = build_goal(w, None);
    Ok(run_with(&state, &schemas, &goal, &options(w, cfg)))
}

// ------------------------------------------------------------------ the independent oracle

/// Checks a returned plan against the world using only this file's own semantics.
/// Returns `Err(description)` for any violation.
pub fn check_plan(w: &World, steps: &[RStep], total: f64) -> Result<(), String> {
    let mut state = w.init.clone();
    let mut cost_sum = 0.0f64;
    let mut reported_sum = 0.0f64;
    if let Some(m) = w.max_len {
        if steps.len() > m {
            return Err(format!("plan has {} steps, over maxPlanLength {m}", steps.len()));
        }
    }
    for (i, step) in steps.iter().enumerate() {
        let candidates: Vec<&Sch> = w
            .schemas
            .iter()
            .filter(|s| s.name == step.name && s.params.len() == step.args.len())
            .collect();
        let [sch] = candidates.as_slice() else {
            return Err(format!("step {i}: no unique schema {}/{}", step.name, step.args.len()));
        };
        // parameters <- reported arguments
        let mut b = Bind::new();
        for (p, a) in sch.params.iter().zip(&step.args) {
            if a.starts_with("<non-str") {
                return Err(format!("step {i}: fabricated constant {a}"));
            }
            if let Some(prev) = b.insert(p.clone(), a.clone()) {
                if &prev != a {
                    return Err(format!("step {i}: parameter ?{p} given two values {prev} and {a}"));
                }
            }
        }
        // non-parameter variables: recovered from the schema's own precondition patterns matched
        // against the reported preconditions, which must be an instance of them.
        if sch.pre.len() != step.pre.len() {
            return Err(format!("step {i}: reported {} preconditions, schema has {}", step.pre.len(), sch.pre.len()));
        }
        for (pat, got) in sch.pre.iter().zip(&step.pre) {
            b = pat.matches(got, &b).ok_or_else(|| {
                format!("step {i} {}: reported precondition {} is not an instance of {} under {b:?}", step.name, gatom_text(got), atom_text(pat))
            })?;
        }
        let inst_all = |pats: &[Atom], what: &str| -> Result<Vec<GAtom>, String> {
            pats.iter()
                .map(|p| p.inst(&b).ok_or_else(|| format!("step {i} {}: {what} {} has an unbound variable under {b:?}", step.name, atom_text(p))))
                .collect()
        };
        let pre = inst_all(&sch.pre, "precondition")?;
        let add = inst_all(&sch.add, "add effect")?;
        let del = inst_all(&sch.del, "delete effect")?;
        if add != step.add {
            return Err(format!("step {i} {}: reported add list {:?} is not the schema's instance {:?}", step.name, step.add, add));
        }
        if del != step.del {
            return Err(format!("step {i} {}: reported delete list {:?} is not the schema's instance {:?}", step.name, step.del, del));
        }
        // apply, on our own state
        for p in &pre {
            if !state.contains(p) {
                return Err(format!(
                    "step {i} {}({}): precondition {} does not hold; state = {{{}}}",
                    step.name,
                    step.args.join(","),
                    gatom_text(p),
                    state.iter().map(gatom_text).collect::<Vec<_>>().join(" ")
                ));
            }
        }
        for d in &del {
            state.remove(d);
        }
        for a in add {
            state.insert(a);
        }
        if step.cost != sch.cost {
            return Err(format!("step {i} {}: reported cost {} but schema cost is {}", step.name, step.cost, sch.cost));
        }
        cost_sum += sch.cost;
        reported_sum += step.cost;
    }
    if !conj_holds(&w.goal, &state) {
        return Err(format!(
            "goal does not hold in the final state {{{}}}",
            state.iter().map(gatom_text).collect::<Vec<_>>().join(" ")
        ));
    }
    if total != reported_sum || total != cost_sum {
        return Err(format!("total cost {total} != sum of step costs {reported_sum} / schema costs {cost_sum}"));
    }
    Ok(())
}

/// `Ok(())` when the run is a failure value or a plan the oracle accepts.
pub fn verdict(w: &World, run: &Run) -> Result<(), String> {
    match &run.outcome {
        Outcome::Plan { steps, total } => check_plan(w, steps, *total),
        Outcome::Fail { .. } => Ok(()),
        Outcome::Panic(msg) => Err(format!("PANIC: {msg}")),
    }
}

pub fn plan_text(run: &Run) -> String {
    match &run.outcome {
        Outcome::Plan { steps, total } => format!(
            "PLAN cost {total} nodes {}: {}",
            run.nodes,
            steps.iter().map(|s| format!("{}({})", s.name, s.args.join(","))).collect::<Vec<_>>().join(", ")
        ),
        Outcome::Fail { kind, ungrounded, .. } => format!("FAIL {kind} {ungrounded:?} nodes {}", run.nodes),
        Outcome::Panic(m) => format!("PANIC {m}"),
    }
}

// ------------------------------------------------------------------ generator

pub const CONSTS: [&str; 6] = ["a", "b", "c", "d", "e", "f"];
/// goal variables deliberately reuse schema variable names (capture bait)
pub const VARS: [&str; 5] = ["x", "y", "z", "u", "v"];

struct Sig {
    preds: Vec<(String, usize)>,
    nconst: usize,
}

fn gen_atom(rng: &mut Rng, sig: &Sig, pool: &[&str], pv: f64) -> Atom {
    let (pred, arity) = rng.pick(&sig.preds).clone();
    let mut args = Vec::with_capacity(arity);
    if arity >= 2 && !pool.is_empty() && rng.chance(0.22) {
        // repeated variable in one fact: p(?x,?x) / p(?x,?x,?x) / p(?x,c,?x)
        let v = (*rng.pick(pool)).to_string();
        for k in 0..arity {
            if arity == 3 && k == 1 && rng.chance(0.4) {
                args.push(Arg::C(CONSTS[rng.range(0, sig.nconst - 1)].to_string()));
            } else {
                args.push(Arg::V(v.clone()));
            }
        }
    } else {
        for _ in 0..arity {
            if !pool.is_empty() && rng.chance(pv) {
                args.push(Arg::V((*rng.pick(pool)).to_string()));
            } else {
                args.push(Arg::C(CONSTS[rng.range(0, sig.nconst - 1)].to_string()));
            }
        }
    }
    Atom { pred, args }
}

fn rand_const(rng: &mut Rng, nconst: usize) -> Arg {
    Arg::C(CONSTS[rng.range(0, nconst - 1)].to_string())
}

/// Makes (pre, add, del) a legal schema: rewrites delete-only variables (unbindable, ADR-0005),
/// picks which precondition variables are parameters and which stay non-parameter ("hidden"),
/// shuffles parameter order, picks a cost.
fn finish_schema(rng: &mut Rng, name: String, pre: Vec<Atom>, add: Vec<Atom>, mut del: Vec<Atom>, nconst: usize) -> Sch {
    let pre_vars: BTreeSet<String> = pre.iter().flat_map(|a| a.vars().cloned()).collect();
    let add_vars: BTreeSet<String> = add.iter().flat_map(|a| a.vars().cloned()).collect();
    let usable: Vec<String> = pre_vars.union(&add_vars).cloned().collect();
    for d in &mut del {
        for a in &mut d.args {
            if let Arg::V(v) = a {
                if !usable.contains(v) {
                    *a = if usable.is_empty() { rand_const(rng, nconst) } else { Arg::V(rng.pick(&usable).clone()) };
                }
            }
        }
    }
    let mut params: Vec<String> = Vec::new();
    for v in &usable {
        let add_only = add_vars.contains(v) && !pre_vars.contains(v);
        // precondition variables are left as non-parameters ("hidden") 40% of the time
        if add_only || rng.chance(0.6) {
            params.push(v.clone());
        }
    }
    for i in (1..params.len()).rev() {
        let j = rng.range(0, i);
        params.swap(i, j);
    }
    let cost = if rng.chance(0.5) { 1.0 } else { [0.0, 1.0, 2.0, 3.0, 2.5][rng.weighted(&[6, 30, 30, 24, 10])] };
    Sch { name, params, pre, add, del, cost, computed: rng.chance(0.15) }
}

fn gen_schema(rng: &mut Rng, idx: usize, sig: &Sig) -> Sch {
    let pool_n = rng.range(1, 4);
    let pool: Vec<&str> = VARS[..pool_n].to_vec();
    let pv = [0.45, 0.7, 0.9][rng.range(0, 2)];
    let n_pre = rng.weighted(&[15, 40, 30, 15]);
    let n_add = 1 + rng.weighted(&[50, 35, 15]);
    let n_del = rng.weighted(&[25, 45, 30]);
    let pre: Vec<Atom> = (0..n_pre).map(|_| gen_atom(rng, sig, &pool, pv)).collect();
    let add: Vec<Atom> = (0..n_add).map(|_| gen_atom(rng, sig, &pool, pv)).collect();
    let mut del: Vec<Atom> = Vec::new();
    for _ in 0..n_del {
        let mode = rng.weighted(&[28, 30, 24, 18]);
        let atom = match mode {
            0 => rng.pick(&add).clone(), // delete and re-add the very same fact
            1 if !pre.is_empty() => rng.pick(&pre).clone(), // consume a precondition
            2 => {
                // same predicate as an add/precondition, fresh arguments: merely unifiable
                let src = if !pre.is_empty() && rng.chance(0.5) { rng.pick(&pre) } else { rng.pick(&add) };
                let pred = src.pred.clone();
                let args = (0..src.args.len())
                    .map(|_| if rng.chance(pv) { Arg::V((*rng.pick(&pool)).to_string()) } else { rand_const(rng, sig.nconst) })
                    .collect();
                Atom { pred, args }
            }
            _ => gen_atom(rng, sig, &pool, pv),
        };
        del.push(atom);
    }
    finish_schema(rng, format!("S{idx}"), pre, add, del, sig.nconst)
}

fn random_ground(rng: &mut Rng, sig: &Sig) -> GAtom {
    let (pred, arity) = rng.pick(&sig.preds).clone();
    let same = arity >= 2 && rng.chance(0.3);
    let c0 = CONSTS[rng.range(0, sig.nconst - 1)].to_string();
    let args = (0..arity)
        .map(|_| if same { c0.clone() } else { CONSTS[rng.range(0, sig.nconst - 1)].to_string() })
        .collect();
    (pred, args)
}

/// A staged domain: `T_i` turns stage `q{i-1}` facts into stage `q{i}` facts, optionally
/// consuming its input, a resource, or deleting something merely unifiable with what another
/// step needs. Long plans and several instances of one schema fall out of goals that name a
/// late stage for more than one object, or a late stage plus a consumed earlier one.
fn gen_chain(rng: &mut Rng, nconst: usize) -> (Sig, Vec<Sch>, BTreeSet<GAtom>) {
    let k = rng.range(2, 6);
    let mut preds: Vec<(String, usize)> = (0..=k).map(|i| (format!("q{i}"), 1 + rng.weighted(&[55, 35, 10]))).collect();
    let res_arity = rng.range(0, 1);
    let has_res = rng.chance(0.65);
    if has_res {
        preds.push(("r".to_string(), res_arity));
    }
    let sig = Sig { preds: preds.clone(), nconst };
    let pool = ["x", "y", "z"];
    let stage_atom = |rng: &mut Rng, i: usize, from: &[String], fresh: f64| -> Atom {
        let (pred, arity) = preds[i].clone();
        if arity >= 2 && rng.chance(0.15) {
            let v = if from.is_empty() { (*rng.pick(&pool)).to_string() } else { rng.pick(from).clone() };
            return Atom { pred, args: vec![Arg::V(v); arity] };
        }
        let args = (0..arity)
            .map(|_| {
                if !from.is_empty() && !rng.chance(fresh) {
                    Arg::V(rng.pick(from).clone())
                } else if rng.chance(0.9) {
                    Arg::V((*rng.pick(&pool)).to_string())
                } else {
                    rand_const(rng, nconst)
                }
            })
            .collect();
        Atom { pred, args }
    };
    let res_atom = |rng: &mut Rng, from: &[String]| -> Atom {
        let args = (0..res_arity)
            .map(|_| if !from.is_empty() && rng.chance(0.6) { Arg::V(rng.pick(from).clone()) } else if rng.chance(0.5) { Arg::V("u".to_string()) } else { rand_const(rng, nconst) })
            .collect();
        Atom { pred: "r".to_string(), args }
    };
    let mut schemas = Vec::new();
    for i in 1..=k {
        let input = stage_atom(rng, i - 1, &[], 1.0);
        let in_vars: Vec<String> = input.vars().cloned().collect();
        let output = stage_atom(rng, i, &in_vars, 0.2);
        let mut pre = vec![input.clone()];
        let mut add = vec![output.clone()];
        let mut del = Vec::new();
        let res = res_atom(rng, &in_vars);
        if has_res && rng.chance(0.45) {
            pre.push(res.clone());
            if rng.chance(0.6) {
                del.push(res.clone());
            }
        }
        if rng.chance(0.2) && i >= 2 {
            // a second input from an earlier stage (joins two chains; shared variables)
            let j = rng.range(0, i - 1);
            pre.push(stage_atom(rng, j, &in_vars, 0.4));
        }
        if rng.chance(0.3) {
            // a second effect: another stage's fact (step-reuse opportunities) or the input re-added
            if rng.chance(0.4) {
                add.push(input.clone());
            } else {
                let j = rng.range(0, i);
                add.push(stage_atom(rng, j, &in_vars, 0.3));
            }
        }
        match rng.weighted(&[35, 30, 20, 15]) {
            0 => del.push(input.clone()), // consume the input
            1 => {}
            2 => {
                // delete something merely unifiable with a stage fact, through a hidden variable
                let j = rng.range(0, k);
                let mut extra = stage_atom(rng, j, &[], 1.0);
                for a in &mut extra.args {
                    if rng.chance(0.5) {
                        *a = Arg::V("v".to_string());
                    }
                }
                if rng.chance(0.6) {
                    pre.push(extra.clone());
                }
                del.push(extra);
            }
            _ => del.push(output.clone()), // delete and re-add the output
        }
        schemas.push(finish_schema(rng, format!("T{i}"), pre, add, del, nconst));
    }
    if has_res && rng.chance(0.75) {
        let pre = if rng.chance(0.5) { vec![] } else { vec![stage_atom(rng, 0, &[], 1.0)] };
        let from: Vec<String> = pre.iter().flat_map(|a| a.vars().cloned()).collect();
        let add = vec![res_atom(rng, &from)];
        schemas.push(finish_schema(rng, "Refill".to_string(), pre, add, vec![], nconst));
    }
    for n in 0..rng.weighted(&[50, 35, 15]) {
        let mut s = gen_schema(rng, n, &sig);
        s.name = format!("N{n}");
        schemas.push(s);
    }
    // registration order is part of the search's push order: shuffle it
    for i in (1..schemas.len()).rev() {
        let j = rng.range(0, i);
        schemas.swap(i, j);
    }
    let mut init = BTreeSet::new();
    for _ in 0..rng.range(1, 3) {
        let (pred, arity) = preds[0].clone();
        init.insert((pred, (0..arity).map(|_| CONSTS[rng.range(0, nconst - 1)].to_string()).collect()));
    }
    // make sure the first stage can actually fire, for one to three objects
    if let Some(t1) = schemas.iter().find(|s| s.name == "T1") {
        for _ in 0..rng.range(1, 3) {
            let mut b = Bind::new();
            for v in VARS {
                b.insert(v.to_string(), CONSTS[rng.range(0, nconst - 1)].to_string());
            }
            for p in &t1.pre {
                init.insert(p.inst(&b).unwrap());
            }
        }
    }
    if has_res && rng.chance(0.7) {
        for _ in 0..rng.range(1, 2) {
            init.insert(("r".to_string(), (0..res_arity).map(|_| CONSTS[rng.range(0, nconst - 1)].to_string()).collect()));
        }
    }
    for _ in 0..rng.weighted(&[70, 22, 8]) {
        init.insert(random_ground(rng, &sig));
    }
    (sig, schemas, init)
}

fn gen_random_domain(rng: &mut Rng, nconst: usize) -> (Sig, Vec<Sch>, BTreeSet<GAtom>) {
    let n_pred = rng.range(2, 5);
    let preds: Vec<(String, usize)> = (0..n_pred).map(|i| (format!("p{i}"), rng.weighted(&[8, 34, 40, 18]))).collect();
    let sig = Sig { preds, nconst };
    let n_sch = rng.range(2, 5);
    let schemas: Vec<Sch> = (0..n_sch).map(|i| gen_schema(rng, i, &sig)).collect();
    let mut init: BTreeSet<GAtom> = BTreeSet::new();
    for _ in 0..rng.range(1, 9) {
        if rng.chance(0.5) {
            // seed an instance of some schema's preconditions so it can fire
            let sch = rng.pick(&schemas);
            let mut b = Bind::new();
            for v in VARS {
                b.insert(v.to_string(), CONSTS[rng.range(0, nconst - 1)].to_string());
            }
            for p in &sch.pre {
                if rng.chance(0.85) {
                    init.insert(p.inst(&b).unwrap());
                }
            }
        } else {
            init.insert(random_ground(rng, &sig));
        }
    }
    (sig, schemas, init)
}

/// all groundings of `sch` applicable in `state` (hidden + parameter variables bound by the
/// preconditions); variables no precondition binds are filled at random.
fn applicable(rng: &mut Rng, sch: &Sch, state: &BTreeSet<GAtom>, nconst: usize) -> Vec<Bind> {
    let mut out = Vec::new();
    all_matches(&sch.pre, state, &Bind::new(), 40, &mut out);
    for b in &mut out {
        for v in sch.params.iter().chain(sch.add.iter().flat_map(Atom::vars)) {
            if !b.contains_key(v) {
                b.insert(v.clone(), CONSTS[rng.range(0, nconst - 1)].to_string());
            }
        }
    }
    out
}

pub fn apply(sch: &Sch, b: &Bind, state: &BTreeSet<GAtom>) -> BTreeSet<GAtom> {
    let mut next = state.clone();
    for d in &sch.del {
        next.remove(&d.inst(b).unwrap());
    }
    for a in &sch.add {
        next.insert(a.inst(b).unwrap());
    }
    next
}

#[derive(Clone, Debug, Default)]
pub struct GenInfo {
    pub planted_len: usize,
    pub chain: bool,
    pub planted: bool,
}

fn ground_to_atom(g: &GAtom) -> Atom {
    Atom { pred: g.0.clone(), args: g.1.iter().map(|c| Arg::C(c.clone())).collect() }
}

/// Seeded world generator. Domain style: staged "chain" domain or unstructured random schemas.
/// Goal style: "planted" (random forward walk with this file's own grounder; the goal is drawn
/// from the reached state, late additions first, so a plan is known to exist) or fully random.
pub fn generate(seed: u64) -> (World, GenInfo) {
    // Goals already true in the initial state only exercise the fast path: keep about one in
    // ten of them, and redraw the rest (up to 5 salted attempts; fully determined by `seed`).
    let keep_trivial = Rng::new(seed ^ 0x5EED).chance(0.1);
    let mut last = generate_attempt(seed, 0);
    for salt in 1..5u64 {
        if keep_trivial || !conj_holds(&last.0.goal, &last.0.init) {
            break;
        }
        last = generate_attempt(seed, salt);
    }
    last
}

fn generate_attempt(seed: u64, salt: u64) -> (World, GenInfo) {
    let mut rng = Rng::new(seed.wrapping_add(salt.wrapping_mul(0x0123_4567_89AB_CDEF)));
    let rng = &mut rng;
    let nconst = [2, 3, 4, 5, 5, 6, 6][rng.range(0, 6)];
    let mut info = GenInfo { chain: rng.chance(0.5), ..GenInfo::default() };
    let (sig, schemas, init) = if info.chain { gen_chain(rng, nconst) } else { gen_random_domain(rng, nconst) };
    let max_len = Some(rng.range(8, 10));
    info.planted = rng.chance(0.8);
    let mut goal: Vec<Atom> = Vec::new();
    if info.planted {
        let want = if info.chain { rng.range(3, 10) } else { rng.range(2, 9) };
        let mut state = init.clone();
        // fact -> walk step that last added it
        let mut added_at: BTreeMap<GAtom, usize> = BTreeMap::new();
        for _ in 0..want * 4 {
            if info.planted_len >= want {
                break;
            }
            // chain domains: mostly push the furthest-along object one stage further, so the
            // reached state holds late-stage facts that need long plans
            let greedy = info.chain && rng.chance(0.8);
            let (sch, b) = if greedy {
                let mut best: Option<(usize, &Sch, Bind)> = None;
                for sch in &schemas {
                    let Some(stage) = sch.name.strip_prefix('T').and_then(|n| n.parse::<usize>().ok()) else { continue };
                    for b in applicable(rng, sch, &state, nconst) {
                        let adds_new = sch.add.iter().any(|a| !state.contains(&a.inst(&b).unwrap()));
                        if adds_new && best.as_ref().is_none_or(|(s, _, _)| stage > *s || (stage == *s && rng.chance(0.3))) {
                            best = Some((stage, sch, b));
                        }
                    }
                }
                match best {
                    Some((_, sch, b)) => (sch, b),
                    None => continue,
                }
            } else {
                let sch = rng.pick(&schemas);
                let cands = applicable(rng, sch, &state, nconst);
                if cands.is_empty() {
                    continue;
                }
                (sch, rng.pick(&cands).clone())
            };
            let next = apply(sch, &b, &state);
            if next != state {
                info.planted_len += 1;
                for a in &sch.add {
                    let g = a.inst(&b).unwrap();
                    if !state.contains(&g) {
                        added_at.insert(g, info.planted_len);
                    }
                }
                state = next;
            }
        }
        let mut new: Vec<GAtom> = state.difference(&init).cloned().collect();
        new.sort_by_key(|g| std::cmp::Reverse(added_at.get(g).copied().unwrap_or(0)));
        if info.chain {
            // furthest stage first: q5(..) before q4(..) before everything else
            new.sort_by_key(|g| std::cmp::Reverse(g.0.strip_prefix('q').and_then(|n| n.parse::<usize>().ok()).unwrap_or(0)));
        }
        let old: Vec<GAtom> = state.intersection(&init).cloned().collect();
        let k = 1 + rng.weighted(&[20, 35, 30, 15]);
        for i in 0..k {
            if !new.is_empty() && (i == 0 || old.is_empty() || rng.chance(0.7)) {
                // the latest additions first: they need the longest plans
                let idx = if rng.chance(0.6) { i.min(new.len() - 1) } else { rng.range(0, new.len() - 1) };
                goal.push(ground_to_atom(&new[idx]));
            } else if !old.is_empty() {
                // a fact the initial state already has and the plan must leave (or put back) true
                goal.push(ground_to_atom(rng.pick(&old)));
            }
        }
        // lift constants to shared existential variables
        for var in ["x", "y"] {
            if rng.chance(0.35) {
                let consts: Vec<String> = goal
                    .iter()
                    .flat_map(|a| a.args.iter())
                    .filter_map(|a| if let Arg::C(c) = a { Some(c.clone()) } else { None })
                    .collect();
                if consts.is_empty() {
                    continue;
                }
                let target = rng.pick(&consts).clone();
                for a in &mut goal {
                    for arg in &mut a.args {
                        if *arg == Arg::C(target.clone()) && rng.chance(0.75) {
                            *arg = Arg::V(var.to_string());
                        }
                    }
                }
            }
        }
    }
    if goal.is_empty() {
        info.planted = false;
        let k = 1 + rng.weighted(&[25, 35, 25, 15]);
        let gpool = ["x", "y"];
        for _ in 0..k {
            goal.push(gen_atom(rng, &sig, &gpool, 0.3));
        }
    }
    // an exact duplicate condition (5%), and a lifted copy that only becomes identical to its
    // original after a later binding (12%)
    goal.dedup();
    if goal.len() < 4 && rng.chance(0.05) {
        let c = rng.pick(&goal).clone();
        goal.push(c);
    }
    if goal.len() < 4 && rng.chance(0.12) {
        let mut c = rng.pick(&goal).clone();
        for arg in &mut c.args {
            if matches!(arg, Arg::C(_)) && rng.chance(0.6) {
                *arg = Arg::V(["x", "y", "z"][rng.range(0, 2)].to_string());
            }
        }
        goal.push(c);
    }
    for i in (1..goal.len()).rev() {
        let j = rng.range(0, i);
        goal.swap(i, j);
    }
    (World { schemas, init, goal, max_len }, info)
}

// ------------------------------------------------------------------ minimizer (delta debugging)

/// Greedy 1-minimal shrink: repeatedly drops one schema / fact / goal condition / schema atom /
/// parameter-preserving piece while `bad` still holds.
pub fn minimize(mut w: World, bad: &dyn Fn(&World) -> bool) -> World {
    loop {
        let mut changed = false;
        let mut candidates: Vec<World> = Vec::new();
        for i in 0..w.schemas.len() {
            let mut c = w.clone();
            c.schemas.remove(i);
            candidates.push(c);
        }
        for g in &w.init {
            let mut c = w.clone();
            c.init.remove(g);
            candidates.push(c);
        }
        if w.goal.len() > 1 {
            for i in 0..w.goal.len() {
                let mut c = w.clone();
                c.goal.remove(i);
                candidates.push(c);
            }
        }
        for i in 0..w.schemas.len() {
            for j in 0..w.schemas[i].pre.len() {
                let mut c = w.clone();
                c.schemas[i].pre.remove(j);
                candidates.push(c);
            }
            if w.schemas[i].add.len() > 1 {
                for j in 0..w.schemas[i].add.len() {
                    let mut c = w.clone();
                    c.schemas[i].add.remove(j);
                    candidates.push(c);
                }
            }
            for j in 0..w.schemas[i].del.len() {
                let mut c = w.clone();
                c.schemas[i].del.remove(j);
                candidates.push(c);
            }
        }
        for mut c in candidates {
            // keep parameter lists legal after an atom was dropped
            for s in &mut c.schemas {
                let pre_add: BTreeSet<&String> = s.pre.iter().chain(&s.add).flat_map(Atom::vars).collect();
                let keep: Vec<String> = s.params.iter().filter(|p| pre_add.contains(p)).cloned().collect();
                s.params = keep;
            }
            if build_schemas(&c).is_ok() && bad(&c) {
                w = c;
                changed = true;
                break;
            }
        }
        if !changed {
            return w;
        }
    }
}

pub fn permutations(n: usize) -> Vec<Vec<usize>> {
    fn rec(cur: &mut Vec<usize>, used: &mut Vec<bool>, n: usize, out: &mut Vec<Vec<usize>>) {
        if cur.len() == n {
            out.push(cur.clone());
            return;
        }
        for i in 0..n {
            if !used[i] {
                used[i] = true;
                cur.push(i);
                rec(cur, used, n, out);
                cur.pop();
                used[i] = false;
            }
        }
    }
    let mut out = Vec::new();
    rec(&mut Vec::new(), &mut vec![false; n], n, &mut out);
    out
}

pub fn env_u64(name: &str, default: u64) -> u64 {
    std::env::var(name).ok().and_then(|v| v.parse().ok()).unwrap_or(default)
}

/// never more than 5 worker threads (shared machine)
pub fn threads() -> u64 {
    env_u64("AUDIT_THREADS", 4).clamp(1, 5)
}

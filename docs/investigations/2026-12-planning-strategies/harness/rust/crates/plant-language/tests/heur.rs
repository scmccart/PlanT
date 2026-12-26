// STRATEGIES spike (scratch, 2026-12-25): which heuristic and tie-break remove the blow-up on
// two-objective tactics goals? Env: WORLD (.plant), GOALS ("a, b; c, d"), HEURS, TIES, MODES, CAP.
#![allow(warnings, clippy::all, clippy::pedantic)]

use std::collections::HashMap;
use std::sync::Arc;

use plant_fact_store::State;
use plant_planner::planner::{CLOSED, KLIMIT, MODE, PENALTY, RULE, TIE};
use plant_planner::{OperatorSchema, PlanValidity, PlannerOptions, SchemaSet};
use plant_unification::{Fact, GroundFact, Substitution, Term};

fn env(k: &str, d: u64) -> u64 { std::env::var(k).ok().and_then(|s| s.parse().ok()).unwrap_or(d) }

// ---------------------------------------------------------------- DISTCOST spike (2026-12-26)
// DISTCOST=1 prices MoveTo by the distance between its two cells through the host cost callback.
// REPRICE=1 makes the scratch planner price every step again under each new node's bindings.
// FWD=1 adds the cheapest cost by forward uniform-cost search (FLIMIT expansions) as `best=`.
fn cell(t: &Term) -> Option<(i64, i64)> {
    let Term::Constant(c) = t else { return None };
    let s = c.to_string();
    let (x, y) = s.strip_prefix('p')?.split_once('_')?;
    Some((x.parse().ok()?, y.parse().ok()?))
}

/// Chebyshev distance between the cells, at least 1; 1 (the least any move costs) while an end is unbound.
fn move_cost() -> plant_planner::ActionCost {
    let base = env("MOVEBASE", 0) as i64;
    plant_planner::ActionCost::Computed(Arc::new(move |_: &Substitution, _: &State| {
        let d = plant_planner::planner::STEP_ARGS.with(|a| {
            let a = a.borrow();
            match (a.first().and_then(cell), a.get(1).and_then(cell)) {
                (Some(f), Some(t)) => base + (f.0 - t.0).abs().max((f.1 - t.1).abs()).max(1),
                _ => base + 1,
            }
        });
        plant_planner::Cost::new(d as f64).unwrap()
    }))
}

fn fingerprint(st: &State) -> (u64, u64) {
    use std::hash::{Hash, Hasher};
    let (mut a, mut b) = (0u64, 0u64);
    for f in st.facts() {
        let s = f.to_string();
        let mut h1 = std::collections::hash_map::DefaultHasher::new(); s.hash(&mut h1);
        let mut h2 = std::collections::hash_map::DefaultHasher::new(); (0x9E37u16, &s).hash(&mut h2);
        a = a.wrapping_add(h1.finish()); b = b.wrapping_add(h2.finish().rotate_left(17) ^ h1.finish());
    }
    (a, b)
}

/// Forward uniform-cost search with ground steps, so every step has its true cost. Returns the
/// cheapest cost, or None at `limit` expansions or when the goal is unreachable.
fn forward(st: &State, set: &SchemaSet, goal: &plant_planner::Goal, limit: usize) -> (Option<f64>, usize) {
    let mut best: HashMap<(u64, u64), u64> = HashMap::new();
    let mut heap: std::collections::BinaryHeap<std::cmp::Reverse<(u64, usize)>> = std::collections::BinaryHeap::new();
    let mut arena: Vec<State> = vec![st.clone()];
    best.insert(fingerprint(st), 0);
    heap.push(std::cmp::Reverse((0, 0)));
    let mut expanded = 0usize;
    while let Some(std::cmp::Reverse((d, i))) = heap.pop() {
        let cur = arena[i].clone();
        if best.get(&fingerprint(&cur)).is_some_and(|&b| b < d) { continue; }
        if goal.is_satisfied_by(&cur).is_some() { return (Some(d as f64 / 1000.0), expanded); }
        expanded += 1;
        if expanded > limit { return (None, expanded); }
        for s in set.schemas() {
            let mut thetas = Vec::new();
            instances(&cur, s, 0, Substitution::EMPTY, &mut thetas);
            for th in thetas {
                let g = |fs: &[Fact]| -> Option<Vec<GroundFact>> { fs.iter().map(|f| th.apply_fact(f).to_ground()).collect() };
                let (Some(adds), Some(dels)) = (g(s.add_list()), g(s.delete_list())) else { continue };
                let next = cur.apply(dels, adds);
                plant_planner::planner::STEP_ARGS.with(|a| *a.borrow_mut() = s.parameters().iter().map(|p| th.walk(&Term::Variable(p.clone()))).collect());
                let nd = d + (s.cost().evaluate(&th, &cur).value() * 1000.0) as u64;
                plant_planner::planner::STEP_ARGS.with(|a| a.borrow_mut().clear());
                let k = fingerprint(&next);
                if best.get(&k).is_some_and(|&b| b <= nd) { continue; }
                best.insert(k, nd);
                arena.push(next);
                heap.push(std::cmp::Reverse((nd, arena.len() - 1)));
            }
        }
    }
    (None, expanded)
}

fn instances(st: &State, s: &OperatorSchema, i: usize, theta: Substitution, out: &mut Vec<Substitution>) {
    if i == s.preconditions().len() { out.push(theta); return; }
    let ms: Vec<_> = st.matches(&s.preconditions()[i], &theta, None).collect();
    for m in ms { instances(st, s, i + 1, m.bindings, out); }
}

/// Delete relaxation from the initial state: every fact that can ever become true, with its
/// additive and max cost estimate. Operators with an add no precondition grounds are skipped.
fn relaxed(st: &State, set: &SchemaSet) -> (State, HashMap<GroundFact, (f64, f64)>, usize, usize) {
    let mut r = st.clone();
    let mut cost: HashMap<GroundFact, (f64, f64)> = st.facts().map(|f| (f.clone(), (0.0, 0.0))).collect();
    let mut rounds = 0;
    let mut skipped = 0usize;
    loop {
        rounds += 1;
        let mut changed = false;
        let mut fresh: Vec<GroundFact> = Vec::new();
        for s in set.schemas() {
            let mut out = Vec::new();
            instances(&r, s, 0, Substitution::EMPTY, &mut out);
            for th in out {
                let c = s.cost().evaluate(&th, st).value();
                let (mut sa, mut sm) = (0.0f64, 0.0f64);
                for p in s.preconditions() {
                    let (a, m) = cost[&th.apply_fact(p).to_ground().unwrap()];
                    sa += a; sm = sm.max(m);
                }
                for a in s.add_list() {
                    let Some(g) = th.apply_fact(a).to_ground() else { skipped += 1; continue };
                    match cost.get_mut(&g) {
                        Some(e) => { if sa + c < e.0 { e.0 = sa + c; changed = true; } if sm + c < e.1 { e.1 = sm + c; changed = true; } }
                        None => { cost.insert(g.clone(), (sa + c, sm + c)); fresh.push(g); changed = true; }
                    }
                }
            }
        }
        for g in fresh { r = r.add(g); }
        if !changed { break; }
    }
    (r, cost, rounds, skipped)
}

const DEAD: f64 = 1.0e9;

/// Each open condition on its own: the cheapest relaxed fact it can match.
fn h_indep(open: &[Fact], th: &Substitution, r: &State, cost: &HashMap<GroundFact, (f64, f64)>, sum: bool) -> f64 {
    let mut total = 0.0f64;
    for c in open {
        let mut best = f64::INFINITY;
        for m in r.matches(c, th, None) {
            let v = cost[&m.fact]; let v = if sum { v.0 } else { v.1 };
            if v < best { best = v; if v == 0.0 { break; } }
        }
        if best.is_infinite() { return DEAD; }
        if sum { total += best } else { total = total.max(best) }
    }
    total
}

fn free_vars(f: &Fact, th: &Substitution) -> Vec<String> {
    th.apply_fact(f).args().iter().filter_map(|t| if let Term::Variable(v) = t { Some(format!("{v:?}")) } else { None }).collect()
}

/// Conditions that share an unbound variable are matched together, so `at(me, ?p)` and
/// `inRange(rifle, ?p, e1)` must agree on the position.
fn h_joined(open: &[Fact], th: &Substitution, r: &State, cost: &HashMap<GroundFact, (f64, f64)>, sum: bool) -> f64 {
    let vars: Vec<Vec<String>> = open.iter().map(|c| free_vars(c, th)).collect();
    let mut comp: Vec<usize> = (0..open.len()).collect();
    loop {
        let mut ch = false;
        for i in 0..open.len() { for j in 0..i {
            if comp[i] != comp[j] && vars[i].iter().any(|v| vars[j].contains(v)) { let (a, b) = (comp[i], comp[j]); for x in comp.iter_mut() { if *x == a { *x = b; } } ch = true; }
        } }
        if !ch { break; }
    }
    let mut total = 0.0;
    let mut seen: Vec<usize> = Vec::new();
    for i in 0..open.len() {
        if seen.contains(&comp[i]) { continue; }
        seen.push(comp[i]);
        let mut group: Vec<&Fact> = (0..open.len()).filter(|&j| comp[j] == comp[i]).map(|j| &open[j]).collect();
        // Most-constrained first: fewest unbound variables.
        group.sort_by_key(|c| free_vars(c, th).len());
        let mut best = f64::INFINITY;
        join(&group, 0, th, 0.0, &mut best, r, cost, sum);
        if best.is_infinite() { return DEAD; }
        if sum { total += best } else { total = total.max(best) }
    }
    total
}

fn join(group: &[&Fact], i: usize, th: &Substitution, acc: f64, best: &mut f64, r: &State, cost: &HashMap<GroundFact, (f64, f64)>, sum: bool) {
    if acc >= *best { return; }
    if i == group.len() { *best = acc; return; }
    let ms: Vec<_> = r.matches(group[i], th, None).collect();
    for m in ms { let v = cost[&m.fact]; join(group, i + 1, &m.bindings, if sum { acc + v.0 } else { acc.max(v.1) }, best, r, cost, sum); }
}

// ---------------------------------------------------------------- second pass: the same numbers, cheaper

/// Cheapest joint match of `group` in `r`, adding costs (`sum`) or taking the largest. None if no match.
fn min_join(group: &[&Fact], r: &State, cost: &HashMap<GroundFact, (f64, f64)>, sum: bool) -> Option<f64> {
    let mut best = f64::INFINITY;
    join(group, 0, &Substitution::EMPTY, 0.0, &mut best, r, cost, sum);
    best.is_finite().then_some(best)
}

fn vars_of(f: &Fact) -> Vec<&plant_unification::Variable> {
    f.args().iter().filter_map(|t| if let Term::Variable(v) = t { Some(v) } else { None }).collect()
}

/// Same table as `relaxed`, but a precondition whose variables reach no add effect is not
/// enumerated per instance: only its cheapest match matters, so it is found once per round.
/// (`MoveTo(?from, ?to)`: every `?to` costs the same whichever `?from` is cheapest.)
fn relaxed2(st: &State, set: &SchemaSet) -> (State, HashMap<GroundFact, (f64, f64)>, usize, usize) {
    let mut r = st.clone();
    let mut cost: HashMap<GroundFact, (f64, f64)> = st.facts().map(|f| (f.clone(), (0.0, 0.0))).collect();
    // Per schema: preconditions that must be enumerated, and independent groups that are minimised.
    let mut split: Vec<(Vec<Fact>, Vec<Vec<Fact>>)> = Vec::new();
    for s in set.schemas() {
        let pre = s.preconditions();
        let mut comp: Vec<usize> = (0..pre.len()).collect();
        loop {
            let mut ch = false;
            for i in 0..pre.len() { for j in 0..i {
                if comp[i] != comp[j] && vars_of(&pre[i]).iter().any(|v| vars_of(&pre[j]).contains(v)) { let (a, b) = (comp[i], comp[j]); for x in comp.iter_mut() { if *x == a { *x = b; } } ch = true; }
            } }
            if !ch { break; }
        }
        let addv: Vec<&plant_unification::Variable> = s.add_list().iter().flat_map(|a| vars_of(a)).collect();
        let dependent = |c: usize| (0..pre.len()).any(|i| comp[i] == c && vars_of(&pre[i]).iter().any(|v| addv.contains(v)));
        let mut dep = Vec::new();
        let mut groups: Vec<(usize, Vec<Fact>)> = Vec::new();
        for i in 0..pre.len() {
            if dependent(comp[i]) { dep.push(pre[i].clone()); continue; }
            match groups.iter_mut().find(|g| g.0 == comp[i]) { Some(g) => g.1.push(pre[i].clone()), None => groups.push((comp[i], vec![pre[i].clone()])) }
        }
        split.push((dep, groups.into_iter().map(|g| g.1).collect()));
    }
    let (mut rounds, mut skipped) = (0, 0usize);
    loop {
        rounds += 1;
        let mut changed = false;
        let mut fresh: Vec<GroundFact> = Vec::new();
        'schema: for (s, (dep, groups)) in set.schemas().iter().zip(&split) {
            let (mut ia, mut im) = (0.0f64, 0.0f64);
            for g in groups {
                let refs: Vec<&Fact> = g.iter().collect();
                let (Some(a), Some(m)) = (min_join(&refs, &r, &cost, true), min_join(&refs, &r, &cost, false)) else { continue 'schema };
                ia += a; im = im.max(m);
            }
            let mut out = Vec::new();
            inst2(&r, dep, 0, Substitution::EMPTY, &mut out);
            for th in out {
                let c = s.cost().evaluate(&th, st).value();
                let (mut sa, mut sm) = (ia, im);
                for p in dep { let (a, m) = cost[&th.apply_fact(p).to_ground().unwrap()]; sa += a; sm = sm.max(m); }
                for a in s.add_list() {
                    let Some(g) = th.apply_fact(a).to_ground() else { skipped += 1; continue };
                    match cost.get_mut(&g) {
                        Some(e) => { if sa + c < e.0 { e.0 = sa + c; changed = true; } if sm + c < e.1 { e.1 = sm + c; changed = true; } }
                        None => { cost.insert(g.clone(), (sa + c, sm + c)); fresh.push(g); changed = true; }
                    }
                }
            }
        }
        for g in fresh { r = r.add(g); }
        if !changed { break; }
    }
    (r, cost, rounds, skipped)
}

fn inst2(st: &State, pre: &[Fact], i: usize, theta: Substitution, out: &mut Vec<Substitution>) {
    if i == pre.len() { out.push(theta); return; }
    let ms: Vec<_> = st.matches(&pre[i], &theta, None).collect();
    for m in ms { inst2(st, pre, i + 1, m.bindings, out); }
}

/// The relaxed facts as plain rows per functor with a posting list per argument position and
/// constant, so a condition with any known argument touches only the rows that fit. While the
/// table is being built rows are in arrival order; `finish` sorts them cheapest first.
type C = plant_unification::Constant;
struct Row { args: Vec<C>, add: f64, max: f64 }
#[derive(Default)]
struct Bucket { rows: Vec<Row>, by_arg: Vec<HashMap<C, Vec<u32>>>, pos: HashMap<Vec<C>, u32> }
#[derive(Default)]
struct Index { buckets: HashMap<String, Bucket> }

impl Bucket {
    fn push(&mut self, args: Vec<C>, add: f64, max: f64) {
        let i = self.rows.len() as u32;
        while self.by_arg.len() < args.len() { self.by_arg.push(HashMap::new()); }
        for (k, c) in args.iter().enumerate() { self.by_arg[k].entry(c.clone()).or_default().push(i); }
        self.pos.insert(args.clone(), i);
        self.rows.push(Row { args, add, max });
    }
    fn finish(&mut self) {
        self.rows.sort_by(|a, b| a.max.total_cmp(&b.max));
        for m in &mut self.by_arg { m.clear(); }
        self.pos.clear();
        for (i, r) in self.rows.iter().enumerate() { for (k, c) in r.args.iter().enumerate() { self.by_arg[k].entry(c.clone()).or_default().push(i as u32); } }
    }
}

/// Every joint match of `group`, with the summed and the largest cost of the rows used.
fn each<'a>(group: &[(&'a [Term], &'a Bucket)], used: &mut Vec<bool>, left: usize, env: &mut Env<'a>, sa: f64, sm: f64, f: &mut dyn FnMut(&Env<'a>, f64, f64)) {
    if left == 0 { f(env, sa, sm); return; }
    let (mut pick, mut pc, mut pn) = (usize::MAX, None, usize::MAX);
    for (i, (args, b)) in group.iter().enumerate() {
        if used[i] { continue; }
        let c = candidates(b, args, env);
        let n = c.map_or(b.rows.len(), <[u32]>::len);
        if n < pn { pn = n; pick = i; pc = c; }
    }
    if pn == 0 { return; }
    let (args, b) = group[pick];
    used[pick] = true;
    for k in 0..pn {
        let row = match pc { Some(l) => &b.rows[l[k] as usize], None => &b.rows[k] };
        let mark = env.len();
        if match_row(args, &row.args, env) { each(group, used, left - 1, env, sa + row.add, sm.max(row.max), f); env.truncate(mark); }
    }
    used[pick] = false;
}

/// The same table as `relaxed` and `relaxed2`, built on the index.
fn relaxed3(st: &State, set: &SchemaSet) -> (Index, usize, usize, usize) {
    let mut ix = Index::default();
    for f in st.facts() { ix.buckets.entry(f.functor().to_string()).or_default().push(f.args().to_vec(), 0.0, 0.0); }
    // Per schema: preconditions that must be enumerated, and independent groups that are minimised.
    let mut split: Vec<(Vec<Fact>, Vec<Vec<Fact>>)> = Vec::new();
    for s in set.schemas() {
        let pre = s.preconditions();
        let mut comp: Vec<usize> = (0..pre.len()).collect();
        loop {
            let mut ch = false;
            for i in 0..pre.len() { for j in 0..i {
                if comp[i] != comp[j] && vars_of(&pre[i]).iter().any(|v| vars_of(&pre[j]).contains(v)) { let (a, b) = (comp[i], comp[j]); for x in comp.iter_mut() { if *x == a { *x = b; } } ch = true; }
            } }
            if !ch { break; }
        }
        let addv: Vec<&plant_unification::Variable> = s.add_list().iter().flat_map(|a| vars_of(a)).collect();
        let ground_cost = env("RELAXGROUND", 0) == 1 && matches!(s.cost(), plant_planner::ActionCost::Computed(_));
        let dependent = |c: usize| ground_cost || (0..pre.len()).any(|i| comp[i] == c && vars_of(&pre[i]).iter().any(|v| addv.contains(v)));
        let mut dep = Vec::new();
        let mut groups: Vec<(usize, Vec<Fact>)> = Vec::new();
        for i in 0..pre.len() {
            if dependent(comp[i]) { dep.push(pre[i].clone()); continue; }
            match groups.iter_mut().find(|g| g.0 == comp[i]) { Some(g) => g.1.push(pre[i].clone()), None => groups.push((comp[i], vec![pre[i].clone()])) }
        }
        split.push((dep, groups.into_iter().map(|g| g.1).collect()));
    }
    let empty = Bucket::default();
    let (mut rounds, mut skipped) = (0, 0usize);
    let mut ground_calls = 0u64;
    loop {
        rounds += 1;
        // (functor, args, additive cost, max cost) produced this round.
        let mut out: Vec<(&str, Vec<C>, f64, f64)> = Vec::new();
        'schema: for (s, (dep, groups)) in set.schemas().iter().zip(&split) {
            let c0 = s.cost().evaluate(&Substitution::EMPTY, st).value();
            let ground_cost = env("RELAXGROUND", 0) == 1 && matches!(s.cost(), plant_planner::ActionCost::Computed(_));
            let (mut ia, mut im) = (0.0f64, 0.0f64);
            for g in groups {
                let group: Vec<(&[Term], &Bucket)> = g.iter().map(|p| (p.args(), ix.buckets.get(p.functor()).unwrap_or(&empty))).collect();
                let (mut ba, mut bm) = (f64::INFINITY, f64::INFINITY);
                let n = group.len();
                each(&group, &mut vec![false; n], n, &mut Vec::new(), 0.0, 0.0, &mut |_, a, m| { if a < ba { ba = a; } if m < bm { bm = m; } });
                if ba.is_infinite() { continue 'schema; }
                ia += ba; im = im.max(bm);
            }
            let group: Vec<(&[Term], &Bucket)> = dep.iter().map(|p| (p.args(), ix.buckets.get(p.functor()).unwrap_or(&empty))).collect();
            let n = group.len();
            each(&group, &mut vec![false; n], n, &mut Vec::new(), ia, im, &mut |env, a, m| {
                let c = if ground_cost {
                    plant_planner::planner::STEP_ARGS.with(|sa| *sa.borrow_mut() = s.parameters().iter().map(|p| match env.iter().find(|e| e.0 == p) { Some(e) => Term::Constant(e.1.clone()), None => Term::Variable(p.clone()) }).collect());
                    let c = s.cost().evaluate(&Substitution::EMPTY, st).value();
                    plant_planner::planner::STEP_ARGS.with(|sa| sa.borrow_mut().clear());
                    ground_calls += 1;
                    c
                } else { c0 };
                'add: for add in s.add_list() {
                    let mut args = Vec::with_capacity(add.args().len());
                    for t in add.args() {
                        match t {
                            Term::Constant(k) => args.push(k.clone()),
                            Term::Variable(v) => match env.iter().find(|e| e.0 == v) { Some(e) => args.push(e.1.clone()), None => { skipped += 1; continue 'add; } },
                        }
                    }
                    out.push((add.functor(), args, a + c, m + c));
                }
            });
        }
        let mut changed = false;
        for (f, args, a, m) in out {
            let b = ix.buckets.entry(f.to_string()).or_default();
            match b.pos.get(&args).copied() {
                Some(i) => { let r = &mut b.rows[i as usize]; if a < r.add { r.add = a; changed = true; } if m < r.max { r.max = m; changed = true; } }
                None => { b.push(args, a, m); changed = true; }
            }
        }
        if !changed { break; }
    }
    let facts = ix.buckets.values().map(|b| b.rows.len()).sum();
    if ground_calls > 0 { println!("GROUNDCOST calls {ground_calls} rounds {rounds}"); }
    // Kept for the cross-check before the rows are re-sorted.
    (ix, rounds, skipped, facts)
}

type Env<'a> = Vec<(&'a plant_unification::Variable, &'a plant_unification::Constant)>;

fn match_row<'a>(args: &'a [Term], row: &'a [C], env: &mut Env<'a>) -> bool {
    if args.len() != row.len() { return false; }
    let mark = env.len();
    for (t, c) in args.iter().zip(row) {
        let ok = match t {
            Term::Constant(k) => k == c,
            Term::Variable(v) => match env.iter().find(|e| e.0 == v) { Some(e) => e.1 == c, None => { env.push((v, c)); true } },
        };
        if !ok { env.truncate(mark); return false; }
    }
    true
}

/// The shortest posting list among the arguments already known; None means "every row".
fn candidates<'a>(b: &'a Bucket, args: &[Term], env: &Env) -> Option<&'a [u32]> {
    static NONE: Vec<u32> = Vec::new();
    let mut best: Option<&'a [u32]> = None;
    for (k, t) in args.iter().enumerate() {
        let c = match t { Term::Constant(c) => Some(c), Term::Variable(v) => env.iter().find(|e| e.0 == v).map(|e| e.1) };
        let Some(c) = c else { continue };
        let list = b.by_arg.get(k).and_then(|m| m.get(c)).map_or(NONE.as_slice(), Vec::as_slice);
        if best.is_none_or(|x| list.len() < x.len()) { best = Some(list); }
    }
    best
}

/// Smallest achievable "largest cost" over joint matches of `group`. Stops at `floor`, which the
/// caller already has from other conditions, since nothing below it changes the answer.
fn join_max<'a>(group: &[(&'a [Term], &'a Bucket)], used: &mut Vec<bool>, left: usize, env: &mut Env<'a>, acc: f64, best: &mut f64, floor: f64) {
    if left == 0 { *best = acc; return; }
    // Next: the unmatched condition with the fewest rows that can still fit.
    let (mut pick, mut pc, mut pn) = (usize::MAX, None, usize::MAX);
    for (i, (args, b)) in group.iter().enumerate() {
        if used[i] { continue; }
        let c = candidates(b, args, env);
        let n = c.map_or(b.rows.len(), <[u32]>::len);
        if n < pn { pn = n; pick = i; pc = c; }
    }
    if pn == 0 { return; }
    let (args, b) = group[pick];
    used[pick] = true;
    for k in 0..pn {
        let row = match pc { Some(l) => &b.rows[l[k] as usize], None => &b.rows[k] };
        let v = acc.max(row.max);
        if v >= *best { break; } // rows are cheapest first, so no later row can do better
        let mark = env.len();
        if match_row(args, &row.args, env) {
            join_max(group, used, left - 1, env, v, best, floor);
            env.truncate(mark);
            if *best <= floor { break; }
        }
    }
    used[pick] = false;
}

/// `hmaxj` again: the same value, computed on the index with the substitution applied once.
fn h_fast(open: &[Fact], th: &Substitution, ix: &Index) -> f64 {
    let lifted: Vec<Fact> = open.iter().map(|c| th.apply_fact(c)).collect();
    let vars: Vec<Vec<&plant_unification::Variable>> = lifted.iter().map(vars_of).collect();
    let mut comp: Vec<usize> = (0..lifted.len()).collect();
    loop {
        let mut ch = false;
        for i in 0..lifted.len() { for j in 0..i {
            if comp[i] != comp[j] && vars[i].iter().any(|v| vars[j].contains(v)) { let (a, b) = (comp[i], comp[j]); for x in comp.iter_mut() { if *x == a { *x = b; } } ch = true; }
        } }
        if !ch { break; }
    }
    let mut total = 0.0f64;
    for c in 0..lifted.len() {
        if comp[c] != c { continue; }
        let mut group: Vec<(&[Term], &Bucket)> = Vec::new();
        for j in (0..lifted.len()).filter(|&j| comp[j] == c) {
            let Some(b) = ix.buckets.get(lifted[j].functor()) else { return DEAD };
            group.push((lifted[j].args(), b));
        }
        let mut best = f64::INFINITY;
        let mut env: Env = Vec::new();
        let mut used = vec![false; group.len()];
        let n = group.len();
        join_max(&group, &mut used, n, &mut env, 0.0, &mut best, total);
        if best.is_infinite() { return DEAD; }
        total = total.max(best);
    }
    total
}

#[test]
fn heur() {
    let text = std::fs::read_to_string(std::env::var("WORLD").unwrap()).unwrap();
    let goals = std::env::var("GOALS").unwrap();
    let heurs = std::env::var("HEURS").unwrap_or("count,zero,cheapest,hmax,hadd,haddj".into());
    let ties = std::env::var("TIES").unwrap_or("0,1".into());
    let modes = std::env::var("MODES").unwrap_or("2".into());
    let cap = env("CAP", 20_000);
    let world = std::path::Path::new(&std::env::var("WORLD").unwrap()).file_stem().unwrap().to_string_lossy().to_string();
    for goal in goals.split(';').map(str::trim).filter(|g| !g.is_empty()) {
        let d = plant_language::load(&format!("{text}\n?- {goal}.")).unwrap();
        let (st, g) = (d.state(), d.goals()[0].goal());
        let owned;
        let set: &SchemaSet = if env("DISTCOST", 0) == 1 {
            owned = SchemaSet::create(d.schemas().schemas().iter().map(|s| if s.name() == "MoveTo" { s.clone().with_cost(move_cost()) } else { s.clone() })).unwrap_or_else(|_| panic!("schemas"));
            &owned
        } else { d.schemas() };
        plant_planner::planner::REPRICE.with(|r| r.set(env("REPRICE", 0) == 1));
        let fwd = if env("FWD", 0) == 1 { let t = std::time::Instant::now(); let (b, n) = forward(st, set, g, env("FLIMIT", 50_000) as usize); format!(" best={} fwd_states={n} fwd_us={}", b.map_or("?".to_string(), |b| b.to_string()), t.elapsed().as_micros()) } else { String::new() };
        let t = std::time::Instant::now();
        let (r, cost, rounds, skipped) = if env("PREV", 2) == 1 { relaxed(st, set) } else { relaxed2(st, set) };
        let pre_us = t.elapsed().as_micros();
        if env("CHECK", 0) == 1 {
            let (_, c1, _, _) = relaxed(st, set);
            assert_eq!(c1.len(), cost.len(), "relaxed tables differ in size");
            for (g, v) in &c1 { assert_eq!(cost.get(g), Some(v), "relaxed tables differ at {g}"); }
        }
        let t = std::time::Instant::now();
        let (mut ix, rounds3, skipped3, facts3) = relaxed3(st, set);
        let pre3_us = t.elapsed().as_micros();
        assert_eq!(facts3, cost.len(), "indexed relaxation differs in size");
        if env("CHECK", 0) == 1 {
            for (g, v) in cost.iter() { let b = &ix.buckets[g.functor()]; let r = &b.rows[b.pos[&g.args().to_vec()] as usize]; assert_eq!((r.add, r.max), *v, "indexed relaxation differs at {g}"); }
        }
        let t = std::time::Instant::now();
        for b in ix.buckets.values_mut() { b.finish(); }
        let ix_us = t.elapsed().as_micros();
        let ix = Arc::new(ix);
        let hns = Arc::new(std::sync::atomic::AtomicU64::new(0));
        let (r, cost) = (Arc::new(r), Arc::new(cost));
        // Cheapest static cost of any operator that adds a fact of this functor and arity.
        let mut achiever: HashMap<(String, usize), f64> = HashMap::new();
        for s in set.schemas() { let c = s.cost().evaluate(&Substitution::EMPTY, st).value(); for a in s.add_list() { let e = achiever.entry((a.functor().to_string(), a.args().len())).or_insert(f64::INFINITY); if c < *e { *e = c; } } }
        let achiever = Arc::new(achiever);
        println!("PRE {world} | {goal} | relaxed facts {} rounds {rounds} us {pre_us} skipped_adds {skipped} indexed_us {pre3_us} sort_us {ix_us}", cost.len());
        for mode in modes.split(',') { for heur in heurs.split(',') { for tie in ties.split(',') {
            // Declared invariants, as in the audit harness: INV=functor/arity/k (two facts agreeing on the
            // first k arguments cannot both hold), MUTEX=f:g (no f-fact holds with any g-fact).
            let inv = std::env::var("INV").unwrap_or_default(); let mutex = std::env::var("MUTEX").unwrap_or_default();
            plant_planner::planner::INVS.with(|i| *i.borrow_mut() = inv.split(',').filter(|x| !x.is_empty()).map(|x| { let p: Vec<&str> = x.split('/').collect(); (p[0].to_string(), p[1].parse().unwrap(), p[2].parse().unwrap()) }).collect());
            plant_planner::planner::MUTEX.with(|i| *i.borrow_mut() = mutex.split(',').filter(|x| !x.is_empty()).map(|x| { let p: Vec<&str> = x.split(':').collect(); (p[0].to_string(), p[1].to_string()) }).collect());
            // CARD="k:functor/arity:key,key;..." (keys may be empty): at most k such facts per key.
            let card = std::env::var("CARD").unwrap_or_default();
            plant_planner::planner::CARDS.with(|c| *c.borrow_mut() = card.split(';').filter(|x| !x.is_empty()).map(|x| { let p: Vec<&str> = x.split(':').collect(); let fa: Vec<&str> = p[1].split('/').collect(); (p[0].parse().unwrap(), fa[0].to_string(), fa[1].parse().unwrap(), p.get(2).map_or(Vec::new(), |k| k.split(',').filter(|y| !y.is_empty()).map(|y| y.parse().unwrap()).collect())) }).collect());
            MODE.with(|m| m.set(mode.parse().unwrap())); TIE.with(|m| m.set(tie.parse().unwrap()));
            RULE.with(|m| m.set(0)); CLOSED.with(|m| m.set(false)); PENALTY.with(|m| m.set(0.0)); KLIMIT.with(|m| m.set(u32::MAX));
            let mut o = PlannerOptions::default().with_max_iterations(Some(cap)).with_timeout(Some(std::time::Duration::from_millis(env("TIMEOUT_MS", 5_000))));
            let (r2, c2, a2, ix2, hn2) = (r.clone(), cost.clone(), achiever.clone(), ix.clone(), hns.clone());
            hns.store(0, std::sync::atomic::Ordering::Relaxed);
            o = match heur {
                "count" => o,
                "zero" => o.with_heuristic(Arc::new(|_: &[Fact], _: &Substitution, _: &State| 0.0)),
                "cheapest" => o.with_heuristic(Arc::new(move |open: &[Fact], th: &Substitution, s0: &State| open.iter().filter(|c| s0.matches(c, th, None).next().is_none()).map(|c| a2.get(&(c.functor().to_string(), c.args().len())).copied().unwrap_or(1.0)).sum())),
                "hmax" => o.with_heuristic(Arc::new(move |open: &[Fact], th: &Substitution, _: &State| h_indep(open, th, &r2, &c2, false))),
                "hadd" => o.with_heuristic(Arc::new(move |open: &[Fact], th: &Substitution, _: &State| h_indep(open, th, &r2, &c2, true))),
                "haddj" => o.with_heuristic(Arc::new(move |open: &[Fact], th: &Substitution, _: &State| h_joined(open, th, &r2, &c2, true))),
                "hmaxj" => o.with_heuristic(Arc::new(move |open: &[Fact], th: &Substitution, _: &State| h_joined(open, th, &r2, &c2, false))),
                "hfast" => o.with_heuristic(Arc::new(move |open: &[Fact], th: &Substitution, _: &State| { let t = std::time::Instant::now(); let v = h_fast(open, th, &ix2); hn2.fetch_add(t.elapsed().as_nanos() as u64, std::sync::atomic::Ordering::Relaxed); v })),
                "hmaxjt" => o.with_heuristic(Arc::new(move |open: &[Fact], th: &Substitution, _: &State| { let t = std::time::Instant::now(); let v = h_joined(open, th, &r2, &c2, false); hn2.fetch_add(t.elapsed().as_nanos() as u64, std::sync::atomic::Ordering::Relaxed); v })),
                other => panic!("unknown heuristic {other}"),
            };
            let t = std::time::Instant::now();
            let res = plant_planner::plan(st, set, g, &o);
            let us = t.elapsed().as_micros();
            let (c, n, ok) = match &res {
                Ok(s) => (format!("{}", s.plan().total_cost().value()), s.diagnostics().nodes_expanded(), s.plan().validate(st) == PlanValidity::Valid),
                Err(e) => (format!("FAIL:{:?}", e.kind()), e.diagnostics().nodes_expanded(), true),
            };
            let steps = if env("SHOW", 0) == 1 { res.as_ref().ok().map_or(String::new(), |s| format!(" plan=[{}]", s.plan().steps().iter().map(|p| format!("{}({}):{}", p.schema_name(), p.arguments().iter().map(|a| a.to_string()).collect::<Vec<_>>().join(","), p.cost().value())).collect::<Vec<_>>().join(" "))) } else { String::new() };
            println!("HEUR {world} | {goal} | mode={mode} heur={heur} tie={tie} | cost={c} nodes={n} us={us} valid={ok} h_us={}{fwd}{steps}", hns.load(std::sync::atomic::Ordering::Relaxed) / 1000);
        } } }
    }
}

// ---------------------------------------------------------------- FWD spike (2026-12-26)
// Forward state-space A* over ground actions, to compare with the backward bundle on the same worlds.
// Actions are grounded once per call against the relaxed-reachable facts. A state is a bit set over
// the dynamic facts (those some operator adds or deletes); a map of best costs merges states reached
// by different orders. Estimates per state: blind (0), hmax (never overestimates), hadd (can).
// An estimate is computed when a node is taken from the queue, not when it is created.
// Env: WORLD, GOALS, HS ("blind,hmax,hadd"), CAP (expansions), TIMEOUT_MS, DISTCOST, MOVEBASE, SHOW.
const W: usize = 40;
type Bits = [u64; W];
struct GAct { schema: u32, args: Vec<C>, pre: Vec<u32>, addv: Vec<u32>, add: Bits, del: Bits, cost: f64 }
struct Ground { acts: Vec<GAct>, nfacts: usize, by_pre: Vec<Vec<u32>>, by_first: Vec<Vec<u32>>, free: Vec<u32>, init: Bits, ids: HashMap<(String, Vec<C>), u32>, dynamic: std::collections::HashSet<(String, usize)>, rem0: Vec<u16>, classes: Vec<Vec<Vec<u32>>>, of_act: Vec<Option<(u32, u32)>> }

fn bit(b: &Bits, i: u32) -> bool { (b[(i / 64) as usize] >> (i % 64)) & 1 == 1 }
fn set_bit(b: &mut Bits, i: u32) { b[(i / 64) as usize] |= 1u64 << (i % 64); }

fn ground(st: &State, set: &SchemaSet, ix: &Index, goal: &plant_planner::Goal) -> (Ground, u32, usize) {
    let mut dynamic = std::collections::HashSet::new();
    for s in set.schemas() { for f in s.add_list().iter().chain(s.delete_list()) { dynamic.insert((f.functor().to_string(), f.args().len())); } }
    let mut ids: HashMap<(String, Vec<C>), u32> = HashMap::new();
    let mut names: Vec<&String> = ix.buckets.keys().collect();
    names.sort();
    for f in names { for r in &ix.buckets[f].rows { if dynamic.contains(&(f.clone(), r.args.len())) { let n = ids.len() as u32; ids.insert((f.clone(), r.args.clone()), n); } } }
    // One extra fact stands for "the goal holds"; each way of satisfying the goal becomes a free step that adds it.
    let goal_id = ids.len() as u32;
    let nfacts = ids.len() + 1;
    assert!(nfacts <= W * 64, "too many dynamic facts for the bit set: {nfacts}");
    let empty = Bucket::default();
    let mut acts: Vec<GAct> = Vec::new();
    for (si, s) in set.schemas().iter().enumerate() {
        let pre = s.preconditions();
        let group: Vec<(&[Term], &Bucket)> = pre.iter().map(|p| (p.args(), ix.buckets.get(p.functor()).unwrap_or(&empty))).collect();
        let n = group.len();
        each(&group, &mut vec![false; n], n, &mut Vec::new(), 0.0, 0.0, &mut |env, _, _| {
            let val = |t: &Term| -> Option<C> { match t { Term::Constant(k) => Some(k.clone()), Term::Variable(v) => env.iter().find(|e| e.0 == v).map(|e| e.1.clone()) } };
            let gf = |f: &Fact| -> Option<(String, Vec<C>)> { Some((f.functor().to_string(), f.args().iter().map(&val).collect::<Option<Vec<C>>>()?)) };
            let mut a = GAct { schema: si as u32, args: Vec::new(), pre: Vec::new(), addv: Vec::new(), add: [0; W], del: [0; W], cost: 0.0 };
            for p in pre {
                let k = gf(p).expect("a matched precondition is ground");
                if dynamic.contains(&(k.0.clone(), k.1.len())) { let id = ids[&k]; if !a.pre.contains(&id) { a.pre.push(id); } }
            }
            for f in s.add_list() {
                let Some(k) = gf(f) else { return };
                let id = *ids.get(&k).expect("an add of a relaxed-applicable step is relaxed-reachable");
                if !a.addv.contains(&id) { a.addv.push(id); set_bit(&mut a.add, id); }
            }
            for f in s.delete_list() { let Some(k) = gf(f) else { return }; if let Some(&id) = ids.get(&k) { if !bit(&a.add, id) { set_bit(&mut a.del, id); } } }
            let params: Vec<Term> = s.parameters().iter().map(|p| match env.iter().find(|e| e.0 == p) { Some(e) => Term::Constant(e.1.clone()), None => Term::Variable(p.clone()) }).collect();
            a.args = params.iter().filter_map(|t| if let Term::Constant(c) = t { Some(c.clone()) } else { None }).collect();
            plant_planner::planner::STEP_ARGS.with(|sa| *sa.borrow_mut() = params);
            a.cost = s.cost().evaluate(&Substitution::EMPTY, st).value();
            plant_planner::planner::STEP_ARGS.with(|sa| sa.borrow_mut().clear());
            acts.push(a);
        });
    }
    let mut alts = 0usize;
    {
        let conds = goal.conditions();
        let group: Vec<(&[Term], &Bucket)> = conds.iter().map(|p| (p.args(), ix.buckets.get(p.functor()).unwrap_or(&empty))).collect();
        let n = group.len();
        each(&group, &mut vec![false; n], n, &mut Vec::new(), 0.0, 0.0, &mut |env, _, _| {
            let val = |t: &Term| -> Option<C> { match t { Term::Constant(k) => Some(k.clone()), Term::Variable(v) => env.iter().find(|e| e.0 == v).map(|e| e.1.clone()) } };
            let mut a = GAct { schema: u32::MAX, args: Vec::new(), pre: Vec::new(), addv: vec![goal_id], add: [0; W], del: [0; W], cost: 0.0 };
            set_bit(&mut a.add, goal_id);
            for p in conds {
                let k = (p.functor().to_string(), p.args().iter().map(&val).collect::<Option<Vec<C>>>().expect("a matched goal condition is ground"));
                if dynamic.contains(&(k.0.clone(), k.1.len())) { let id = ids[&k]; if !a.pre.contains(&id) { a.pre.push(id); } }
            }
            alts += 1;
            acts.push(a);
        });
    }
    // PRUNE=1: keep only steps that can contribute to the goal, found by walking back from the goal
    // fact through adds to preconditions. A step outside that set can be dropped from any plan.
    if env("PRUNE", 0) == 1 {
        let mut by_add: Vec<Vec<u32>> = vec![Vec::new(); nfacts];
        for (i, a) in acts.iter().enumerate() { for &f in &a.addv { by_add[f as usize].push(i as u32); } }
        let mut wanted = vec![false; nfacts];
        wanted[goal_id as usize] = true;
        let mut keep = vec![false; acts.len()];
        let mut work = vec![goal_id];
        while let Some(f) = work.pop() {
            for &a in &by_add[f as usize] {
                if keep[a as usize] { continue; }
                keep[a as usize] = true;
                for &p in &acts[a as usize].pre { if !wanted[p as usize] { wanted[p as usize] = true; work.push(p); } }
            }
        }
        let mut i = 0;
        acts.retain(|_| { i += 1; keep[i - 1] });
    }
    // NOCHAIN=<operator>: a trusted declaration that this operator never needs to follow itself.
    // Then one of its steps is worth keeping only if it starts from a fact that holds at the start
    // or that another operator's step needs, and adds a fact another operator's step or the goal needs.
    if let Ok(name) = std::env::var("NOCHAIN") {
        let si = set.schemas().iter().position(|s| s.name() == name).expect("NOCHAIN names an operator") as u32;
        let mut useful = vec![false; nfacts];
        for a in &acts { if a.schema != si { for &p in &a.pre { useful[p as usize] = true; } } }
        let mut start = vec![false; nfacts];
        for f in st.facts() { if let Some(&id) = ids.get(&(f.functor().to_string(), f.args().to_vec())) { start[id as usize] = true; } }
        acts.retain(|a| a.schema != si || (a.addv.iter().any(|f| useful[*f as usize]) && a.pre.iter().all(|p| useful[*p as usize] || start[*p as usize])));
    }
    // SYM=1: interchangeable objects, detected, not declared. Constants no operator or goal names are
    // grouped by refining colours over the initial facts; a group survives only where swapping each
    // member with the first maps the initial facts onto themselves. Per member, `classes` holds the
    // ids of the dynamic facts that mention it, aligned across the group.
    let mut classes: Vec<Vec<Vec<u32>>> = Vec::new();
    let mut of_act: Vec<Option<(u32, u32)>> = vec![None; acts.len()];
    if env("SYM", 0) == 1 {
        use std::hash::{Hash, Hasher};
        let hash = |x: &dyn Fn(&mut std::collections::hash_map::DefaultHasher)| { let mut h = std::collections::hash_map::DefaultHasher::new(); x(&mut h); h.finish() };
        let mut fixed: std::collections::HashSet<C> = std::collections::HashSet::new();
        for s in set.schemas() { for f in s.preconditions().iter().chain(s.add_list()).chain(s.delete_list()) { for a in f.args() { if let Term::Constant(c) = a { fixed.insert(c.clone()); } } } }
        for f in goal.conditions() { for a in f.args() { if let Term::Constant(c) = a { fixed.insert(c.clone()); } } }
        // A host cost function can tell two objects apart in a way no fact shows, so every object
        // that reaches one is kept distinct.
        for a in &acts { if a.schema != u32::MAX && matches!(set.schemas()[a.schema as usize].cost(), plant_planner::ActionCost::Computed(_)) { fixed.extend(a.args.iter().cloned()); } }
        let facts: Vec<(String, Vec<C>)> = st.facts().map(|f| (f.functor().to_string(), f.args().to_vec())).collect();
        let factset: std::collections::HashSet<&(String, Vec<C>)> = facts.iter().collect();
        let mut colour: HashMap<C, u64> = HashMap::new();
        for (_, args) in &facts { for c in args { colour.entry(c.clone()).or_insert_with(|| if fixed.contains(c) { hash(&|h| c.to_string().hash(h)) | 1 } else { 0 }); } }
        for _ in 0..8 {
            let mut bag: HashMap<C, Vec<u64>> = HashMap::new();
            for (f, args) in &facts { for (k, c) in args.iter().enumerate() {
                let others: Vec<u64> = args.iter().enumerate().map(|(j, o)| if j == k { u64::MAX } else { colour[o] }).collect();
                bag.entry(c.clone()).or_default().push(hash(&|h| { f.hash(h); k.hash(h); others.hash(h); }));
            } }
            let mut next = colour.clone();
            for (c, mut b) in bag { if fixed.contains(&c) { continue; } b.sort_unstable(); let old = colour[&c]; next.insert(c, hash(&|h| { old.hash(h); b.hash(h); }) & !1); }
            colour = next;
        }
        let mut groups: HashMap<u64, Vec<C>> = HashMap::new();
        for (c, col) in &colour { if !fixed.contains(c) { groups.entry(*col).or_default().push(c.clone()); } }
        let mut groups: Vec<Vec<C>> = groups.into_values().filter(|g| g.len() > 1).collect();
        for g in &mut groups { g.sort_by_key(|c| c.to_string()); }
        groups.sort_by_key(|g| g[0].to_string());
        let mut member_of: HashMap<C, (u32, u32)> = HashMap::new();
        for g in groups {
            let first = g[0].clone();
            let swaps = |m: &C| facts.iter().filter(|(_, args)| args.contains(m) || args.contains(&first)).all(|(f, args)| {
                let sw: Vec<C> = args.iter().map(|c| if c == m { first.clone() } else if *c == first { m.clone() } else { c.clone() }).collect();
                factset.contains(&(f.clone(), sw))
            });
            let members: Vec<C> = g.iter().filter(|m| **m == first || swaps(m)).cloned().collect();
            if members.len() < 2 { continue; }
            // Slots: the dynamic facts naming a member, keyed by the fact with the member blanked out.
            let mut slots: Vec<std::collections::BTreeMap<String, u32>> = vec![Default::default(); members.len()];
            let mut ok = true;
            for ((f, args), id) in &ids {
                let hits: Vec<usize> = members.iter().enumerate().filter(|(_, m)| args.contains(m)).map(|(i, _)| i).collect();
                if hits.len() > 1 { ok = false; break; }
                if let Some(&i) = hits.first() { slots[i].insert(format!("{f}({})", args.iter().map(|c| if *c == members[i] { "*".to_string() } else { c.to_string() }).collect::<Vec<_>>().join(",")), *id); }
            }
            let keys: Vec<&String> = slots[0].keys().collect();
            if !ok || keys.len() > 64 || slots.iter().any(|s| s.keys().collect::<Vec<_>>() != keys) { continue; }
            let k = classes.len() as u32;
            for (i, m) in members.iter().enumerate() { member_of.insert(m.clone(), (k, i as u32)); }
            classes.push(slots.iter().map(|s| s.values().copied().collect()).collect());
        }
        for (i, a) in acts.iter().enumerate() {
            let hits: Vec<(u32, u32)> = a.args.iter().filter_map(|c| member_of.get(c).copied()).collect();
            if hits.len() == 1 { of_act[i] = Some(hits[0]); }
        }
    }
    let mut by_pre = vec![Vec::new(); nfacts];
    let mut by_first = vec![Vec::new(); nfacts];
    let mut free = Vec::new();
    for (i, a) in acts.iter().enumerate() {
        for &p in &a.pre { by_pre[p as usize].push(i as u32); }
        match a.pre.first() { Some(&p) => by_first[p as usize].push(i as u32), None => free.push(i as u32) }
    }
    let mut init = [0u64; W];
    for f in st.facts() { if let Some(&id) = ids.get(&(f.functor().to_string(), f.args().to_vec())) { set_bit(&mut init, id); } }
    let rem0 = acts.iter().map(|a| a.pre.len() as u16).collect();
    (Ground { acts, nfacts, by_pre, by_first, free, init, ids, dynamic, rem0, classes, of_act }, goal_id, alts)
}

struct Scratch { cost: Vec<f64>, rem: Vec<u16>, acc: Vec<f64>, heap: std::collections::BinaryHeap<std::cmp::Reverse<(u64, u32)>> }

/// Delete relaxation from state `s`: the largest (hmax) or the summed (hadd) cost of the goal facts.
fn estimate(gr: &Ground, s: &Bits, goal: &[u32], sum: bool, sc: &mut Scratch) -> f64 {
    let mut left = goal.iter().filter(|g| !bit(s, **g)).count();
    if left == 0 { return 0.0; }
    sc.cost.iter_mut().for_each(|c| *c = f64::INFINITY);
    sc.rem.copy_from_slice(&gr.rem0);
    if sum { sc.acc.iter_mut().for_each(|c| *c = 0.0); }
    sc.heap.clear();
    for i in 0..gr.nfacts as u32 { if bit(s, i) { sc.cost[i as usize] = 0.0; sc.heap.push(std::cmp::Reverse((0, i))); } }
    for &a in &gr.free {
        let act = &gr.acts[a as usize];
        for &f in &act.addv { if act.cost < sc.cost[f as usize] { sc.cost[f as usize] = act.cost; sc.heap.push(std::cmp::Reverse((act.cost.to_bits(), f))); } }
    }
    while let Some(std::cmp::Reverse((cb, f))) = sc.heap.pop() {
        let c = f64::from_bits(cb);
        if c > sc.cost[f as usize] { continue; }
        if !bit(s, f) && goal.contains(&f) {
            left -= 1;
            if left == 0 { return if sum { goal.iter().map(|g| sc.cost[*g as usize]).sum() } else { c }; }
        }
        for &a in &gr.by_pre[f as usize] {
            let ai = a as usize;
            sc.rem[ai] -= 1;
            if sum { sc.acc[ai] += c; }
            if sc.rem[ai] == 0 {
                let act = &gr.acts[ai];
                let v = if sum { sc.acc[ai] } else { c } + act.cost;
                for &g in &act.addv { if v < sc.cost[g as usize] { sc.cost[g as usize] = v; sc.heap.push(std::cmp::Reverse((v.to_bits(), g))); } }
            }
        }
    }
    f64::INFINITY
}

/// Returns (cost and plan if solved, expansions, estimates computed, nodes created, why it stopped).
fn astar(gr: &Ground, goal: &[u32], hk: u8, cap: usize, deadline: std::time::Instant) -> (Option<(f64, Vec<u32>)>, usize, usize, usize, &'static str) {
    let mut sc = Scratch { cost: vec![0.0; gr.nfacts], rem: vec![0; gr.acts.len()], acc: vec![0.0; gr.acts.len()], heap: std::collections::BinaryHeap::new() };
    let mut nodes: Vec<(Bits, f64, u32, u32)> = vec![(gr.init, 0.0, u32::MAX, u32::MAX)];
    let mut best: HashMap<Bits, f64> = HashMap::new();
    best.insert(gr.init, 0.0);
    let mut heap: std::collections::BinaryHeap<std::cmp::Reverse<(u64, u64, std::cmp::Reverse<u32>, bool)>> = std::collections::BinaryHeap::new();
    heap.push(std::cmp::Reverse((0, 0, std::cmp::Reverse(0), hk == 0)));
    let (mut exp, mut evals) = (0usize, 0usize);
    while let Some(std::cmp::Reverse((fb, hb, std::cmp::Reverse(idx), ev))) = heap.pop() {
        let (s, g, _, _) = nodes[idx as usize];
        if best.get(&s).is_some_and(|&b| b < g) { continue; }
        if goal.iter().all(|x| bit(&s, *x)) {
            let (mut plan, mut i) = (Vec::new(), idx);
            while nodes[i as usize].3 != u32::MAX { plan.push(nodes[i as usize].3); i = nodes[i as usize].2; }
            plan.reverse();
            return (Some((g, plan)), exp, evals, nodes.len(), "solved");
        }
        let mut h = f64::from_bits(hb);
        if !ev {
            h = estimate(gr, &s, goal, hk == 2, &mut sc);
            evals += 1;
            if h.is_infinite() { continue; }
            if g + h > f64::from_bits(fb) + 1e-9 { heap.push(std::cmp::Reverse(((g + h).to_bits(), h.to_bits(), std::cmp::Reverse(idx), true))); continue; }
        }
        exp += 1;
        if exp > cap { return (None, exp, evals, nodes.len(), "limit"); }
        if exp % 256 == 0 && std::time::Instant::now() > deadline { return (None, exp, evals, nodes.len(), "timeout"); }
        // Among interchangeable objects in the same situation in this state, only the first acts.
        let first_like: Vec<Vec<bool>> = gr.classes.iter().map(|members| {
            let mut seen: Vec<u64> = Vec::new();
            members.iter().map(|slots| { let sig = slots.iter().enumerate().fold(0u64, |acc, (j, f)| if bit(&s, *f) { acc | (1 << j) } else { acc }); if seen.contains(&sig) { false } else { seen.push(sig); true } }).collect()
        }).collect();
        let mut apply = |a: u32, nodes: &mut Vec<(Bits, f64, u32, u32)>| {
            if let Some((k, m)) = gr.of_act[a as usize] { if !first_like[k as usize][m as usize] { return; } }
            let act = &gr.acts[a as usize];
            if !act.pre.iter().all(|p| bit(&s, *p)) { return; }
            let mut ns = s;
            for k in 0..W { ns[k] = (ns[k] & !act.del[k]) | act.add[k]; }
            if ns == s { return; }
            let ng = g + act.cost;
            if best.get(&ns).is_some_and(|&b| b <= ng) { return; }
            best.insert(ns, ng);
            nodes.push((ns, ng, idx, a));
            let guess = if hk == 0 { 0.0 } else { (h - act.cost).max(0.0) };
            heap.push(std::cmp::Reverse(((ng + guess).to_bits(), guess.to_bits(), std::cmp::Reverse(nodes.len() as u32 - 1), hk == 0)));
        };
        for &a in &gr.free { apply(a, &mut nodes); }
        for i in 0..gr.nfacts as u32 { if bit(&s, i) { for &a in &gr.by_first[i as usize] { apply(a, &mut nodes); } } }
    }
    (None, exp, evals, nodes.len(), "exhausted")
}

#[test]
fn fwd() {
    let text = std::fs::read_to_string(std::env::var("WORLD").unwrap()).unwrap();
    let goals = std::env::var("GOALS").unwrap();
    let hs = std::env::var("HS").unwrap_or("blind,hmax,hadd".into());
    let cap = env("CAP", 20_000) as usize;
    let world = std::path::Path::new(&std::env::var("WORLD").unwrap()).file_stem().unwrap().to_string_lossy().to_string();
    for goal in goals.split(';').map(str::trim).filter(|g| !g.is_empty()) {
        let d = plant_language::load(&format!("{text}\n?- {goal}.")).unwrap();
        let (st, g) = (d.state(), d.goals()[0].goal());
        let owned;
        let set: &SchemaSet = if env("DISTCOST", 0) == 1 {
            owned = SchemaSet::create(d.schemas().schemas().iter().map(|s| if s.name() == "MoveTo" { s.clone().with_cost(move_cost()) } else { s.clone() })).unwrap_or_else(|_| panic!("schemas"));
            &owned
        } else { d.schemas() };
        let t = std::time::Instant::now();
        let (ix, _, _, _) = relaxed3(st, set);
        let relax_us = t.elapsed().as_micros();
        let (gr, goal_id, alts) = ground(st, set, &ix, g);
        let ground_us = t.elapsed().as_micros();
        let (gids, possible) = (vec![goal_id], alts > 0);
        for h in hs.split(',') {
            let hk = match h { "blind" => 0u8, "hmax" => 1, "hadd" => 2, other => panic!("unknown estimate {other}") };
            let t = std::time::Instant::now();
            let (res, exp, evals, created, why) = if possible { astar(&gr, &gids, hk, cap, t + std::time::Duration::from_millis(env("TIMEOUT_MS", 5_000))) } else { (None, 0, 0, 0, "unreachable") };
            let us = t.elapsed().as_micros();
            let cost = res.as_ref().map_or(format!("FAIL:{why}"), |r| r.0.to_string());
            let steps = if env("SHOW", 0) == 1 { res.as_ref().map_or(String::new(), |r| format!(" plan=[{}]", r.1.iter().map(|a| { let a = &gr.acts[*a as usize]; if a.schema == u32::MAX { return "goal".to_string(); } format!("{}({}):{}", set.schemas()[a.schema as usize].name(), a.args.iter().map(|c| c.to_string()).collect::<Vec<_>>().join(","), a.cost) }).collect::<Vec<_>>().join(" "))) } else { String::new() };
            println!("FWDS {world} | {goal} | h={h} | cost={cost} exp={exp} evals={evals} created={created} us={us} ground_us={ground_us} relax_us={relax_us} acts={} facts={} alts={alts} classes={}/{}{steps}", gr.acts.len(), gr.nfacts, gr.classes.len(), gr.classes.iter().map(Vec::len).sum::<usize>());
        }
    }
}

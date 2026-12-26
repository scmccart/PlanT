// AUDIT harness: hand-written worlds, every goal of 1..=3 atoms from a pool, checked against an
// exhaustive forward search of the whole reachable state space.
#![allow(warnings, clippy::all, clippy::pedantic)]

use std::collections::{BinaryHeap, HashMap};

use plant_fact_store::State;
use plant_planner::planner::{CLOSED, KHIT, KLIMIT, MODE, PENALTY, RULE};
use plant_planner::{Goal, OperatorSchema, PlanValidity, PlannerOptions, PlanningFailureKind as K, SchemaSet};
use plant_unification::{Fact, GroundFact, Substitution};

fn key(st: &State) -> Vec<String> {
    let mut v: Vec<String> = st.facts().map(|f| f.to_string()).collect();
    v.sort();
    v
}

fn instances(st: &State, s: &OperatorSchema, i: usize, theta: Substitution, out: &mut Vec<Substitution>) {
    if i == s.preconditions().len() {
        out.push(theta);
        return;
    }
    let ms: Vec<_> = st.matches(&s.preconditions()[i], &theta, None).collect();
    for m in ms {
        instances(st, s, i + 1, m.bindings, out);
    }
}

/// Every reachable state with its cheapest cost from the start, or None past `limit` states.
fn reachable(st: &State, set: &SchemaSet, limit: usize) -> Option<Vec<(State, u64)>> {
    let mut dist: HashMap<Vec<String>, u64> = HashMap::new();
    let mut states: Vec<State> = vec![st.clone()];
    let mut heap = BinaryHeap::new();
    dist.insert(key(st), 0);
    heap.push(std::cmp::Reverse((0u64, 0usize)));
    let mut done: Vec<Option<u64>> = vec![None];
    while let Some(std::cmp::Reverse((d, i))) = heap.pop() {
        if done[i].is_some() {
            continue;
        }
        done[i] = Some(d);
        let cur = states[i].clone();
        for s in set.schemas() {
            let mut thetas = Vec::new();
            instances(&cur, s, 0, Substitution::EMPTY, &mut thetas);
            for th in thetas {
                let g = |fs: &[Fact]| -> Option<Vec<GroundFact>> { fs.iter().map(|f| th.apply_fact(f).to_ground()).collect() };
                let (Some(adds), Some(dels)) = (g(s.add_list()), g(s.delete_list())) else { continue };
                let next = cur.apply(dels, adds);
                let nd = d + (s.cost().evaluate(&th, &cur).value() * 1000.0) as u64;
                let k = key(&next);
                match dist.get(&k) {
                    Some(&old) if old <= nd => {}
                    _ => {
                        dist.insert(k, nd);
                        states.push(next);
                        done.push(None);
                        if states.len() > limit {
                            return None;
                        }
                        heap.push(std::cmp::Reverse((nd, states.len() - 1)));
                    }
                }
            }
        }
    }
    // Keep the cheapest entry per distinct state.
    let mut best: HashMap<Vec<String>, (State, u64)> = HashMap::new();
    for (s, d) in states.into_iter().zip(done) {
        if let Some(d) = d {
            let k = key(&s);
            if best.get(&k).is_none_or(|b| d < b.1) {
                best.insert(k, (s, d));
            }
        }
    }
    Some(best.into_values().collect())
}

#[derive(Clone)]
struct Cfg { name: &'static str, rule: u8, mode: u8, k: u32, closed: bool, pen: f64, branch: bool, widen: &'static [u32] }
const BASE_CFG: Cfg = Cfg { name: "today", rule: 0, mode: 0, k: u32::MAX, closed: false, pen: 0.0, branch: false, widen: &[] };

fn cfgs() -> Vec<Cfg> {
    let all = vec![
        BASE_CFG,
        Cfg { name: "proposal19", rule: 19, ..BASE_CFG },
        Cfg { name: "tiedbranch", branch: true, ..BASE_CFG },
        Cfg { name: "naive-all", mode: 1, ..BASE_CFG },
        Cfg { name: "complete", mode: 2, ..BASE_CFG },
        Cfg { name: "complete+tt", mode: 2, closed: true, ..BASE_CFG },
        Cfg { name: "pen1+tt", mode: 2, closed: true, pen: 1.0, ..BASE_CFG },
        Cfg { name: "pen3+tt", mode: 2, closed: true, pen: 3.0, ..BASE_CFG },
        Cfg { name: "widen0-1-2-inf+tt", mode: 2, closed: true, widen: &[0, 1, 2, u32::MAX], ..BASE_CFG },
        Cfg { name: "widen0-inf+tt", mode: 2, closed: true, widen: &[0, u32::MAX], ..BASE_CFG },
        Cfg { name: "widenB+tt", mode: 2, closed: true, widen: &[0, 1, 2, u32::MAX], ..BASE_CFG },
        Cfg { name: "widenB", mode: 2, closed: false, widen: &[0, 1, 2, u32::MAX], ..BASE_CFG },
        Cfg { name: "pen3", mode: 2, closed: false, pen: 3.0, ..BASE_CFG },
        Cfg { name: "pen10+tt", mode: 2, closed: true, pen: 10.0, ..BASE_CFG },
        Cfg { name: "today+tt", closed: true, ..BASE_CFG },
    ];
    match std::env::var("CFGS") {
        Ok(list) => { let want: Vec<&str> = list.split(',').collect(); all.into_iter().filter(|c| c.name == "today" || want.contains(&c.name)).collect() }
        Err(_) => all,
    }
}

#[derive(Clone, Copy)]
struct Res { cost: Option<u64>, nodes: u64, valid: bool, kind: u8, micros: u64 }

fn once(st: &State, set: &SchemaSet, g: &Goal, c: &Cfg, k: u32, len: Option<usize>, budget: u64) -> (Result<(u64, bool), K>, u64, bool) {
    if let Ok(v) = std::env::var("INV") { plant_planner::planner::INVS.with(|i| *i.borrow_mut() = v.split(',').filter(|x| !x.is_empty()).map(|x| { let p: Vec<&str> = x.split('/').collect(); (p[0].to_string(), p[1].parse().unwrap(), p[2].parse().unwrap()) }).collect()); }
    if let Ok(v) = std::env::var("MUTEX") { plant_planner::planner::MUTEX.with(|i| *i.borrow_mut() = v.split(',').filter(|x| !x.is_empty()).map(|x| { let p: Vec<&str> = x.split(':').collect(); (p[0].to_string(), p[1].to_string()) }).collect()); }
    plant_planner::planner::TIE.with(|t| t.set(env("TIE", 0) as u8));
    RULE.with(|r| r.set(c.rule)); MODE.with(|m| m.set(c.mode)); KLIMIT.with(|x| x.set(k)); CLOSED.with(|x| x.set(c.closed)); PENALTY.with(|x| x.set(c.pen));
    let o = PlannerOptions::default().with_max_iterations(Some(budget)).with_max_plan_length(len.map(|l| l as _)).with_branch_over_tied_conditions(c.branch).with_timeout(Some(std::time::Duration::from_millis(env("TIMEOUT_MS", 10_000))));
    let r = match plant_planner::plan(st, set, g, &o) {
        Ok(s) => (Ok(((s.plan().total_cost().value() * 1000.0) as u64, s.plan().validate(st) == PlanValidity::Valid)), s.diagnostics().nodes_expanded()),
        Err(e) => (Err(e.kind()), e.diagnostics().nodes_expanded()),
    };
    (r.0, r.1, KHIT.with(|x| x.get()))
}

fn run_cfg(st: &State, set: &SchemaSet, g: &Goal, c: &Cfg, len: Option<usize>, cap: u64) -> Res {
    let t = std::time::Instant::now();
    let ks: Vec<u32> = if c.widen.is_empty() { vec![c.k] } else { c.widen.to_vec() };
    let mut used = 0u64; let mut last = K::SearchExhausted;
    for k in ks {
        if used >= cap { last = K::IterationLimitReached; break; }
        let slice = if c.name.starts_with("widenB") && k != u32::MAX { (cap / if k < 2 { 8 } else { 4 }).min(cap - used) } else { cap - used };
        let (r, n, khit) = once(st, set, g, c, k, len, slice);
        used += n;
        match r {
            Ok((cost, valid)) => return Res { cost: Some(cost), nodes: used, valid, kind: 0, micros: t.elapsed().as_micros() as u64 },
            Err(kind) => { last = kind; if kind == K::TimeoutReached { break; } if kind == K::IterationLimitReached { if slice == cap - (used - n) { break; } else { continue; } } if !khit { break; } }
        }
    }
    let kind = match last { K::SearchExhausted => 1, K::IterationLimitReached | K::TimeoutReached => 2, K::UngroundPlanStep => 3, _ => 4 };
    Res { cost: None, nodes: used, valid: true, kind, micros: t.elapsed().as_micros() as u64 }
}

fn env(k: &str, d: u64) -> u64 { std::env::var(k).ok().and_then(|s| s.parse().ok()).unwrap_or(d) }

struct Row { world: String, goal: String, best: Option<u64>, res: Vec<Res>, fwd: Option<(bool, bool, usize, u128)> }

fn report(label: &str, cs: &[Cfg], rows: &[&Row]) {
    if let Some(fw) = rows.iter().map(|r| r.fwd).collect::<Option<Vec<_>>>() { let s: Vec<_> = fw.iter().collect(); println!("   forward search: solved {} proved-impossible {} limit {} states_expanded {} us {}", s.iter().filter(|f| f.0).count(), s.iter().filter(|f| f.1).count(), s.iter().filter(|f| !f.0 && !f.1).count(), s.iter().map(|f| f.2).sum::<usize>(), s.iter().map(|f| f.3).sum::<u128>()); }
    let solvable: Vec<&&Row> = rows.iter().filter(|r| r.best.is_some()).collect();
    let impossible: Vec<&&Row> = rows.iter().filter(|r| r.best.is_none()).collect();
    println!("== {label}: goals={} solvable={} impossible={}", rows.len(), solvable.len(), impossible.len());
    println!("{:<20} {:>6} {:>6} {:>5} {:>7} {:>8} {:>14} {:>10} {:>5} {:>5} {:>5} {:>12} {:>8} {:>9} {:>8}", "config", "solved", "gained", "lost", "optimal", "INVALID", "nodes_common", "worst_x", "exh", "cap", "ungr", "imp_nodes", "imp_cap", "imp_solved", "ms");
    for (i, c) in cs.iter().enumerate() {
        let (mut solved, mut gained, mut lost, mut optimal, mut invalid) = (0, 0, 0, 0, 0);
        let (mut nb, mut nv, mut micros) = (0u64, 0u64, 0u64);
        let mut kinds = [0usize; 5]; let mut worst = 0f64;
        for r in &solvable {
            let (b, v) = (&r.res[0], &r.res[i]);
            micros += v.micros; kinds[v.kind as usize] += 1;
            if v.cost.is_some() { solved += 1; if !v.valid || v.cost < r.best { invalid += 1; } if v.cost == r.best { optimal += 1; } }
            match (b.cost, v.cost) {
                (Some(_), None) => lost += 1,
                (None, Some(_)) => gained += 1,
                (Some(_), Some(_)) => { nb += b.nodes; nv += v.nodes; worst = worst.max(v.nodes as f64 / b.nodes.max(1) as f64); }
                _ => {}
            }
        }
        let (mut imp_nodes, mut imp_cap, mut imp_solved) = (0u64, 0, 0);
        for r in &impossible { let v = &r.res[i]; micros += v.micros; imp_nodes += v.nodes; if v.kind == 2 { imp_cap += 1; } if v.cost.is_some() { imp_solved += 1; } }
        println!("{:<20} {:>6} {:>6} {:>5} {:>7} {:>8} {:>14} {:>10.1} {:>5} {:>5} {:>5} {:>12} {:>8} {:>9} {:>8}", c.name, solved, gained, lost, optimal, invalid + imp_solved, format!("{nb}->{nv}"), worst, kinds[1], kinds[2], kinds[3], imp_nodes, imp_cap, imp_solved, micros / 1000);
    }
}

#[test]
fn worlds() {
    let dir = std::env::var("WORLDS").unwrap();
    let cap = env("CAP", 20_000);
    let len = match env("LEN", 0) { 0 => None, l => Some(l as usize) };
    let maxk = env("MAXK", 3) as usize;
    let cs = cfgs();
    let mut names: Vec<String> = std::fs::read_dir(&dir).unwrap().filter_map(|e| { let p = e.unwrap().path(); (p.extension()? == "plant").then(|| p.file_stem().unwrap().to_string_lossy().to_string()) }).collect();
    names.sort();
    if let Ok(only) = std::env::var("ONLY") { names.retain(|n| only.split(',').any(|o| o == n)); }
    let mut rows: Vec<Row> = Vec::new();
    for name in &names {
        let text = std::fs::read_to_string(format!("{dir}/{name}.plant")).unwrap();
        let pool: Vec<String> = std::fs::read_to_string(format!("{dir}/{name}.goals")).unwrap().lines().map(str::trim).filter(|l| !l.is_empty()).map(String::from).collect();
        let base = plant_language::load(&text).unwrap_or_else(|e| panic!("{name}: {e:?}"));
        let reach = reachable(base.state(), base.schemas(), 400_000).unwrap_or_else(|| panic!("{name}: state space too large"));
        println!("world {name}: reachable states {}", reach.len());
        let n = pool.len();
        let mut subsets: Vec<Vec<usize>> = Vec::new();
        for a in 0..n { subsets.push(vec![a]); if maxk >= 2 { for b in a + 1..n { subsets.push(vec![a, b]); if maxk >= 3 { for c in b + 1..n { subsets.push(vec![a, b, c]); } } } } }
        let jobs: Vec<String> = subsets.iter().map(|s| s.iter().map(|&i| pool[i].clone()).collect::<Vec<_>>().join(", ")).collect();
        let threads = env("THREADS", 6) as usize;
        let chunks: Vec<Vec<String>> = (0..threads).map(|t| jobs.iter().skip(t).step_by(threads).cloned().collect()).collect();
        let (text, reach, cs_ref) = (&text, &reach, &cs);
        let mut got: Vec<Row> = std::thread::scope(|sc| {
            let hs: Vec<_> = chunks.into_iter().map(|chunk| sc.spawn(move || {
                let mut out = Vec::new();
                for goal in chunk {
                    let d = plant_language::load(&format!("{text}\n?- {goal}.")).unwrap_or_else(|e| panic!("{goal}: {e:?}"));
                    let g = d.goals()[0].goal();
                    if g.is_satisfied_by(d.state()).is_some() { continue; }
                    let best = reach.iter().filter(|(s, _)| g.is_satisfied_by(s).is_some()).map(|(_, c)| *c).min();
                    let res = cs_ref.iter().map(|c| run_cfg(d.state(), d.schemas(), g, c, len, cap)).collect();
                    let t = std::time::Instant::now();
                    let (f, exp, imp) = forward(d.state(), d.schemas(), g, 200_000);
                    assert_eq!(f.map(|x| x.0), best, "forward search disagrees with the oracle on {goal}");
                    let fwd = Some((f.is_some(), imp, exp, t.elapsed().as_micros()));
                    out.push(Row { world: String::new(), goal, best, res, fwd });
                }
                out
            })).collect();
            hs.into_iter().flat_map(|h| h.join().unwrap()).collect()
        });
        for r in &mut got { r.world = name.clone(); }
        got.sort_by(|a, b| a.goal.cmp(&b.goal));
        report(name, &cs, &got.iter().collect::<Vec<_>>());
        rows.extend(got);
    }
    report("ALL WORLDS", &cs, &rows.iter().collect::<Vec<_>>());
    if env("DUMP", 0) == 1 {
        for r in &rows { println!("ROW {} | {} | best={:?} | {}", r.world, r.goal, r.best, r.res.iter().zip(&cs).map(|(x, c)| format!("{}={:?}/{}/{}", c.name, x.cost, x.nodes, x.kind)).collect::<Vec<_>>().join(" ")); }
    }
}

#[test]
fn pins() {
    let trees: String = (0..20).map(|i| format!("mature(tree{i}). ")).collect();
    let lumber = std::fs::read_to_string(format!("{}/lumberjack.plant", std::env::var("WORLDS").unwrap())).unwrap();
    let kitchen = std::fs::read_to_string(format!("{}/kitchen.plant", std::env::var("WORLDS").unwrap())).unwrap();
    let cases: Vec<(&str, String)> = vec![
        ("part-and-tool", "raw.\noperator MakePart needs raw adds part.\noperator MakeTool needs part adds tool drops part.\n?- part, tool.".into()),
        ("look-ahead-limit (proposal's loss)", "operator MakeB cost 2 adds b.\noperator MakeA cost 1 adds a drops b.\noperator Recycle cost 1 needs a adds b.\noperator Finish cost 1 needs b adds done.\n?- done, a.".into()),
        ("selection-commitment-boundary", "operator Mark(?x) adds marked(?x) drops ready.\noperator PrepA adds ready.\noperator PrepB adds ready.\n?- marked(a), ready.".into()),
        ("fetch-and-return", "at(yard). path(yard, shop). path(shop, home).\noperator Walk(?x, ?y) needs at(?x), path(?x, ?y) adds at(?y) drops at(?x).\noperator PickUp needs at(shop) adds has(item).\n?- has(item), at(home).".into()),
        ("consume-and-restore", "key.\noperator Use needs key adds item drops key.\noperator Return adds key.\noperator Op2 needs item, key adds done.\n?- done.".into()),
        ("reuse-beyond-selection", "mature(tree0). axeAvailable.\noperator GetAxe cost 2 needs axeAvailable adds hasAxe.\noperator ChopLog(?tree) cost 4 needs mature(?tree), hasAxe adds log(?tree), felled(?tree) drops mature(?tree).\noperator MakePlank(?log) needs log(?log) adds plank(?log).\noperator MakeFirewood(?plank) needs plank(?plank) adds hasFirewood.\n?- hasFirewood, felled(tree0).".into()),
        ("woodcutter-three-condition", format!("{trees}axeAvailable.\noperator GetAxe cost 2 needs axeAvailable adds hasAxe.\noperator ChopLog(?tree) cost 4 needs mature(?tree), hasAxe adds log(?tree), felled(?tree) drops mature(?tree).\noperator MakeFirewood(?log) needs log(?log) adds hasFirewood.\n?- hasFirewood, felled(tree7), hasAxe.")),
        ("sussman (corpus form)", "onTable(a). on(c, a). onTable(b). clear(b). clear(c).\noperator MoveToTable(?x, ?y) needs on(?x, ?y), clear(?x) adds onTable(?x), clear(?y) drops on(?x, ?y).\noperator MoveFromTable(?x, ?z) needs onTable(?x), clear(?x), clear(?z) adds on(?x, ?z) drops onTable(?x), clear(?z).\noperator Move(?x, ?y, ?z) needs on(?x, ?y), clear(?x), clear(?z) adds on(?x, ?z), clear(?y) drops on(?x, ?y), clear(?z).\n?- on(a, b), on(b, c).".into()),
        ("lumberjack: cabinRepaired, firewood(?t)", format!("{lumber}\n?- cabinRepaired, firewood(?t).")),
        ("lumberjack: fed, cabinRepaired, firewood(?t)", format!("{lumber}\n?- fed, cabinRepaired, firewood(?t).")),
        ("kitchen: have(friedEgg), stoveOn", format!("{kitchen}\n?- have(friedEgg), stoveOn.")),
        ("kitchen: have(egg), have(batter)", format!("{kitchen}\n?- have(egg), have(batter).")),
        ("kitchen: fed, stoveOff", format!("{kitchen}\n?- fed, stoveOff.")),
    ];
    let cs = cfgs();
    let cap = env("CAP", 20_000);
    for (name, text) in &cases {
        let d = plant_language::load(text).unwrap_or_else(|e| panic!("{name}: {e:?}"));
        let g = d.goals()[0].goal();
        let best = reachable(d.state(), d.schemas(), 400_000).map(|r| r.iter().filter(|(s, _)| g.is_satisfied_by(s).is_some()).map(|(_, c)| *c / 1000).min());
        print!("PIN {name:<46} best={:<10}", match best { Some(Some(b)) => b.to_string(), Some(None) => "impossible".into(), None => "?".into() });
        for c in &cs {
            let r = run_cfg(d.state(), d.schemas(), g, c, None, cap);
            let cell = match r.cost { Some(x) => format!("{}/{}n", x / 1000, r.nodes), None => format!("{}/{}n", ["", "EXH", "CAP", "UNGR", "?"][r.kind as usize], r.nodes) };
            print!(" | {}={cell}{}", c.name, if r.valid { "" } else { " INVALID" });
        }
        println!();
    }
}

#[test]
fn one() {
    let text = std::fs::read_to_string(std::env::var("WORLD").unwrap()).unwrap();
    let goal = std::env::var("GOAL").unwrap();
    let d = plant_language::load(&format!("{text}\n?- {goal}.")).unwrap();
    let g = d.goals()[0].goal();
    for c in cfgs() {
        let r = run_cfg(d.state(), d.schemas(), g, &c, None, env("CAP", 20_000));
        println!("ONE {goal} | {} = {:?} nodes {} kind {} ms {}", c.name, r.cost, r.nodes, r.kind, r.micros / 1000);
    }
}

// ---------------------------------------------------------------- plain forward uniform-cost search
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

/// Goal-directed forward uniform-cost search from the initial state. Returns (optimal cost in
/// thousandths, plan length, states expanded, proved_impossible). Stops at `limit` expansions.
fn forward(st: &State, set: &SchemaSet, goal: &Goal, limit: usize) -> (Option<(u64, usize)>, usize, bool) {
    let mut best: HashMap<(u64, u64), u64> = HashMap::new();
    let mut heap: BinaryHeap<std::cmp::Reverse<(u64, usize)>> = BinaryHeap::new();
    let mut arena: Vec<(State, usize)> = vec![(st.clone(), 0)];
    best.insert(fingerprint(st), 0);
    heap.push(std::cmp::Reverse((0, 0)));
    let mut expanded = 0usize;
    while let Some(std::cmp::Reverse((d, i))) = heap.pop() {
        let (cur, depth) = arena[i].clone();
        if best.get(&fingerprint(&cur)).is_some_and(|&b| b < d) { continue; }
        if goal.is_satisfied_by(&cur).is_some() { return (Some((d, depth)), expanded, false); }
        expanded += 1;
        if expanded > limit { return (None, expanded, false); }
        for s in set.schemas() {
            let mut thetas = Vec::new();
            instances(&cur, s, 0, Substitution::EMPTY, &mut thetas);
            for th in thetas {
                let g = |fs: &[Fact]| -> Option<Vec<GroundFact>> { fs.iter().map(|f| th.apply_fact(f).to_ground()).collect() };
                let (Some(adds), Some(dels)) = (g(s.add_list()), g(s.delete_list())) else { continue };
                let next = cur.apply(dels, adds);
                let nd = d + (s.cost().evaluate(&th, &cur).value() * 1000.0) as u64;
                let k = fingerprint(&next);
                if best.get(&k).is_some_and(|&b| b <= nd) { continue; }
                best.insert(k, nd);
                arena.push((next, depth + 1));
                heap.push(std::cmp::Reverse((nd, arena.len() - 1)));
            }
        }
    }
    (None, expanded, true)
}

/// Every converted corpus scenario: today's planner, the audit variants, and plain forward search.
#[test]
fn corpus() {
    let dir = std::env::var("CORPUS_PLANT").unwrap();
    let mut names: Vec<String> = std::fs::read_dir(&dir).unwrap().filter_map(|e| { let p = e.unwrap().path(); (p.extension()? == "plant").then(|| p.file_stem().unwrap().to_string_lossy().to_string()) }).collect();
    names.sort();
    let cs = cfgs();
    for name in &names {
        let text = std::fs::read_to_string(format!("{dir}/{name}.plant")).unwrap();
        let goal = std::fs::read_to_string(format!("{dir}/{name}.goal")).unwrap();
        let expect = std::fs::read_to_string(format!("{dir}/{name}.expect")).unwrap();
        let d = match plant_language::load(&format!("{text}\n?- {}.", goal.trim())) { Ok(d) => d, Err(e) => { println!("CORPUS {name} | LOAD FAILED"); continue; } };
        let g = d.goals()[0].goal();
        let t = std::time::Instant::now();
        let (f, exp, imp) = forward(d.state(), d.schemas(), g, env("FLIMIT", 50_000) as usize);
        let fms = t.elapsed().as_micros();
        let fcell = match f { Some((c, l)) => format!("{}/len{}/{}st/{}us", c / 1000, l, exp, fms), None => format!("{}/{}st/{}us", if imp { "IMPOSSIBLE" } else { "LIMIT" }, exp, fms) };
        print!("CORPUS {name:<58} facts={:<4} forward={fcell:<28}", d.state().len());
        for c in &cs {
            let r = run_cfg(d.state(), d.schemas(), g, c, None, env("CAP", 20_000));
            let cell = match r.cost { Some(x) => format!("{}/{}n/{}us", x / 1000, r.nodes, r.micros), None => format!("{}/{}n/{}us", ["", "EXH", "CAP", "UNGR", "?"][r.kind as usize], r.nodes, r.micros) };
            print!(" | {}={cell}", c.name);
        }
        println!();
    }
}

/// How many children and rejections one expansion produces, for today's planner on one goal.
#[test]
fn fanout() {
    use plant_planner::SearchEvent as E;
    use std::sync::{Arc, Mutex};
    let text = std::fs::read_to_string(std::env::var("WORLD").unwrap()).unwrap();
    let goal = std::env::var("GOAL").unwrap();
    let d = plant_language::load(&format!("{text}\n?- {goal}.")).unwrap();
    // per expansion: (open size, created, rejected)
    let log: Arc<Mutex<Vec<(usize, usize, usize)>>> = Arc::new(Mutex::new(Vec::new()));
    let sizes: Arc<Mutex<HashMap<u64, usize>>> = Arc::new(Mutex::new(HashMap::new()));
    let (l2, s2) = (log.clone(), sizes.clone());
    MODE.with(|m| m.set(0)); RULE.with(|m| m.set(0)); CLOSED.with(|m| m.set(false)); PENALTY.with(|m| m.set(0.0));
    let o = PlannerOptions::default().with_max_iterations(Some(env("CAP", 2000))).with_observer(Some(Arc::new(move |e: &E| match e {
        E::NodeCreated { node, open, .. } => { s2.lock().unwrap().insert(*node, open.len()); if let Some(x) = l2.lock().unwrap().last_mut() { x.1 += 1; } }
        E::NodeExpanded { node } => { let n = s2.lock().unwrap().get(node).copied().unwrap_or(0); l2.lock().unwrap().push((n, 0, 0)); }
        E::CandidateRejected { .. } => { if let Some(x) = l2.lock().unwrap().last_mut() { x.2 += 1; } }
        _ => {}
    })));
    let t = std::time::Instant::now();
    let r = plant_planner::plan(d.state(), d.schemas(), d.goals()[0].goal(), &o);
    let ms = t.elapsed().as_millis();
    let log = log.lock().unwrap();
    let n = log.len().max(1);
    let created: usize = log.iter().map(|x| x.1).sum(); let rejected: usize = log.iter().map(|x| x.2).sum();
    let maxc = log.iter().map(|x| x.1 + x.2).max().unwrap_or(0); let maxopen = log.iter().map(|x| x.0).max().unwrap_or(0);
    println!("FANOUT {goal}: ok={} expansions={n} ms={ms} children_created={created} candidates_rejected={rejected} avg_branches_per_expansion={:.1} max_branches_in_one_expansion={maxc} max_open_conditions={maxopen}", r.is_ok(), (created + rejected) as f64 / n as f64);
    for q in [0usize, 1, 2, 3] { let lo = n * q / 4; let hi = (n * (q + 1) / 4).max(lo + 1).min(n); let seg = &log[lo..hi]; println!("   quarter {}: avg open {:.1}, avg branches {:.1}", q + 1, seg.iter().map(|x| x.0).sum::<usize>() as f64 / seg.len() as f64, seg.iter().map(|x| x.1 + x.2).sum::<usize>() as f64 / seg.len() as f64); }
}

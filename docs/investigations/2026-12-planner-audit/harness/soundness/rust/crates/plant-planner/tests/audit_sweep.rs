//! Soundness audit sweeps (independent generator + independent oracle, see `audit_common`).
//!
//! ```text
//! export CARGO_TARGET_DIR=/tmp/plant-audit-sound-target
//! AUDIT_N=20000 cargo test --offline -p plant-planner --test audit_sweep -- --ignored --nocapture soundness_sweep
//! ```
//! Env: AUDIT_N (worlds), AUDIT_BASE (first seed), AUDIT_THREADS (<=5), AUDIT_ITERS (maxIterations),
//! AUDIT_OUT (directory for failing worlds).
#![allow(missing_docs, clippy::all, clippy::pedantic)]

mod audit_common;

use std::collections::BTreeMap;

use audit_common::*;

#[derive(Default, Debug, Clone)]
struct Stats {
    worlds: u64,
    rejected: u64,
    runs: u64,
    plans: u64,
    empty_plans: u64,
    by_len: BTreeMap<usize, u64>,
    fails: BTreeMap<String, u64>,
    unsound: u64,
    panics: u64,
    nodes: u64,
    // coverage of the features this audit was asked to stress, counted over RETURNED plans
    plans_repeat_schema: u64,
    plans_hidden_var_step: u64,
    plans_hidden_var_delete: u64,
    plans_del_readd_step: u64,
    plans_repeated_var_step: u64,
    plans_var_goal: u64,
    plans_shared_var_goal: u64,
    plans_dup_goal: u64,
    plans_len_ge6: u64,
    findings: Vec<String>,
    skipped: u64,
    heavy: Vec<String>,
    /// returned plans on which the repository's validate/simulate and the audit oracle disagree
    checker_disagreements: u64,
}

impl Stats {
    fn merge(&mut self, o: Stats) {
        self.worlds += o.worlds;
        self.rejected += o.rejected;
        self.runs += o.runs;
        self.plans += o.plans;
        self.empty_plans += o.empty_plans;
        for (k, v) in o.by_len {
            *self.by_len.entry(k).or_default() += v;
        }
        for (k, v) in o.fails {
            *self.fails.entry(k).or_default() += v;
        }
        self.unsound += o.unsound;
        self.panics += o.panics;
        self.nodes += o.nodes;
        self.plans_repeat_schema += o.plans_repeat_schema;
        self.plans_hidden_var_step += o.plans_hidden_var_step;
        self.plans_hidden_var_delete += o.plans_hidden_var_delete;
        self.plans_del_readd_step += o.plans_del_readd_step;
        self.plans_repeated_var_step += o.plans_repeated_var_step;
        self.plans_var_goal += o.plans_var_goal;
        self.plans_shared_var_goal += o.plans_shared_var_goal;
        self.plans_dup_goal += o.plans_dup_goal;
        self.plans_len_ge6 += o.plans_len_ge6;
        self.findings.extend(o.findings);
        self.skipped += o.skipped;
        self.checker_disagreements += o.checker_disagreements;
        self.heavy.extend(o.heavy);
    }
}

fn has_repeated_var(a: &Atom) -> bool {
    let vs: Vec<&String> = a.vars().collect();
    vs.iter().enumerate().any(|(i, v)| vs[..i].contains(v))
}

fn tally_features(w: &World, steps: &[RStep], st: &mut Stats) {
    let mut names: Vec<&str> = steps.iter().map(|s| s.name.as_str()).collect();
    names.sort_unstable();
    if names.windows(2).any(|p| p[0] == p[1]) {
        st.plans_repeat_schema += 1;
    }
    let used: Vec<&Sch> = steps.iter().filter_map(|s| w.schemas.iter().find(|x| x.name == s.name)).collect();
    if used.iter().any(|s| s.pre.iter().flat_map(Atom::vars).any(|v| !s.params.contains(v))) {
        st.plans_hidden_var_step += 1;
    }
    if used.iter().any(|s| s.del.iter().flat_map(Atom::vars).any(|v| !s.params.contains(v))) {
        st.plans_hidden_var_delete += 1;
    }
    if steps.iter().any(|s| s.del.iter().any(|d| s.add.contains(d))) {
        st.plans_del_readd_step += 1;
    }
    if used.iter().any(|s| s.pre.iter().chain(&s.add).chain(&s.del).any(has_repeated_var)) {
        st.plans_repeated_var_step += 1;
    }
    let gvars: Vec<&String> = w.goal.iter().flat_map(Atom::vars).collect();
    if !gvars.is_empty() {
        st.plans_var_goal += 1;
    }
    let shared = w.goal.iter().enumerate().any(|(i, a)| {
        a.vars().any(|v| w.goal.iter().enumerate().any(|(j, b)| i != j && b.vars().any(|u| u == v)))
    });
    if shared {
        st.plans_shared_var_goal += 1;
    }
    if w.goal.iter().enumerate().any(|(i, a)| w.goal[..i].contains(a)) {
        st.plans_dup_goal += 1;
    }
    if steps.len() >= 6 {
        st.plans_len_ge6 += 1;
    }
}

fn out_dir() -> std::path::PathBuf {
    let dir = std::env::var("AUDIT_OUT").unwrap_or_else(|_| "/tmp/plant-audit-sound-findings".into());
    std::fs::create_dir_all(&dir).unwrap();
    dir.into()
}

/// Resident set size of this process, MiB.
fn rss_mb() -> u64 {
    std::fs::read_to_string("/proc/self/statm")
        .ok()
        .and_then(|s| s.split_whitespace().nth(1).and_then(|p| p.parse::<u64>().ok()))
        .map_or(0, |pages| pages * 4096 / (1024 * 1024))
}

fn peak_rss_mb() -> u64 {
    std::fs::read_to_string("/proc/self/status")
        .ok()
        .and_then(|s| s.lines().find(|l| l.starts_with("VmHWM:")).and_then(|l| l.split_whitespace().nth(1).and_then(|k| k.parse::<u64>().ok())))
        .map_or(0, |kb| kb / 1024)
}

/// Leaves "which world is this thread on" on disk, so a run killed by the memory cap can be
/// traced to a seed.
fn mark(note: &str) {
    let path = out_dir().join(format!("progress-{}-{:?}.txt", std::process::id(), std::thread::current().id()));
    let _ = std::fs::write(path, note);
}

fn skip_list() -> Vec<u64> {
    std::env::var("AUDIT_SKIP").unwrap_or_default().split(',').filter_map(|s| s.trim().parse().ok()).collect()
}

fn sweep_seed(seed: u64, iters: u64, st: &mut Stats) {
    if skip_list().contains(&seed) {
        st.skipped += 1;
        return;
    }
    let (w, _info) = generate(seed);
    st.worlds += 1;
    if build_schemas(&w).is_err() {
        st.rejected += 1;
        return;
    }
    for branch in [false, true] {
        let cfg = Cfg { branch, total_order: false, max_iter: iters };
        mark(&format!("seed {seed} branch {branch}"));
        let run = run_world(&w, cfg).unwrap();
        st.runs += 1;
        st.nodes += run.nodes;
        let rss = rss_mb();
        if rss > env_u64("AUDIT_RSS_MB", 300) && st.heavy.len() < 200 {
            st.heavy.push(format!("seed {seed} branch {branch} process-rss {rss} MiB after run ({} nodes)", run.nodes));
        }
        match &run.outcome {
            Outcome::Plan { steps, .. } => {
                st.plans += 1;
                if steps.is_empty() {
                    st.empty_plans += 1;
                }
                *st.by_len.entry(steps.len()).or_default() += 1;
                tally_features(&w, steps, st);
            }
            Outcome::Fail { kind, .. } => *st.fails.entry(kind.clone()).or_default() += 1,
            Outcome::Panic(_) => st.panics += 1,
        }
        if let Some(repo_valid) = run.repo_valid {
            if repo_valid != verdict(&w, &run).is_ok() {
                st.checker_disagreements += 1;
                eprintln!("CHECKER DISAGREEMENT seed {seed} branch={branch}: Plan::validate/simulate says {repo_valid}, oracle says {:?}\n{}", verdict(&w, &run), w.text());
            }
        }
        if let Err(why) = verdict(&w, &run) {
            if !matches!(run.outcome, Outcome::Panic(_)) {
                st.unsound += 1;
            }
            let small = minimize(w.clone(), &|c| run_world(c, cfg).map(|r| verdict(c, &r).is_err()).unwrap_or(false));
            let small_run = run_world(&small, cfg).unwrap();
            let report = format!(
                "seed {seed} branch={branch}\n  why: {why}\n  {}\n--- world\n{}--- minimized ({})\n{}  why: {:?}\n",
                plan_text(&run),
                w.text(),
                plan_text(&small_run),
                small.text(),
                verdict(&small, &small_run).err()
            );
            eprintln!("FINDING {report}");
            let _ = std::fs::write(out_dir().join(format!("unsound-seed{seed}-branch{branch}.txt")), &report);
            st.findings.push(report);
        }
    }
}

fn parallel<F>(n: u64, base: u64, f: F) -> Stats
where
    F: Fn(u64, &mut Stats) + Sync,
{
    let t = threads();
    let mut total = Stats::default();
    std::thread::scope(|scope| {
        let handles: Vec<_> = (0..t)
            .map(|k| {
                let f = &f;
                scope.spawn(move || {
                    let mut st = Stats::default();
                    let mut seed = base + k;
                    while seed < base + n {
                        f(seed, &mut st);
                        seed += t;
                    }
                    st
                })
            })
            .collect();
        for h in handles {
            total.merge(h.join().unwrap());
        }
    });
    total
}

fn print_stats(label: &str, st: &Stats) {
    println!("==== {label}");
    println!("worlds {} (rejected by SchemaSet::create: {}), planner runs {}", st.worlds, st.rejected, st.runs);
    println!("plans {} (empty/already-satisfied {}), nodes expanded total {}", st.plans, st.empty_plans, st.nodes);
    println!("plan length histogram {:?}", st.by_len);
    println!("failures {:?}", st.fails);
    println!(
        "returned-plan coverage: repeat-schema {} | hidden-var step {} | delete with precondition-only var {} | delete+re-add step {} | repeated-var schema {} | var goal {} | shared-var goal {} | duplicate goal cond {} | len>=6 {}",
        st.plans_repeat_schema,
        st.plans_hidden_var_step,
        st.plans_hidden_var_delete,
        st.plans_del_readd_step,
        st.plans_repeated_var_step,
        st.plans_var_goal,
        st.plans_shared_var_goal,
        st.plans_dup_goal,
        st.plans_len_ge6
    );
    println!("UNSOUND {}  PANICS {}  (seeds skipped via AUDIT_SKIP: {}; peak process RSS {} MiB)", st.unsound, st.panics, st.skipped, peak_rss_mb());
    println!("Plan::validate/simulate vs audit oracle disagreements on returned plans: {}", st.checker_disagreements);
    for h in st.heavy.iter().take(3) {
        println!("HEAVY {h}");
    }
}

/// Target 1: every returned plan passes the independent oracle; no panic (incl. the rule-4
/// `debug_assert!` when built in debug).
#[test]
#[ignore = "long sweep; run explicitly"]
fn soundness_sweep() {
    let n = env_u64("AUDIT_N", 2000);
    let base = env_u64("AUDIT_BASE", 0);
    let iters = env_u64("AUDIT_ITERS", 4000);
    let st = parallel(n, base, |seed, st| sweep_seed(seed, iters, st));
    print_stats(
        &format!("soundness sweep seeds {base}..{} maxIterations {iters} debug_assertions={}", base + n, cfg!(debug_assertions)),
        &st,
    );
    assert_eq!(st.unsound + st.panics, 0, "{} finding(s); see {:?}", st.findings.len(), out_dir());
}

/// What a goal permutation must not change.
fn signature(run: &Run) -> String {
    match &run.outcome {
        Outcome::Plan { steps, total } => format!(
            "PLAN {total} n={} {}",
            run.nodes,
            steps.iter().map(|s| format!("{}({})", s.name, s.args.join(","))).collect::<Vec<_>>().join(",")
        ),
        Outcome::Fail { kind, ungrounded, closest, closest_len, pruned } => {
            format!("FAIL {kind} {ungrounded:?} n={} closest={closest:?} len={closest_len} pruned={pruned}", run.nodes)
        }
        Outcome::Panic(m) => format!("PANIC {m}"),
    }
}

/// Target 3: all permutations of the goal (2..=4 conditions): same outcome, plan, cost, nodes
/// expanded, and failure diagnostics. Run on ONE `State` value per world (so the store's hash
/// iteration order is held fixed) with no ordering, and again under a total candidate ordering.
#[test]
#[ignore = "long sweep; run explicitly"]
fn goal_order_invariance_sweep() {
    let n = env_u64("AUDIT_N", 1000);
    let base = env_u64("AUDIT_BASE", 0);
    let iters = env_u64("AUDIT_ITERS", 1500);
    let st = parallel(n, base, |seed, st| {
        if skip_list().contains(&seed) {
            return;
        }
        mark(&format!("seed {seed} (goal-order sweep)"));
        let (w, _) = generate(seed);
        if w.goal.len() < 2 || w.goal.len() > 4 {
            return;
        }
        let Ok(schemas) = build_schemas(&w) else { return };
        st.worlds += 1;
        let state = build_state(&w);
        for branch in [false, true] {
            for total_order in [false, true] {
                let cfg = Cfg { branch, total_order, max_iter: iters };
                let opts = options(&w, cfg);
                let reference = run_with(&state, &schemas, &build_goal(&w, None), &opts);
                let ref_sig = signature(&reference);
                if matches!(reference.outcome, Outcome::Plan { .. }) {
                    st.plans += 1;
                }
                for perm in permutations(w.goal.len()) {
                    let run = run_with(&state, &schemas, &build_goal(&w, Some(&perm)), &opts);
                    st.runs += 1;
                    let sig = signature(&run);
                    if sig != ref_sig {
                        st.unsound += 1;
                        let report = format!(
                            "seed {seed} branch={branch} total_order={total_order} perm={perm:?}\n  identity: {ref_sig}\n  permuted: {sig}\n{}",
                            w.text()
                        );
                        eprintln!("ORDER-DEPENDENCE {report}");
                        let _ = std::fs::write(out_dir().join(format!("goal-order-seed{seed}-b{branch}-o{total_order}.txt")), &report);
                        st.findings.push(report);
                        break;
                    }
                }
            }
        }
    });
    println!(
        "==== goal-order invariance: worlds with 2..=4 goal conditions {}, permuted runs {}, reference runs returning a plan {}, MISMATCHES {}",
        st.worlds, st.runs, st.plans, st.unsound
    );
    assert_eq!(st.unsound, 0);
}

/// Report-only probe: with NO candidate ordering the Rust store enumerates a `HashSet`, whose
/// iteration order is per-instance random. Rebuild the same world's `State` several times and
/// count how often the planner's observable result changes.
#[test]
#[ignore = "probe; run explicitly"]
fn hash_order_dependence_probe() {
    let n = env_u64("AUDIT_N", 1500);
    let base = env_u64("AUDIT_BASE", 0);
    let iters = env_u64("AUDIT_ITERS", 1500);
    let st = parallel(n, base, |seed, st| {
        if skip_list().contains(&seed) {
            return;
        }
        mark(&format!("seed {seed} (hash-order probe)"));
        let (w, _) = generate(seed);
        let Ok(schemas) = build_schemas(&w) else { return };
        st.worlds += 1;
        let goal = build_goal(&w, None);
        for (slot, total_order) in [(0usize, false), (1, true)] {
            let opts = options(&w, Cfg { branch: false, total_order, max_iter: iters });
            let runs: Vec<Run> = (0..6).map(|_| run_with(&build_state(&w), &schemas, &goal, &opts)).collect();
            let sigs: Vec<String> = runs.iter().map(signature).collect();
            let differs = sigs.iter().any(|s| *s != sigs[0]);
            let kinds: Vec<bool> = runs.iter().map(|r| matches!(r.outcome, Outcome::Plan { .. })).collect();
            let success_flips = kinds.iter().any(|k| *k != kinds[0]);
            let costs: Vec<Option<u64>> = runs
                .iter()
                .map(|r| if let Outcome::Plan { total, .. } = &r.outcome { Some(total.to_bits()) } else { None })
                .collect();
            let cost_differs = !success_flips && costs.iter().any(|c| *c != costs[0]);
            if differs {
                *st.by_len.entry(slot).or_default() += 1;
                if st.findings.len() < 3 && slot == 0 && (success_flips || cost_differs) {
                    st.findings.push(format!("seed {seed}\n{}\n{}", sigs.join("\n"), w.text()));
                }
            }
            if success_flips {
                *st.by_len.entry(10 + slot).or_default() += 1;
            }
            if cost_differs {
                *st.by_len.entry(20 + slot).or_default() += 1;
            }
        }
    });
    let g = |k: usize| st.by_len.get(&k).copied().unwrap_or(0);
    println!("==== hash-order probe over {} worlds, 6 rebuilds of the same State each (maxIterations {iters})", st.worlds);
    println!("no candidate ordering : any observable difference {} | success/failure flips {} | plan cost differs {}", g(0), g(10), g(20));
    println!("total candidate order : any observable difference {} | success/failure flips {} | plan cost differs {}", g(1), g(11), g(21));
    for f in &st.findings {
        println!("--- example\n{f}");
    }
}

fn rename_world(w: &World, f: &dyn Fn(&Atom) -> Atom, goal_only: bool) -> World {
    let mut c = w.clone();
    c.goal = c.goal.iter().map(f).collect();
    if !goal_only {
        for s in &mut c.schemas {
            s.pre = s.pre.iter().map(f).collect();
            s.add = s.add.iter().map(f).collect();
            s.del = s.del.iter().map(f).collect();
        }
        c.init = c.init.iter().map(|g| {
            let a = Atom { pred: g.0.clone(), args: g.1.iter().map(|x| Arg::C(x.clone())).collect() };
            f(&a).inst(&Bind::new()).unwrap()
        }).collect();
    }
    c
}

/// Report-only probe: semantically irrelevant renamings (goal variables alpha-renamed; predicate
/// names bijectively renamed everywhere). The canonical condition order reads names, so the
/// search may differ; count how often success/failure or cost differs.
#[test]
#[ignore = "probe; run explicitly"]
fn renaming_dependence_probe() {
    let n = env_u64("AUDIT_N", 3000);
    let base = env_u64("AUDIT_BASE", 0);
    let iters = env_u64("AUDIT_ITERS", 1500);
    let st = parallel(n, base, |seed, st| {
        if skip_list().contains(&seed) {
            return;
        }
        mark(&format!("seed {seed} (renaming probe)"));
        let (w, _) = generate(seed);
        if build_schemas(&w).is_err() {
            return;
        }
        st.worlds += 1;
        let cfg = Cfg { branch: false, total_order: true, max_iter: iters };
        let reference = run_world(&w, cfg).unwrap();
        // (1) alpha-rename goal variables: x -> zz9, y -> aa0 (reverses their relative name order)
        let alpha = rename_world(&w, &|a| Atom {
            pred: a.pred.clone(),
            args: a.args.iter().map(|x| match x {
                Arg::V(v) if v == "x" => Arg::V("zz9".into()),
                Arg::V(v) if v == "y" => Arg::V("aa0".into()),
                Arg::V(v) if v == "z" => Arg::V("mm5".into()),
                other => other.clone(),
            }).collect(),
        }, true);
        // (2) reverse predicate name order everywhere: p0 -> k9, p1 -> k8, q2 -> j7, ...
        let pred = rename_world(&w, &|a| Atom {
            pred: a.pred.chars().map(|c| match c {
                'a'..='z' => (b'z' - (c as u8 - b'a')) as char,
                '0'..='9' => (b'9' - (c as u8 - b'0')) as char,
                other => other,
            }).collect(),
            args: a.args.clone(),
        }, false);
        // (3) reverse constant name order everywhere: a -> z, b -> y, ...
        let konst = rename_world(&w, &|a| Atom {
            pred: a.pred.clone(),
            args: a.args.iter().map(|x| match x {
                Arg::C(c) => Arg::C(((b'z' - (c.as_bytes()[0] - b'a')) as char).to_string()),
                other => other.clone(),
            }).collect(),
        }, false);
        for (slot, variant) in [(0usize, alpha), (1, pred), (2, konst)] {
            if w.goal.iter().all(|a| a.vars().next().is_none()) && slot == 0 {
                continue;
            }
            let run = run_world(&variant, cfg).unwrap();
            *st.by_len.entry(100 + slot).or_default() += 1;
            let ok_a = matches!(reference.outcome, Outcome::Plan { .. });
            let ok_b = matches!(run.outcome, Outcome::Plan { .. });
            let cost = |r: &Run| if let Outcome::Plan { total, .. } = &r.outcome { Some(total.to_bits()) } else { None };
            if ok_a != ok_b {
                *st.by_len.entry(10 + slot).or_default() += 1;
                if st.findings.len() < 2 {
                    st.findings.push(format!("seed {seed} variant {slot}\n  original: {}\n  renamed : {}\n{}--- renamed\n{}", plan_text(&reference), plan_text(&run), w.text(), variant.text()));
                }
            } else if cost(&reference) != cost(&run) {
                *st.by_len.entry(20 + slot).or_default() += 1;
            } else if reference.nodes != run.nodes {
                *st.by_len.entry(30 + slot).or_default() += 1;
            }
            // soundness still holds for the renamed world
            if let Err(why) = verdict(&variant, &run) {
                st.unsound += 1;
                st.findings.push(format!("UNSOUND renamed seed {seed}: {why}\n{}", variant.text()));
            }
        }
    });
    let g = |k: usize| st.by_len.get(&k).copied().unwrap_or(0);
    println!("==== renaming probe over {} worlds (default options, total candidate order, maxIterations {iters})", st.worlds);
    for (slot, label) in [(0usize, "alpha-rename goal variables"), (1, "rename predicates"), (2, "rename constants")] {
        println!("{label:28}: compared {} | success/failure flips {} | cost differs {} | only nodes differ {}", g(100 + slot), g(10 + slot), g(20 + slot), g(30 + slot));
    }
    for f in &st.findings {
        println!("--- example\n{f}");
    }
    assert_eq!(st.unsound, 0);
}

/// One world, one option set, alone in the process: outcome, nodes, and peak RSS. For worlds the
/// sweep flagged as memory-heavy. AUDIT_BASE = seed, AUDIT_BRANCH = 0/1, AUDIT_ITERS.
#[test]
#[ignore = "probe; run explicitly"]
fn memory_probe() {
    let seed = env_u64("AUDIT_BASE", 0);
    let branch = env_u64("AUDIT_BRANCH", 0) == 1;
    let iters = env_u64("AUDIT_ITERS", 4000);
    let (w, _) = generate(seed);
    println!("seed {seed} branch={branch} maxIterations={iters}\n{}", w.text());
    let before = peak_rss_mb();
    // AUDIT_TIMEOUT_MS > 0 also sets PlannerOptions::timeout, to see how far a call overruns it
    let timeout_ms = env_u64("AUDIT_TIMEOUT_MS", 0);
    let mut opts = options(&w, Cfg { branch, total_order: false, max_iter: iters });
    if timeout_ms > 0 {
        opts = opts.with_timeout(Some(std::time::Duration::from_millis(timeout_ms)));
    }
    let started = std::time::Instant::now();
    let run = run_with(&build_state(&w), &build_schemas(&w).unwrap(), &build_goal(&w, None), &opts);
    println!("=> {} in {:?} (PlannerOptions::timeout = {timeout_ms} ms, 0 = none); peak RSS {} MiB (was {before} MiB before the call); oracle {:?}", plan_text(&run), started.elapsed(), peak_rss_mb(), verdict(&w, &run));
}

/// Counts, through the search observer, how many nodes one plan call PUSHES (maxIterations only
/// bounds pops) and the widest single expansion. AUDIT_BASE = seed, AUDIT_BRANCH, AUDIT_ITERS.
#[test]
#[ignore = "probe; run explicitly"]
fn branching_probe() {
    use plant_planner::SearchEvent;
    use std::sync::{Arc, Mutex};
    let seed = env_u64("AUDIT_BASE", 0);
    let branch = env_u64("AUDIT_BRANCH", 0) == 1;
    let iters = env_u64("AUDIT_ITERS", 300);
    let (w, _) = generate(seed);
    // (pushed, children of the node being expanded, widest expansion, largest open set pushed)
    let counts = Arc::new(Mutex::new((0u64, 0u64, 0u64, 0usize)));
    let sink = Arc::clone(&counts);
    let opts = options(&w, Cfg { branch, total_order: false, max_iter: iters }).with_observer(Some(Arc::new(move |e: &SearchEvent| {
        let mut c = sink.lock().unwrap();
        match e {
            SearchEvent::NodeCreated { open, .. } => {
                c.0 += 1;
                c.1 += 1;
                c.2 = c.2.max(c.1);
                c.3 = c.3.max(open.len());
            }
            SearchEvent::NodeExpanded { .. } => c.1 = 0,
            _ => {}
        }
    })));
    let run = run_with(&build_state(&w), &build_schemas(&w).unwrap(), &build_goal(&w, None), &opts);
    let c = counts.lock().unwrap();
    println!(
        "seed {seed} branch={branch}: {} ; nodes pushed {} for {} popped (x{:.0}); widest single expansion {} children; largest open set {}; peak RSS {} MiB",
        plan_text(&run), c.0, run.nodes, c.0 as f64 / run.nodes.max(1) as f64, c.2, c.3, peak_rss_mb()
    );
}

/// Prints what the generator produces (no planner involved).
#[test]
#[ignore = "probe; run explicitly"]
fn generator_profile() {
    let n = env_u64("AUDIT_N", 5000);
    let mut chain = 0;
    let mut planted = 0;
    let mut walk: BTreeMap<usize, u64> = BTreeMap::new();
    let mut satisfied = 0;
    let mut goal_len: BTreeMap<usize, u64> = BTreeMap::new();
    for seed in 0..n {
        let (w, info) = generate(seed);
        chain += u64::from(info.chain);
        planted += u64::from(info.planted);
        if info.planted {
            *walk.entry(info.planted_len).or_default() += 1;
        }
        satisfied += u64::from(conj_holds(&w.goal, &w.init));
        *goal_len.entry(w.goal.len()).or_default() += 1;
    }
    println!("worlds {n}: chain-style {chain}, planted goal {planted}, goal already true initially {satisfied}");
    println!("planted walk length {walk:?}\ngoal size {goal_len:?}");
}

/// Prints worlds and what the planner does with them, for eyeballing the generator.
#[test]
#[ignore = "probe; run explicitly"]
fn show_worlds() {
    let n = env_u64("AUDIT_N", 10);
    let base = env_u64("AUDIT_BASE", 0);
    let iters = env_u64("AUDIT_ITERS", 3000);
    let mut by: BTreeMap<String, u64> = BTreeMap::new();
    for seed in base..base + n {
        let (w, info) = generate(seed);
        let run = run_world(&w, Cfg { branch: false, total_order: true, max_iter: iters }).unwrap();
        let kind = match &run.outcome {
            Outcome::Plan { steps, .. } => format!("plan{}", steps.len().min(6)),
            Outcome::Fail { kind, .. } => kind.clone(),
            Outcome::Panic(_) => "panic".into(),
        };
        *by.entry(format!("chain={} planted={} walk={:>2} -> {kind}", info.chain, info.planted, info.planted_len)).or_default() += 1;
        if n <= 40 {
            println!("##### seed {seed} {info:?}\n{}=> {}\n", w.text(), plan_text(&run));
        }
    }
    for (k, v) in by {
        println!("{v:6} {k}");
    }
}

// ---------------------------------------------------------------- oracle self-tests (not ignored)

fn step(name: &str, args: &[&str], pre: &[&str], add: &[&str], del: &[&str], cost: f64) -> RStep {
    let g = |xs: &[&str]| xs.iter().map(|s| parse_atom(s).inst(&Bind::new()).unwrap()).collect();
    RStep { name: name.into(), args: args.iter().map(|s| (*s).to_string()).collect(), pre: g(pre), add: g(add), del: g(del), cost }
}

const ORACLE_WORLD: &str = "
init at(a) fuel
op Move(?from,?to) cost=2 pre[at(?from) fuel] add[at(?to)] del[at(?from)]
op Burn() cost=1 pre[fuel at(?h)] add[hot(?h)] del[fuel]
goal at(?x) hot(?x)
";

#[test]
fn oracle_accepts_a_valid_plan() {
    let w = World::parse(ORACLE_WORLD);
    let steps = vec![
        step("Move", &["a", "b"], &["at(a)", "fuel"], &["at(b)"], &["at(a)"], 2.0),
        step("Burn", &[], &["fuel", "at(b)"], &["hot(b)"], &["fuel"], 1.0),
    ];
    assert_eq!(check_plan(&w, &steps, 3.0), Ok(()));
}

#[test]
fn oracle_rejects_every_kind_of_bad_plan() {
    let w = World::parse(ORACLE_WORLD);
    let mv = step("Move", &["a", "b"], &["at(a)", "fuel"], &["at(b)"], &["at(a)"], 2.0);
    let burn = step("Burn", &[], &["fuel", "at(b)"], &["hot(b)"], &["fuel"], 1.0);
    // precondition unmet (Burn first uses fuel; Move then lacks it)
    let burn_a = step("Burn", &[], &["fuel", "at(a)"], &["hot(a)"], &["fuel"], 1.0);
    assert!(check_plan(&w, &[burn_a.clone(), mv.clone()], 3.0).unwrap_err().contains("does not hold"));
    // goal unmet: hot(a) but agent at b -> no consistent ?x
    let w2 = World::parse(&ORACLE_WORLD.replace("del[fuel]", "del[]"));
    let burn_a2 = step("Burn", &[], &["fuel", "at(a)"], &["hot(a)"], &[], 1.0);
    assert!(check_plan(&w2, &[burn_a2, mv.clone()], 3.0).unwrap_err().contains("goal does not hold"));
    // fabricated add list
    let mut lie = mv.clone();
    lie.add = vec![("at".into(), vec!["b".into()]), ("hot".into(), vec!["b".into()])];
    assert!(check_plan(&w, &[lie, burn.clone()], 3.0).unwrap_err().contains("add list"));
    // omitted delete
    let mut lie = mv.clone();
    lie.del.clear();
    assert!(check_plan(&w, &[lie, burn.clone()], 3.0).unwrap_err().contains("delete list"));
    // hidden variable not an instance of the schema's precondition pattern
    let mut lie = burn.clone();
    lie.pre = vec![("fuel".into(), vec![]), ("hot".into(), vec!["b".into()])];
    assert!(check_plan(&w, &[mv.clone(), lie], 3.0).unwrap_err().contains("not an instance"));
    // wrong total, wrong step cost, unknown schema
    assert!(check_plan(&w, &[mv.clone(), burn.clone()], 4.0).unwrap_err().contains("total cost"));
    let mut lie = burn.clone();
    lie.cost = 0.0;
    assert!(check_plan(&w, &[mv.clone(), lie], 2.0).unwrap_err().contains("reported cost"));
    let mut lie = burn.clone();
    lie.name = "Nope".into();
    assert!(check_plan(&w, &[mv, lie], 3.0).unwrap_err().contains("no unique schema"));
}

#[test]
fn world_text_round_trips() {
    for seed in 0..300 {
        let (w, _) = generate(seed);
        assert_eq!(World::parse(&w.text()), w, "seed {seed}\n{}", w.text());
    }
}

#[test]
fn planner_and_oracle_agree_on_the_oracle_world() {
    let w = World::parse(ORACLE_WORLD);
    for branch in [false, true] {
        let run = run_world(&w, Cfg { branch, total_order: true, max_iter: 5000 }).unwrap();
        assert!(matches!(run.outcome, Outcome::Plan { .. }), "{}", plan_text(&run));
        assert_eq!(verdict(&w, &run), Ok(()));
    }
}

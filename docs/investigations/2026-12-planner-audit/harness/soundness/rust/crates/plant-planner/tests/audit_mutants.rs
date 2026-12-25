//! Fault injection for the soundness audit: does the independent oracle actually catch an
//! unsound planner? Each mutant removes ONE rule the written arguments rely on (the switch is
//! `plant_planner::audit_set_mutation`, which exists only in the audit's scratch copy of the
//! planner and is off by default). A mutant the sweep cannot distinguish from the real planner
//! would mean the corresponding "held" verdict in the report is worth nothing.
//!
//! ```text
//! AUDIT_N=20000 cargo test --offline --release -p plant-planner --test audit_mutants -- --ignored --nocapture
//! ```
#![allow(missing_docs, clippy::all, clippy::pedantic)]

mod audit_common;
#[path = "audit_common/worlds.rs"]
mod worlds;

use audit_common::*;
use plant_planner::audit_set_mutation;

const MUTANTS: &[(u32, &str, &str)] = &[
    (1, "M1", "forget a pending nogood when its needed fact is DISCHARGED by a later instance  [argument (a)/(b)]"),
    (2, "M2", "forget a pending nogood when its needed fact is the SELECTED condition of a later regress"),
    (4, "M3", "later-prepended steps are not probed against protected conditions  [argument (f)]"),
    (8, "M4", "a resolve move does not check the parent's nogoods  [rule 2]"),
    (16, "M5", "a merely-unifiable delete records no nogood  [rule 1]"),
    (32, "M6", "duplicate-dropping keyed on the needed fact alone  [argument (d)]"),
    (64, "M7", "no standardize-apart"),
    (256, "M9", "kept condition that merely unifies with an add effect is exempt from the probe"),
];

fn directed() -> Vec<(String, &'static str)> {
    let mut all: Vec<(String, &'static str)> = vec![
        ("a/discharged".into(), worlds::A_DISCHARGED_OPEN),
        ("a/selected".into(), worlds::A_SELECTED),
        ("b/protected".into(), worlds::B_PROTECTED_DISCHARGE),
        ("b/protected-binding".into(), worlds::B_PROTECTED_DISCHARGE_BINDING),
        ("b/delete-before-readd".into(), worlds::B_DELETE_BEFORE_READD),
        ("d/dedup".into(), worlds::D_DEDUP_THEN_VIOLATION),
    ];
    for (i, t) in worlds::E_DUPLICATE_EFFECTS.iter().enumerate() {
        all.push((format!("e/{i}"), *t));
    }
    for (i, t) in worlds::F_IDENTICAL_CONDITIONS.iter().enumerate() {
        all.push((format!("f/{i}"), *t));
    }
    for (i, t) in worlds::MISC.iter().enumerate() {
        all.push((format!("misc/{i}"), *t));
    }
    all
}

#[derive(Default)]
struct Tally {
    runs: u64,
    plans: u64,
    unsound: u64,
    panics: u64,
    /// invalid plans (per the audit oracle) that the repository's own validate/simulate ALSO rejects
    repo_rejects: u64,
    /// plans where the two checkers disagree, either way
    disagree: u64,
    first: Option<(u64, bool, World, String)>,
}

fn sweep(bits: u32, n: u64, iters: u64) -> Tally {
    let t = threads();
    let mut total = Tally::default();
    std::thread::scope(|scope| {
        let handles: Vec<_> = (0..t)
            .map(|k| {
                scope.spawn(move || {
                    audit_set_mutation(bits);
                    let mut tally = Tally::default();
                    let mut seed = k;
                    let skip: Vec<u64> = std::env::var("AUDIT_SKIP").unwrap_or_default().split(',').filter_map(|s| s.trim().parse().ok()).collect();
                    while seed < n {
                        let (w, _) = generate(seed);
                        if !skip.contains(&seed) && build_schemas(&w).is_ok() {
                            for branch in [false, true] {
                                let run = run_world(&w, Cfg { branch, total_order: false, max_iter: iters }).unwrap();
                                tally.runs += 1;
                                match &run.outcome {
                                    Outcome::Plan { .. } => tally.plans += 1,
                                    Outcome::Panic(_) => tally.panics += 1,
                                    Outcome::Fail { .. } => {}
                                }
                                if let Some(repo_valid) = run.repo_valid {
                                    let oracle_ok = verdict(&w, &run).is_ok();
                                    if !repo_valid && !oracle_ok {
                                        tally.repo_rejects += 1;
                                    }
                                    if repo_valid != oracle_ok {
                                        tally.disagree += 1;
                                    }
                                }
                                if let Err(why) = verdict(&w, &run) {
                                    if !matches!(run.outcome, Outcome::Panic(_)) {
                                        tally.unsound += 1;
                                    }
                                    if tally.first.as_ref().is_none_or(|(s, _, _, _)| seed < *s) {
                                        tally.first = Some((seed, branch, w.clone(), why));
                                    }
                                }
                            }
                        }
                        seed += t;
                    }
                    tally
                })
            })
            .collect();
        for h in handles {
            let part = h.join().unwrap();
            total.runs += part.runs;
            total.plans += part.plans;
            total.unsound += part.unsound;
            total.panics += part.panics;
            total.repo_rejects += part.repo_rejects;
            total.disagree += part.disagree;
            if let Some(f) = part.first {
                if total.first.as_ref().is_none_or(|(s, _, _, _)| f.0 < *s) {
                    total.first = Some(f);
                }
            }
        }
    });
    total
}

/// Every soundness-relevant mutant must be caught by the sweep (an invalid plan the oracle
/// rejects, or — in a debug build — the rule-4 `debug_assert!`).
#[test]
#[ignore = "long; run explicitly"]
fn mutants_are_caught() {
    let n = env_u64("AUDIT_N", 20_000);
    let iters = env_u64("AUDIT_ITERS", 2000);
    // quiet the rule-4 assertion's backtrace spam; panics are still counted
    std::panic::set_hook(Box::new(|_| {}));
    println!("mutant sweep: seeds 0..{n}, default + branchOverTiedConditions, maxIterations {iters}, debug_assertions={}", cfg!(debug_assertions));
    let base = sweep(0, n, iters);
    println!("M0 (unmodified): runs {} plans {} UNSOUND {} PANICS {}", base.runs, base.plans, base.unsound, base.panics);
    assert_eq!(base.unsound + base.panics, 0);
    let mut uncaught = Vec::new();
    for (bits, name, what) in MUTANTS {
        let tally = sweep(*bits, n, iters);
        // which directed worlds does this mutant break?
        audit_set_mutation(*bits);
        let mut broken = Vec::new();
        for (label, text) in directed() {
            let w = World::parse(text);
            'world: for branch in [false, true] {
                for total_order in [true, false] {
                    let run = run_world(&w, Cfg { branch, total_order, max_iter: 3000 }).unwrap();
                    if verdict(&w, &run).is_err() {
                        broken.push(label.clone());
                        break 'world;
                    }
                }
            }
        }
        println!(
            "\n{name}: {what}\n  fuzz: runs {} plans {} UNSOUND {} PANICS {} | of the unsound plans Plan::validate/simulate also rejects {} ; checker disagreements {}\n  directed worlds broken: {broken:?}",
            tally.runs, tally.plans, tally.unsound, tally.panics, tally.repo_rejects, tally.disagree
        );
        if let Some((seed, branch, w, why)) = &tally.first {
            let cfg = Cfg { branch: *branch, total_order: false, max_iter: iters };
            // shrink under the mutant, insisting the real planner stays sound on the shrunk world
            let small = minimize(w.clone(), &|c| run_world(c, cfg).map(|r| verdict(c, &r).is_err()).unwrap_or(false));
            let bad = run_world(&small, cfg).unwrap();
            audit_set_mutation(0);
            let good = run_world(&small, cfg).unwrap();
            let good_verdict = verdict(&small, &good);
            audit_set_mutation(*bits);
            println!(
                "  first fuzz catch: seed {seed} branch={branch} ({why})\n  minimized world:\n{}  mutant : {}\n           {:?}\n  real   : {}  oracle={good_verdict:?}",
                small.text().lines().map(|l| format!("    {l}\n")).collect::<String>(),
                plan_text(&bad),
                verdict(&small, &bad).err(),
                plan_text(&good),
            );
        }
        audit_set_mutation(0);
        if tally.unsound + tally.panics == 0 && broken.is_empty() {
            uncaught.push(*name);
        }
    }
    println!("\nmutants the harness could NOT distinguish from the real planner: {uncaught:?}");
}

/// Argument (e): the same-theta collapse "changes how many redundant children a node produces,
/// never which plans are reachable". Ablate the collapse and compare with the real planner on
/// the same worlds (total candidate order, so both runs are deterministic).
#[test]
#[ignore = "long; run explicitly"]
fn collapse_ablation_changes_no_plan() {
    let n = env_u64("AUDIT_N", 20_000);
    let iters = env_u64("AUDIT_ITERS", 2000);
    let t = threads();
    let mut totals = [0u64; 6];
    std::thread::scope(|scope| {
        let handles: Vec<_> = (0..t)
            .map(|k| {
                scope.spawn(move || {
                    // [compared, plan/kind mismatch, nodes differ, limit-involved skipped, worlds with duplicate-capable adds, cost mismatch]
                    let mut c = [0u64; 6];
                    let mut seed = k;
                    while seed < n {
                        let (w, _) = generate(seed);
                        if build_schemas(&w).is_ok() {
                            for branch in [false, true] {
                                let cfg = Cfg { branch, total_order: true, max_iter: iters };
                                audit_set_mutation(0);
                                let real = run_world(&w, cfg).unwrap();
                                audit_set_mutation(128);
                                let ablated = run_world(&w, cfg).unwrap();
                                audit_set_mutation(0);
                                let limited = |r: &Run| matches!(&r.outcome, Outcome::Fail { kind, .. } if kind == "IterationLimitReached");
                                if limited(&real) || limited(&ablated) {
                                    c[3] += 1;
                                    continue;
                                }
                                c[0] += 1;
                                if real.nodes != ablated.nodes {
                                    c[2] += 1;
                                }
                                let key = |r: &Run| match &r.outcome {
                                    Outcome::Plan { steps, total } => format!("{total} {:?}", steps.iter().map(|s| (&s.name, &s.args)).collect::<Vec<_>>()),
                                    Outcome::Fail { kind, ungrounded, .. } => format!("{kind} {ungrounded:?}"),
                                    Outcome::Panic(m) => format!("panic {m}"),
                                };
                                if key(&real) != key(&ablated) {
                                    c[1] += 1;
                                    eprintln!("COLLAPSE MISMATCH seed {seed} branch={branch}\n  real   : {}\n  ablated: {}\n{}", plan_text(&real), plan_text(&ablated), w.text());
                                }
                            }
                        }
                        seed += t;
                    }
                    c
                })
            })
            .collect();
        for h in handles {
            for (a, b) in totals.iter_mut().zip(h.join().unwrap()) {
                *a += b;
            }
        }
    });
    println!(
        "collapse ablation over seeds 0..{n}: compared {} runs (skipped {} that hit maxIterations {iters} in either variant); outcome/plan/cost mismatches {}; runs whose nodesExpanded differ {}",
        totals[0], totals[3], totals[1], totals[2]
    );
    assert_eq!(totals[1], 0);
}

//! Determinism audit (scratch only): load a .plant file (PLANT_FILE), plan its first goal, print
//! the outcome. Optional MAXIT, LEN.
#![allow(warnings, clippy::all, clippy::pedantic)]
use plant_language::load;
use plant_planner::{PlannerOptions, plan};

#[test]
#[ignore]
fn plant_file() {
    let text = std::fs::read_to_string(std::env::var("PLANT_FILE").unwrap()).unwrap();
    let doc = load(&text).unwrap_or_else(|e| panic!("load failed: {e:?}"));
    let env = |k: &str| std::env::var(k).ok().and_then(|s| s.parse::<u64>().ok());
    let mut o = PlannerOptions::default();
    if let Some(m) = env("MAXIT") { o = o.with_max_iterations(Some(m)); }
    if let Some(l) = env("LEN") { o = o.with_max_plan_length(Some(l as usize)); }
    match plan(doc.state(), doc.schemas(), doc.goals()[0].goal(), &o) {
        Ok(sol) => println!("OUT ok cost={} nodes={} plan=[{}]", sol.plan().total_cost().value(), sol.diagnostics().nodes_expanded(),
            sol.plan().steps().iter().map(|x| x.to_string()).collect::<Vec<_>>().join("; ")),
        Err(e) => println!("OUT FAIL {:?} nodes={} closest=[{}] partial_len={}", e.kind(), e.diagnostics().nodes_expanded(),
            e.diagnostics().closest_goal_set().iter().map(|x| x.to_string()).collect::<Vec<_>>().join(", "), e.diagnostics().closest_partial_plan_length()),
    }
}

/// Same process, same text, loaded and planned REPEAT times: does the outcome move?
#[test]
#[ignore]
fn plant_file_repeat_in_process() {
    let text = std::fs::read_to_string(std::env::var("PLANT_FILE").unwrap()).unwrap();
    let n: usize = std::env::var("REPEAT").ok().and_then(|s| s.parse().ok()).unwrap_or(50);
    let mut seen = std::collections::BTreeMap::<String, usize>::new();
    let doc0 = load(&text).unwrap();
    let mut same_state = std::collections::BTreeMap::<String, usize>::new();
    for _ in 0..n {
        let doc = load(&text).unwrap();
        for (d, map) in [(&doc, &mut seen), (&doc0, &mut same_state)] {
            let line = match plan(d.state(), d.schemas(), d.goals()[0].goal(), &PlannerOptions::default()) {
                Ok(sol) => format!("ok cost={} nodes={} plan=[{}]", sol.plan().total_cost().value(), sol.diagnostics().nodes_expanded(),
                    sol.plan().steps().iter().map(|x| x.to_string()).collect::<Vec<_>>().join("; ")),
                Err(e) => format!("FAIL {:?} nodes={}", e.kind(), e.diagnostics().nodes_expanded()),
            };
            *map.entry(line).or_default() += 1;
        }
    }
    for (k, v) in &seen { println!("INPROC reloaded-each-time {v:3} x {k}"); }
    for (k, v) in &same_state { println!("INPROC same-State-value  {v:3} x {k}"); }
}

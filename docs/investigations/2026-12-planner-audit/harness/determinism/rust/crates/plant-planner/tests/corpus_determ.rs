//! Determinism audit (scratch only): plan every corpus scenario under many bucket orders (through
//! the scratch-only `audit_set_order` hook, i.e. with NO candidate ordering supplied, exactly as
//! the corpus runner plans it) and report which parts of the outcome move.
#![allow(warnings, clippy::all, clippy::pedantic)]

#[path = "corpus/mod.rs"]
mod corpus;

use std::collections::{BTreeMap, BTreeSet};
use std::sync::{Arc, Mutex};

use corpus::files::{collect_scenario_files, corpus_root};
use corpus::model::{Expectation, Scenario};
use corpus::validate::load_scenario_file;
use plant_planner::{SchemaSet, SearchEvent, SearchMove};

fn strip_gen(s: &str) -> String {
    let mut o = String::new(); let mut it = s.chars().peekable();
    while let Some(c) = it.next() { o.push(c); if c == '#' { while it.peek().is_some_and(|d| d.is_ascii_digit()) { it.next(); } } }
    o
}

#[test]
#[ignore]
fn corpus_under_bucket_orders() {
    let k: u64 = std::env::var("K").ok().and_then(|s| s.parse().ok()).unwrap_or(30);
    let mut modes = vec![(1u8, 0u64), (2, 0)];
    for s in 1..=k { modes.push((3, s)); }
    let (mut planned, mut multi, mut moved) = (0, 0, 0);
    for (relative, path) in collect_scenario_files(&corpus_root()) {
        let Ok(sc) = load_scenario_file(&path) else { println!("LOADFAIL {relative}"); continue };
        if matches!(sc.expectation, Expectation::SchemaRejection { .. }) { continue; }
        let Ok(schemas) = SchemaSet::create(sc.schemas.clone()) else { continue };
        planned += 1;
        let expect = match &sc.expectation {
            Expectation::Plan { steps, length, total_cost, max_total_cost, nodes_expanded } => format!("plan[{}{}{}{}{}]",
                if steps.is_some() { "steps " } else { "" }, if length.is_some() { "length " } else { "" }, if total_cost.is_some() { "totalCost " } else { "" },
                if max_total_cost.is_some() { "maxTotalCost " } else { "" }, if nodes_expanded.is_some() { "nodesExpanded" } else { "" }),
            Expectation::Failure { failure_kind, nodes_expanded, .. } => format!("failure[{failure_kind:?}{}]", if nodes_expanded.is_some() { " nodesExpanded" } else { "" }),
            Expectation::AlreadySatisfied => "alreadySatisfied".into(),
            _ => "other".into(),
        };
        let (mut status, mut cost, mut nodes, mut steps, mut closest) = (BTreeSet::new(), BTreeSet::new(), BTreeSet::new(), BTreeSet::new(), BTreeSet::new());
        let mut max_fanout = 0usize; // most resolve children one (node, condition) produced
        for (m, s) in &modes {
            plant_fact_store::audit_set_order(*m, *s);
            let fan: Arc<Mutex<BTreeMap<(u64, String), usize>>> = Arc::default();
            let sink = Arc::clone(&fan);
            let options = sc.options.clone().with_observer(Some(Arc::new(move |e: &SearchEvent| {
                if let SearchEvent::NodeCreated { parent: Some(p), r#move: Some(SearchMove::Resolved { condition, .. }), .. } = e {
                    *sink.lock().unwrap().entry((*p, condition.to_string())).or_default() += 1;
                }
            })));
            let r = plant_planner::plan(&sc.initial_state, &schemas, &sc.goal, &options);
            max_fanout = max_fanout.max(fan.lock().unwrap().values().copied().max().unwrap_or(0));
            match &r {
                Ok(ok) => { status.insert("ok".to_string()); cost.insert(ok.plan().total_cost().value().to_string()); nodes.insert(ok.diagnostics().nodes_expanded());
                    steps.insert(ok.plan().steps().iter().map(|x| x.to_string()).collect::<Vec<_>>().join("; ")); }
                Err(e) => { status.insert(format!("{:?}", e.kind())); nodes.insert(e.diagnostics().nodes_expanded());
                    closest.insert(strip_gen(&format!("{} len={} ungrounded={:?}", e.diagnostics().closest_goal_set().iter().map(|x| x.to_string()).collect::<Vec<_>>().join(","),
                        e.diagnostics().closest_partial_plan_length(), e.ungrounded().map(|u| (u.schema_name().to_string(), strip_gen(u.offending_symbol())))))); }
            }
        }
        if max_fanout >= 2 { multi += 1; }
        let varies = status.len() > 1 || cost.len() > 1 || nodes.len() > 1 || steps.len() > 1 || closest.len() > 1;
        if varies { moved += 1; }
        println!("SCN {relative} | expect={expect} | max_resolve_fanout={max_fanout} | {} | status={status:?} cost={cost:?} nodes={nodes:?} steps#={} closest#={}",
            if varies { "VARIES" } else { "stable" }, steps.len(), closest.len());
        if steps.len() > 1 { for s in &steps { println!("      steps: {s}"); } }
        if closest.len() > 1 { for s in &closest { println!("      closest: {s}"); } }
    }
    println!("TOTAL planned={planned} with_multi_match_resolve={multi} outcome_varies={moved} orders={}", modes.len());
}

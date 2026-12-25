#![allow(warnings, clippy::all, clippy::pedantic)]
#[test]
fn jack() {
    let w = std::fs::read_to_string(std::env::var("WORLD").unwrap()).unwrap();
    for g in ["firewood(oak1)", "firewood(pine1)", "holding(jack, axe)"] {
        let d = plant_language::load(&format!("{w}\n?- {g}.")).unwrap();
        let r = plant_planner::plan(d.state(), d.schemas(), d.goals()[0].goal(), &plant_planner::PlannerOptions::default());
        println!("  {g}: {}", match r { Ok(s) => format!("cost {} valid={:?} nodes {}", s.plan().total_cost().value(), s.plan().validate(d.state()), s.diagnostics().nodes_expanded()), Err(e) => e.to_string() });
    }
}

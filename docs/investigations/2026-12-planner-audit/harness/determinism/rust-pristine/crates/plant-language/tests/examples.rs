#![allow(warnings, clippy::all, clippy::pedantic)]
#[test]
fn examples() {
    let dir = std::env::var("EXAMPLES").unwrap();
    let mut names: Vec<_> = std::fs::read_dir(&dir).unwrap().map(|e| e.unwrap().path()).collect();
    names.sort();
    for p in names {
        let d = plant_language::load(&std::fs::read_to_string(&p).unwrap()).unwrap();
        for branch in [false, true] {
            let o = plant_planner::PlannerOptions::default().with_branch_over_tied_conditions(branch);
            let t = std::time::Instant::now();
            let r = plant_planner::plan(d.state(), d.schemas(), d.goals()[0].goal(), &o);
            let ms = t.elapsed().as_millis();
            match r {
                Ok(s) => println!("EX {} branch={branch}: cost {} nodes {} {ms}ms: {}", p.file_name().unwrap().to_string_lossy(), s.plan().total_cost().value(), s.diagnostics().nodes_expanded(), s.plan().steps().iter().map(|x| x.to_string()).collect::<Vec<_>>().join("; ")),
                Err(e) => println!("EX {} branch={branch}: {e} {ms}ms", p.file_name().unwrap().to_string_lossy()),
            }
        }
    }
}

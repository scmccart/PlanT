#![allow(warnings, clippy::all, clippy::pedantic)]
#[test]
fn bound() {
    for (n, w) in [
        ("limit", "operator MakeB cost 2 adds b.\noperator MakeA cost 1 adds a drops b.\noperator Recycle cost 1 needs a adds b.\noperator Finish cost 1 needs b adds done.\n?- done, a."),
        ("usedup", "raw.\noperator MakePart cost 1 needs raw adds part.\noperator MakeTool cost 1 needs part adds tool drops part.\n?- part, tool."),
        ("byproduct", "operator Fell(?t) cost 3 adds felled(?t), log(?t).\noperator Split(?t) cost 2 needs log(?t) adds firewood(?t) drops log(?t).\n?- firewood(?t), felled(oak)."),
        ("cycle", "seed.\noperator A cost 1 needs b adds a.\noperator B cost 1 needs a adds b.\noperator A0 cost 5 needs seed adds a.\noperator B0 cost 5 needs seed adds b.\n?- a, b."),
    ] {
        let d = plant_language::load(w).unwrap();
        for b in [false, true] {
            match plant_planner::plan(d.state(), d.schemas(), d.goals()[0].goal(), &plant_planner::PlannerOptions::default().with_branch_over_tied_conditions(b)) {
                Ok(s) => println!("  {n} branch={b}: cost {} nodes {} {}", s.plan().total_cost().value(), s.diagnostics().nodes_expanded(), s.plan().steps().iter().map(|x| x.to_string()).collect::<Vec<_>>().join("; ")),
                Err(e) => println!("  {n} branch={b}: {e}") }
        }
    }
}

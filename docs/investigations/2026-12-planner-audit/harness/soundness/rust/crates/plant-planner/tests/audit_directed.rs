//! Directed attacks on the written soundness arguments (design "Step Reuse" / "The Clobber
//! Check", ADR-0008, ADR-0009). Each world is built so that the argument under test is the only
//! thing standing between the planner and an invalid plan; `audit_mutants.rs` shows the same
//! worlds DO yield invalid plans once the rule is removed.
//!
//! Every returned plan is judged by `audit_common::check_plan` (independent oracle).
#![allow(missing_docs, clippy::all, clippy::pedantic)]

mod audit_common;
#[path = "audit_common/worlds.rs"]
mod worlds;

use audit_common::*;
use worlds::*;

/// Runs under both option sets, a total candidate ordering, and 8 rebuilt hash-ordered states.
/// Returns the runs; panics if the oracle rejects any returned plan.
pub fn attack(text: &str) -> Vec<Run> {
    let w = World::parse(text);
    let mut runs = Vec::new();
    for branch in [false, true] {
        for total_order in [true, false] {
            for _ in 0..if total_order { 1 } else { 8 } {
                let run = run_world(&w, Cfg { branch, total_order, max_iter: 3_000 }).expect("schemas register");
                if let Err(why) = verdict(&w, &run) {
                    panic!("UNSOUND (branch={branch}, total_order={total_order}): {why}\n{}\n{}", plan_text(&run), w.text());
                }
                runs.push(run);
            }
        }
    }
    runs
}

fn all_plans(runs: &[Run]) -> bool {
    runs.iter().all(|r| matches!(r.outcome, Outcome::Plan { .. }))
}

fn no_plans(runs: &[Run]) -> bool {
    runs.iter().all(|r| matches!(r.outcome, Outcome::Fail { .. }))
}

fn args_of<'a>(run: &'a Run, name: &str) -> Vec<&'a [String]> {
    match &run.outcome {
        Outcome::Plan { steps, .. } => steps.iter().filter(|s| s.name == name).map(|s| s.args.as_slice()).collect(),
        _ => vec![],
    }
}

#[test]
fn a_nogood_survives_discharge_of_its_needed_fact() {
    for text in [A_DISCHARGED_OPEN, A_SELECTED] {
        let runs = attack(text);
        assert!(all_plans(&runs), "{:?}", runs.iter().map(plan_text).collect::<Vec<_>>());
        for run in &runs {
            assert_ne!(args_of(run, "S"), vec![&["a".to_string()][..]], "{}", plan_text(run));
        }
    }
}

#[test]
fn b_nogood_survives_discharge_of_a_protected_fact() {
    for text in [B_PROTECTED_DISCHARGE, B_PROTECTED_DISCHARGE_BINDING] {
        let runs = attack(text);
        assert!(all_plans(&runs), "{:?}", runs.iter().map(plan_text).collect::<Vec<_>>());
        for run in &runs {
            assert_ne!(args_of(run, "S"), vec![&["a".to_string()][..]], "{}", plan_text(run));
        }
    }
}

#[test]
fn b_delete_before_the_readding_step_is_allowed_and_valid() {
    let runs = attack(B_DELETE_BEFORE_READD);
    assert!(all_plans(&runs), "{:?}", runs.iter().map(plan_text).collect::<Vec<_>>());
}

#[test]
fn d_deduplicated_nogood_still_rejects() {
    let runs = attack(D_DEDUP_THEN_VIOLATION);
    assert!(all_plans(&runs), "{:?}", runs.iter().map(plan_text).collect::<Vec<_>>());
    for run in &runs {
        assert!(!args_of(run, "J").contains(&&["a".to_string()][..]), "{}", plan_text(run));
    }
}

#[test]
fn e_duplicate_add_effects_are_sound() {
    for text in E_DUPLICATE_EFFECTS {
        attack(text);
    }
}

#[test]
fn f_protected_and_identical_conditions_are_guarded() {
    let runs: Vec<Vec<Run>> = F_IDENTICAL_CONDITIONS.iter().map(|t| attack(t)).collect();
    assert!(all_plans(&runs[0]), "{:?}", runs[0].iter().map(plan_text).collect::<Vec<_>>());
    assert!(all_plans(&runs[1]));
    assert!(all_plans(&runs[2]));
    for run in &runs[2] {
        // G's hidden ?h must be b: the reported precondition is the only place that shows it
        if let Outcome::Plan { steps, .. } = &run.outcome {
            assert_eq!(steps[0].pre, vec![("tok".to_string(), vec!["b".to_string()])], "{}", plan_text(run));
            assert!(steps[0].args.is_empty());
        }
    }
    assert!(no_plans(&runs[3]), "{:?}", runs[3].iter().map(plan_text).collect::<Vec<_>>());
}

#[test]
fn misc_bait_is_sound() {
    let runs: Vec<Vec<Run>> = MISC.iter().map(|t| attack(t)).collect();
    assert!(all_plans(&runs[0]), "{:?}", runs[0].iter().map(plan_text).collect::<Vec<_>>());
    assert!(no_plans(&runs[1]), "{:?}", runs[1].iter().map(plan_text).collect::<Vec<_>>());
    assert!(all_plans(&runs[2]));
    assert!(all_plans(&runs[3]));
    assert!(no_plans(&runs[4]), "selection-commitment boundary moved: {:?}", runs[4].iter().map(plan_text).collect::<Vec<_>>());
    assert!(all_plans(&runs[5]));
    assert!(all_plans(&runs[6]));
}

/// Prints every directed world's outcome (default options, total order) for the report.
#[test]
#[ignore = "report helper"]
fn show_directed() {
    let mut all: Vec<(&str, &str)> = vec![
        ("a/discharged", A_DISCHARGED_OPEN),
        ("a/selected", A_SELECTED),
        ("b/protected", B_PROTECTED_DISCHARGE),
        ("b/protected-binding", B_PROTECTED_DISCHARGE_BINDING),
        ("b/delete-before-readd", B_DELETE_BEFORE_READD),
        ("d/dedup", D_DEDUP_THEN_VIOLATION),
    ];
    all.extend(E_DUPLICATE_EFFECTS.iter().map(|t| ("e", *t)));
    all.extend(F_IDENTICAL_CONDITIONS.iter().map(|t| ("f", *t)));
    all.extend(MISC.iter().map(|t| ("misc", *t)));
    for (label, text) in all {
        let w = World::parse(text);
        for branch in [false, true] {
            let run = run_world(&w, Cfg { branch, total_order: true, max_iter: 3_000 }).unwrap();
            println!("{label:22} branch={branch:5} {}  oracle={:?}", plan_text(&run), verdict(&w, &run));
        }
    }
}

// Target 4, the two-phase cost contract: a computed cost is an estimate while the search runs
// and is re-evaluated under the final ground bindings for the reported step cost; the plan's
// total is the sum of the reported step costs. The cost function can only name goal variables.
#[test]
fn cost_function_is_reported_under_final_bindings() {
    use plant_fact_store::State;
    use plant_planner::{ActionCost, Cost, Goal, OperatorSchema, PlannerOptions, SchemaSet, plan};
    use plant_unification::{Constant, Term, Variable};
    use std::sync::Arc;

    let w = World::parse("
init r(a) r(b) r(c)
op Mk(?y) pre[r(?y)] add[p(?y)]
op Fin(?y) pre[p(?y)] add[q(?y)]
goal q(?x)
");
    let true_cost = |c: &str| match c {
        "a" => 7.0,
        "b" => 2.0,
        _ => 4.0,
    };
    let cost_fn: plant_planner::schema::CostFn = Arc::new(move |theta, _| {
        match theta.walk(&Term::Variable(Variable::new("x").unwrap())) {
            Term::Constant(Constant::Str(s)) => Cost::new(true_cost(&s)).unwrap(),
            _ => Cost::new(0.5).unwrap(), // lower-bound estimate while ?x is unbound
        }
    });
    let schemas = SchemaSet::create(w.schemas.iter().map(|s| {
        OperatorSchema::new(&s.name, s.params.iter().map(|p| Variable::new(p).unwrap()), s.pre.iter().map(to_fact), s.add.iter().map(to_fact), s.del.iter().map(to_fact))
            .unwrap()
            .with_cost(ActionCost::Computed(cost_fn.clone()))
    }))
    .unwrap();
    for branch in [false, true] {
        for _ in 0..8 {
            let state: State = build_state(&w);
            let opts = PlannerOptions::default().with_branch_over_tied_conditions(branch);
            let success = plan(&state, &schemas, &Goal::of(w.goal.iter().map(to_fact)), &opts).expect("solvable");
            let steps = success.plan().steps();
            assert_eq!(steps.len(), 2);
            let bound = const_text(&steps[0].arguments()[0]);
            let mut sum = 0.0;
            for step in steps {
                assert_eq!(step.cost().value(), true_cost(&bound), "step cost is not the cost under the final binding ?x = {bound}");
                sum += step.cost().value();
            }
            assert_eq!(success.plan().total_cost().value(), sum);
        }
    }
}

/// Noticed, not chased: `PlanningDiagnostics::closest_goal_set` is reported WITHOUT the node's
/// substitution applied. Prints the diagnostic for a world where the closest node's open
/// condition `t(?x)` has `?x` already bound to `a` in that node.
#[test]
#[ignore = "report helper"]
fn show_closest_goal_set_is_unwalked() {
    let w = World::parse("
init q(a)
op B() pre[] add[w]
op T(?y) pre[never(?y)] add[t(?y)]
goal t(?x) w q(?x)
");
    for branch in [false, true] {
        let run = run_world(&w, Cfg { branch, total_order: true, max_iter: 3000 }).unwrap();
        println!("branch={branch}: {} ; outcome detail {:?}", plan_text(&run), run.outcome);
    }
}

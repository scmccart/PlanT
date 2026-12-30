//! Forward progression with comparisons and sums (design "Numbers" and "Models That Compute").

use super::*;
use crate::numbers::{Expression, Number, Operand, Relation, Sign};

// --- the notation of the parent, with numbers: "hp(?e,?h-3) ammo(?a) ?a>=1" ---

fn operand(text: &str) -> Operand {
    if let Some(name) = text.strip_prefix('?') {
        Variable::new(name).unwrap().into()
    } else if text.contains('.') {
        Number::double(text.parse().unwrap()).unwrap().into()
    } else {
        text.parse::<i64>().unwrap().into()
    }
}

fn expression(text: &str) -> Expression {
    // A sign directly after an operand joins it to the next one.
    let sign = |text: &str| {
        let at = text.char_indices().skip(1);
        at.filter(|&(_, c)| c == '+' || c == '-')
            .map(|(at, _)| at)
            .next()
    };
    let end = sign(text).unwrap_or(text.len());
    let mut sum = Expression::of(operand(&text[..end]));
    let mut rest = &text[end..];
    while !rest.is_empty() {
        let plus = rest.starts_with('+');
        rest = &rest[1..];
        let end = sign(rest).unwrap_or(rest.len());
        let kind = if plus { Sign::Plus } else { Sign::Minus };
        sum = sum.then(kind, operand(&rest[..end]));
        rest = &rest[end..];
    }
    sum
}

fn argument(text: &str) -> EffectArgument {
    match text.chars().next().unwrap() {
        '?' | '-' | '0'..='9' => expression(text).into(),
        _ => term(text).into(),
    }
}

fn effect(text: &str) -> Effect {
    match text.strip_suffix(')') {
        Some(open) => {
            let (functor, args) = open.split_once('(').unwrap();
            Effect::new(functor, args.split(',').map(argument)).unwrap()
        }
        None => Effect::new(text, []).unwrap(),
    }
}

fn comparison(text: &str) -> Comparison {
    let at = text.find(['<', '>']).unwrap();
    let or_equal = text[at + 1..].starts_with('=');
    let relation = match (text[at..].starts_with('<'), or_equal) {
        (true, false) => Relation::Less,
        (true, true) => Relation::AtMost,
        (false, false) => Relation::Greater,
        (false, true) => Relation::AtLeast,
    };
    let right = &text[at + 1 + usize::from(or_equal)..];
    Comparison::new(expression(&text[..at]), relation, expression(right))
}

fn plain(text: &str) -> Vec<Fact> {
    let effects = text.split_whitespace().map(effect);
    effects
        .map(|effect| effect.as_fact().expect("only `adds` holds a sum").clone())
        .collect()
}

/// The facts, then the comparisons.
fn conditions(text: &str) -> (Vec<Fact>, Vec<Comparison>) {
    let is_comparison = |item: &&str| item.contains(['<', '>']);
    let (comparisons, facts): (Vec<&str>, Vec<&str>) =
        text.split_whitespace().partition(is_comparison);
    let comparisons = comparisons.into_iter().map(comparison).collect();
    (plain(&facts.join(" ")), comparisons)
}

fn num_op(head: &str, needs: &str, adds: &str, deletes: &str, cost: f64) -> OperatorSchema {
    let mut head = head.split_whitespace();
    let (needs, comparisons) = conditions(needs);
    OperatorSchema::new(
        head.next().unwrap(),
        head.map(|parameter| Variable::new(&parameter[1..]).unwrap()),
        needs,
        [],
        plain(deletes),
    )
    .unwrap()
    .with_comparisons(comparisons)
    .with_add_list(adds.split_whitespace().map(effect))
    .with_cost(ActionCost::Static(Cost::new(cost).unwrap()))
}

fn num_world(
    start: &str,
    operators: impl IntoIterator<Item = OperatorSchema>,
    goal: &str,
) -> World {
    let (conditions, comparisons) = conditions(goal);
    World {
        start: State::from_facts(plain(start).iter().map(|fact| fact.to_ground().unwrap())),
        schemas: SchemaSet::create(operators).unwrap(),
        goal: Goal::with_comparisons(conditions, comparisons).unwrap(),
    }
}

fn collect() -> OperatorSchema {
    num_op("Collect", "coins(?n)", "coins(?n+1)", "coins(?n)", 1.0)
}

fn shoot() -> OperatorSchema {
    num_op(
        "Shoot ?e",
        "hp(?e,?h) ammo(?a) ?a>=1",
        "hp(?e,?h-3) ammo(?a-1)",
        "hp(?e,?h) ammo(?a)",
        1.0,
    )
}

fn assert_exhausted(world: &World) {
    for options in [forward(), forward_fast()] {
        let outcome = world.plan(&options);
        assert_eq!(
            failure(&outcome).kind(),
            PlanningFailureKind::SearchExhausted
        );
    }
}

// --- models that compute ---

#[test]
fn a_counter_without_a_limit_is_counted_up() {
    let world = num_world("coins(0)", [collect()], "coins(?n) ?n>=3");
    for options in [forward(), forward_fast()] {
        let outcome = world.plan(&options);
        assert_eq!(steps(&outcome), ["Collect"; 3]);
        assert_eq!(counts(&outcome), (3, 4));
        assert_eq!(diagnostics(&outcome).ground_steps(), 3);
    }
}

#[test]
fn the_step_limit_can_end_the_search() {
    let world = num_world("coins(0)", [collect()], "coins(?n) ?n>=100");
    let outcome = world.plan(&forward().with_max_ground_steps(Some(50)));
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::GroundStepLimitReached
    );
    assert_eq!(diagnostics(&outcome).ground_steps(), 50);
    assert_eq!(counts(&outcome), (0, 1));

    let outcome = world.plan(&forward().with_max_ground_steps(Some(100)));
    assert_eq!(steps(&outcome).len(), 100);
    assert_eq!(diagnostics(&outcome).ground_steps(), 100);
}

#[test]
fn a_step_that_needs_nothing_is_made_when_no_fact_holds() {
    let make = num_op("Make", "", "c(0)", "", 1.0);
    let raise = num_op("Inc", "c(?n) ?n<5", "c(?n+1)", "c(?n)", 1.0);
    let world = num_world("", [make, raise], "c(?n) ?n>=2");
    for options in [forward(), forward_fast()] {
        assert_eq!(steps(&world.plan(&options)), ["Make", "Inc", "Inc"]);
    }
}

#[test]
fn a_goal_with_a_false_comparison_of_numbers_ends_before_setup() {
    let walk = num_op("Walk", "coins(?n)", "walked", "", 1.0);
    for operator in [collect(), walk] {
        for goal in ["1>2", "coins(?n) ?n>=3 1>2"] {
            let world = num_world("coins(0)", [operator.clone()], goal);
            for options in [forward(), forward_fast()] {
                let outcome = world.plan(&options);
                assert_eq!(
                    failure(&outcome).kind(),
                    PlanningFailureKind::SearchExhausted
                );
                assert_eq!(counts(&outcome), (0, 0));
                assert_eq!(diagnostics(&outcome).ground_steps(), 0);
            }
        }
    }
    let world = num_world("coins(0)", [collect()], "coins(?n) ?n>=1 2>1");
    assert_eq!(steps(&world.plan(&forward())), ["Collect"]);
}

#[test]
fn a_goal_that_nothing_can_change_is_exhausted_at_once() {
    let world = num_world("hpMe(10) coins(0)", [collect()], "hpMe(?h) ?h<5");
    assert_exhausted(&world);
    let outcome = world.plan(&forward());
    assert_eq!(counts(&outcome), (0, 1));
    assert_eq!(diagnostics(&outcome).ground_steps(), 0);
}

#[test]
fn a_bounded_counter_exhausts_an_impossible_goal() {
    let up = num_op("Up", "c(?n) ?n<5", "c(?n+1)", "c(?n)", 1.0);
    let down = num_op("Down", "c(?n) ?n>0", "c(?n-1)", "c(?n)", 1.0);
    assert_exhausted(&num_world("c(2)", [up, down], "c(?n) ?n>5"));
}

#[test]
fn a_goal_further_than_the_estimate_looks_is_still_reached_at_least_cost() {
    let bundle = num_op("Bundle", "coins(?n)", "coins(?n+100)", "coins(?n)", 99.0);
    let world = num_world("coins(0)", [collect(), bundle], "coins(?n) ?n>=30");
    for cut_off in [1, 5, 20] {
        let tuning = Tuning {
            cut_off,
            ..Tuning::default()
        };
        let outcome = world.plan_tuned(&forward(), Estimate::Max, tuning);
        assert_eq!(cost(&outcome).to_bits(), 30f64.to_bits());
    }

    let far = num_world("coins(0)", [collect()], "coins(?n) ?n>=1100");
    assert_eq!(steps(&far.plan(&forward())).len(), 1_100);
}

#[test]
fn damage_and_ammunition_are_counted_together() {
    let world = num_world(
        "hp(goblin,7) hp(troll,3) ammo(4)",
        [shoot()],
        "hp(goblin,?h) ?h<=0",
    );
    let outcome = world.plan(&forward());
    assert_eq!(steps(&outcome), ["Shoot goblin"; 3]);
    let plan = outcome.unwrap().plan().clone();
    assert_eq!(plan.validate(&world.start), PlanValidity::Valid);
    let trace = plan.simulate(&world.start).unwrap();
    let last = plain("hp(goblin,-2) hp(troll,3) ammo(1)");
    for fact in last {
        assert!(trace.final_state().contains(&fact.to_ground().unwrap()));
    }

    assert_exhausted(&num_world(
        "hp(goblin,7) ammo(2)",
        [shoot()],
        "hp(goblin,?h) ?h<=0",
    ));
}

#[test]
fn a_goal_needs_one_binding_for_its_facts_and_comparisons() {
    let world = num_world(
        "hp(crate,0) hp(goblin,3) enemy(goblin) ammo(1)",
        [shoot()],
        "hp(?e,?h) ?h<=0 enemy(?e)",
    );
    assert_eq!(steps(&world.plan(&forward())), ["Shoot goblin"]);
}

#[test]
fn a_step_whose_sum_gives_no_number_does_not_exist() {
    let add = num_op("Add", "count(?n)", "count(?n+1)", "count(?n)", 1.0);
    let world = num_world("count(9223372036854775806)", [add], "count(?n) ?n<0");
    assert_exhausted(&world);
    assert_eq!(
        diagnostics(&world.plan(&forward())).ground_steps(),
        1,
        "only the step to the largest integer"
    );

    let statue = num_world("hp(statue,none) ammo(9)", [shoot()], "hp(statue,?h) ?h<=0");
    assert_exhausted(&statue);
    assert_eq!(diagnostics(&statue.plan(&forward())).ground_steps(), 0);
}

#[test]
fn an_integer_and_a_double_make_different_facts() {
    let chip = num_op("Chip", "hp(?h)", "hp(?h-1.0)", "hp(?h)", 1.0);
    let world = |goal| num_world("hp(4)", [chip.clone()], goal);
    assert_eq!(steps(&world("hp(3.0)").plan(&forward())), ["Chip"]);
    let limited = forward().with_max_iterations(Some(20));
    let outcome = world("hp(3)").plan(&limited);
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::IterationLimitReached
    );
}

#[test]
fn adding_nothing_keeps_the_fact() {
    let touch = num_op("Touch", "ammo(?a)", "ammo(?a-0) touched", "ammo(?a)", 1.0);
    let world = num_world("ammo(3)", [touch], "touched ammo(3)");
    assert_eq!(steps(&world.plan(&forward())), ["Touch"]);
}

#[test]
fn an_unbound_parameter_is_refused_in_a_model_that_computes() {
    let send = num_op("Send ?to", "coins(?n)", "coins(?n+1) sent(?to)", "", 1.0);
    let outcome = num_world("coins(0)", [send], "sent(a)").plan(&forward());
    let refusal = failure(&outcome).refusal().unwrap();
    assert_eq!(refusal.operator(), Some("Send"));
}

#[test]
fn cancellation_ends_a_search_without_an_end() {
    let token = CancellationToken::new();
    token.cancel();
    let world = num_world("coins(0)", [collect()], "coins(?n) ?n<0");
    let options = forward().with_cancellation(token);
    assert_eq!(
        failure(&world.plan(&options)).kind(),
        PlanningFailureKind::Cancelled
    );
}

// --- models that only compare ---

#[test]
fn a_model_that_only_compares_lists_its_steps_first() {
    let fill = |needs| num_op("Fill ?s", needs, "filled(?s)", "", 1.0);
    let start = "slot(1) slot(2) slot(3) slot(4) slot(5)";
    let outcome = num_world(start, [fill("slot(?s) ?s>=4")], "filled(?s) ?s>4").plan(&forward());
    assert_eq!(steps(&outcome), ["Fill 5"]);
    // A step that a comparison rules out does not count.
    assert_eq!(diagnostics(&outcome).ground_steps(), 2);

    let options = forward().with_max_ground_steps(Some(1));
    let outcome = num_world(start, [fill("slot(?s) ?s>=4")], "filled(5)").plan(&options);
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::GroundStepLimitReached
    );
    assert_eq!(counts(&outcome), (0, 0));

    // No reached fact meets the goal, so no node is created.
    let outcome = num_world(start, [fill("slot(?s) ?s>=4")], "filled(?s) ?s<4").plan(&forward());
    assert_eq!(
        failure(&outcome).kind(),
        PlanningFailureKind::SearchExhausted
    );
    assert_eq!(counts(&outcome), (0, 0));
}

// --- interchangeable objects ---

#[test]
fn numbers_are_not_interchangeable_once_something_compares() {
    // Each slot can be freed and squeezed into; only one of them is large enough to enter.
    let free = num_op("Free ?s", "slot(?s) full(?s)", "open(?s)", "full(?s)", 1.0);
    let enter = num_op("Enter", "open(?s) ?s>=4", "inside", "", 1.0);
    let squeeze = num_op("Squeeze", "open(?s)", "inside", "", 9.0);
    let world = num_world(
        "slot(3) slot(5) full(3) full(5)",
        [free, enter, squeeze],
        "inside",
    );
    assert_eq!(steps(&world.plan(&forward())), ["Free 5", "Enter"]);
}

#[test]
fn a_step_deletes_a_fact_that_was_not_met_when_the_step_was_made() {
    let raise = num_op("Raise", "c(?n) ?n<3", "c(?n+1)", "c(?n) flag", 1.0);
    let mark = num_op("Mark", "c(0)", "flag", "", 1.0);
    assert_exhausted(&num_world("c(0)", [raise, mark], "c(2) flag"));
}

fn pay_for_trees(by_name: bool) -> World {
    let fell = num_op(
        "Fell ?t",
        "tree(?t) wood(?w)",
        "wood(?w+1)",
        "tree(?t) wood(?w)",
        1.0,
    );
    let fell = if by_name {
        priced(fell, |arguments, _| {
            let last = arguments.at(0).known().unwrap().to_string() == "t9";
            if last { 1.0 } else { 2.0 }
        })
    } else {
        fell
    };
    let start = format!("{} wood(0)", many("tree", 10));
    num_world(&start, [fell], "wood(?w) ?w>=2")
}

#[test]
fn a_cost_function_with_a_parameter_turns_groups_off_in_a_model_that_computes() {
    let untouched = Tuning {
        detect_alike: false,
        ..Tuning::default()
    };
    let grouped = pay_for_trees(false);
    let outcome = grouped.plan(&forward());
    let without = grouped.plan_tuned(&forward(), Estimate::Max, untouched);
    assert!(counts(&outcome).1 < counts(&without).1);

    let priced = pay_for_trees(true);
    let outcome = priced.plan(&forward());
    assert_eq!(cost(&outcome).to_bits(), 3f64.to_bits());
    let without = priced.plan_tuned(&forward(), Estimate::Max, untouched);
    assert_eq!(counts(&outcome), counts(&without));
}

// --- generated worlds against an exhaustive search ---

/// A small world in which constant limits hold every number that changes, so its states are finite.
/// `m0` and `m1` hold the same facts in most worlds, and nothing names them.
fn random_numbers(seed: u64) -> World {
    let random = &mut Random(seed.wrapping_mul(0x9E37_79B9_7F4A_7C15) | 1);
    let double = random.percent(15);
    let step = |n: usize| format!("{n}{}", if double { ".5" } else { "" });
    let mut start = vec![
        format!("c({})", random.below(4)),
        format!("d({})", random.below(3)),
        format!("hp(m0,{})", 1 + random.below(3)),
    ];
    start.push(start[2].replace("m0", "m1"));
    if random.percent(30) {
        start.push(format!("hp(m1,{})", random.below(4)));
    }
    if random.percent(40) {
        start.push("on".to_string());
    }
    if random.percent(10) {
        start.push("c(none)".to_string());
    }

    let mut operators = Vec::new();
    for number in 0..2 + random.below(3) {
        let (mut needs, mut adds, mut deletes) = (Vec::new(), Vec::new(), Vec::new());
        let mut head = format!("Op{number}");
        for (fact, variable) in [("c(?a)", "?a"), ("d(?b)", "?b"), ("hp(?m,?h)", "?h")] {
            if random.percent(45) {
                needs.push(fact.to_string());
                if random.percent(70) {
                    let by = step(random.below(3));
                    // Limits in the direction it moves.
                    let (sign, limit) = if random.percent(50) {
                        ('+', format!("{variable}<{}", 1 + random.below(5)))
                    } else {
                        ('-', format!("{variable}>{}", random.below(3)))
                    };
                    adds.push(fact.replace(variable, &format!("{variable}{sign}{by}")));
                    needs.push(limit);
                }
                if random.percent(80) {
                    deletes.push(fact.to_string());
                }
                if variable == "?h" && random.percent(50) {
                    head.push_str(" ?m");
                    if random.percent(50) {
                        adds.push("tag(?m)".to_string());
                    }
                }
            }
        }
        if needs.iter().any(|n| n == "c(?a)") && needs.iter().any(|n| n == "d(?b)") {
            if random.percent(40) {
                needs.push("?a+?b<=5".to_string());
                needs.push("?a+?b>=-5".to_string());
                adds.push("d(?a+?b)".to_string());
            }
            if random.percent(30) {
                needs.push("?a>=?b".to_string());
            }
        }
        if random.percent(30) {
            needs.push("on".to_string());
        }
        match random.below(10) {
            0..=2 => adds.push("on".to_string()),
            3..=4 => deletes.push("on".to_string()),
            _ => {}
        }
        if random.percent(10) {
            adds.push("d(1)".to_string());
        }
        let price = [0.0, 1.0, 1.0, 2.0, 3.0][random.below(5)];
        let schema = num_op(
            &head,
            &needs.join(" "),
            &adds.join(" "),
            &deletes.join(" "),
            price,
        );
        operators.push(if random.percent(10) {
            priced(schema, |arguments, _| {
                let text: String = (0..arguments.len())
                    .map(|i| arguments.at(i).known().unwrap().to_string())
                    .collect();
                f64::from(text.bytes().map(u32::from).sum::<u32>() % 4)
            })
        } else {
            schema
        });
    }
    num_world(&start.join(" "), operators, &random_goal(random))
}

fn random_goal(random: &mut Random) -> String {
    let mut goal = Vec::new();
    for (fact, variable) in [("c(?x)", "?x"), ("d(?y)", "?y"), ("hp(?z,?g)", "?g")] {
        if random.percent(45) {
            goal.push(fact.to_string());
            let relation = random.pick(&["<", "<=", ">", ">="]);
            goal.push(format!("{variable}{relation}{}", random.below(6)));
        }
    }
    if goal.is_empty() || random.percent(25) {
        goal.push(random.pick(&["on", "tag(?z)", "tag(m1)"]).to_string());
    }
    if goal.iter().any(|c| c == "c(?x)") && goal.iter().any(|c| c == "d(?y)") {
        goal.push(random.pick(&["?x>?y", "?x+?y>=6", "?x<=?y-1"]).to_string());
    }
    goal.join(" ")
}

#[test]
fn generated_worlds_with_numbers_agree_with_an_exhaustive_search() {
    let (mut solved, mut impossible, mut computing, mut cut) = (0, 0, 0, 0);
    for seed in 0..4_000 {
        let world = random_numbers(seed);
        if world.goal.is_satisfied_by(&world.start).is_some() {
            continue;
        }
        let max_length = [None, None, Some(2), Some(4)][usize::try_from(seed % 4).unwrap()];
        let Ok(least) = exhaustive(&world, max_length) else {
            continue;
        };
        let computes = world.schemas.schemas().iter();
        computing += u32::from(computes.clone().any(OperatorSchema::computes));
        for (options, estimate) in [(forward(), Estimate::Max), (forward_fast(), Estimate::Sum)] {
            let options = options.with_max_plan_length(max_length);
            let full = world.plan(&options);
            let mut outcomes = vec![world.plan_without_alike(&options, estimate)];
            for cut_off in [1, 5, 50] {
                let tuning = Tuning {
                    cut_off,
                    ..Tuning::default()
                };
                outcomes.push(world.plan_tuned(&options, estimate, tuning));
            }
            cut += u32::from(counts(&outcomes[1]) != counts(&full));
            outcomes.push(full);
            for outcome in &outcomes {
                let label = format!("world {seed}, {estimate:?}, least {least:?}");
                match (outcome, least) {
                    (Ok(success), Some(least)) => {
                        let plan = success.plan();
                        assert_eq!(plan.validate(&world.start), PlanValidity::Valid, "{label}");
                        assert!(max_length.is_none_or(|max| plan.steps().len() <= max));
                        if estimate == Estimate::Max {
                            assert_eq!(cost(outcome).to_bits(), least.to_bits(), "{label}");
                        }
                        solved += 1;
                    }
                    (Err(failure), None) => {
                        let kind = failure.kind();
                        assert_eq!(kind, PlanningFailureKind::SearchExhausted, "{label}");
                        impossible += 1;
                    }
                    (found, _) => panic!("{label}: the planner says {found:?}"),
                }
            }
        }
    }
    // The generator still makes worlds that try each rule.
    assert!(solved > 1_000, "{solved} solved");
    assert!(impossible > 1_000, "{impossible} impossible");
    assert!(computing > 1_000, "{computing} that compute");
    assert!(cut > 100, "{cut} where the cut-off mattered");
}

#[test]
fn the_order_of_the_start_facts_changes_nothing_with_numbers() {
    for seed in 0..1_000 {
        let mut world = random_numbers(seed);
        let first = world.plan(&forward());
        let mut facts: Vec<GroundFact> = world.start.facts().cloned().collect();
        facts.reverse();
        world.start = State::from_facts(facts);
        let second = world.plan(&forward());
        assert_eq!(counts(&first), counts(&second), "world {seed}");
        let ground_steps = |outcome| diagnostics(outcome).ground_steps();
        assert_eq!(ground_steps(&first), ground_steps(&second), "world {seed}");
        assert_eq!(first.is_ok(), second.is_ok(), "world {seed}");
        if first.is_ok() {
            assert_eq!(steps(&first), steps(&second), "world {seed}");
        }
    }
}

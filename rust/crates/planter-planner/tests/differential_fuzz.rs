//! Differential fuzz of the planner against a brute-force forward search, for Epic 16 (the
//! complete clobber check, `openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/design.md`,
//! "Testing Approach → Differential fuzz"; see also
//! `docs/adr/0009-complete-clobber-check-through-nogoods.md` for the recorded figures).
//!
//! It generates seeded random STRIPS-like domains over the constants `{a, b, c}`, builds them
//! through the public planner API only ([`planter_planner::plan`], [`OperatorSchema`],
//! [`SchemaSet`], [`Goal`]), and computes ground truth with an independent brute-force forward
//! search over grounded actions, up to a plan length of 5. It asserts three things for a fixed seed
//! set, under both the default options and `branchOverTiedConditions`:
//!
//! - every plan the planner returns is sound (see [`Outcome`] for the full definition): it
//!   validates from the initial state and achieves the goal, its declared cost equals the sum of
//!   its steps' costs, every step is a real grounding of its named schema (not a fabricated
//!   effect list), it is not cheaper than the brute-force optimum, and brute force agrees a plan
//!   exists at all within 5 steps. This does **not** assert optimality: `Planter`'s heuristic is not
//!   admissible (see `docs/designs/planner.md`), so the planner is free to return a plan costlier
//!   than brute force's, which is correctly accepted as sound;
//! - no domain the brute-force search solves is reported as exhausted (ADR-0020);
//! - the planner solves at least a floor count of the domains the brute-force search proves
//!   solvable.
//!
//! This is **not** the full 20,000-domain sweep the design table reports (that comparison was run
//! once, by hand, against the pre-change commit 9f05f0e, and its figures are recorded in the
//! commit message and ADR-0009 — see the plan's "Ruling: the fuzz's conservative comparison").
//! This committed test uses a smaller fixed seed set so it runs in reasonable time under
//! `--ignored`; the seed count and base are overridable via `PLANTER_FUZZ_N` and `PLANTER_FUZZ_BASE`
//! for local investigation, but the asserted floors are only valid for the default seed set. The
//! sweep runs single-threaded (unlike the spike, which parallelized it): it runs the planner
//! against every generated domain, including ones brute force proves unsolvable (needed so a
//! planner "solution" there is caught as unsound, not silently skipped — see [`Outcome`]), so most
//! of the wall time is exhausting the search on those. Measured for the default seed set: about 90s
//! release.
//!
//! A second, smaller test uses the same worlds to check that true limits change no answer
//! (`true_limits_change_no_answer`). It runs by default.
//!
//! `#[ignore]` keeps the sweep out of `cargo test --workspace` and CI (a domain-generating fuzz sweep
//! does not belong in the default fast suite). Run it explicitly:
//!
//! ```text
//! cargo test -p planter-planner --test differential_fuzz -- --ignored --nocapture
//! ```

// The domain generator below deals only in small, hand-bounded counts (at most 4 predicates,
// arity 2, 3 constants — see `CONSTS`/`SVARS`/`GVARS` and the `range(..)` calls in `generate`),
// so every `usize -> u8`/`usize -> u32` cast here is truncation-safe by construction, and
// `Rng::chance`'s `% 1_000_000` result is always exactly representable in `f64`. Scoped to these
// two lints, matching the precedent in `planter-planner/src/heuristics.rs` and
// `tests/corpus/model.rs` for a narrow, justified cast allow rather than a blanket one.
#![allow(clippy::cast_possible_truncation, clippy::cast_precision_loss)]

use std::collections::{HashMap, HashSet};

use planter_fact_store::State;
use planter_planner::{
    ActionCost, BackwardSettings, Cost, Goal, Limit, OperatorSchema, PlanValidity, PlannerOptions,
    PlanningFailureKind, SchemaSet,
};
use planter_unification::{Constant, Fact, GroundFact, Term, Variable};

// ---------------------------------------------------------------- PRNG (xorshift64*, seeded)

struct Rng(u64);

impl Rng {
    fn new(seed: u64) -> Self {
        let mut r = Rng(seed.wrapping_mul(0x9E37_79B9_7F4A_7C15) ^ 0xD1B5_4A32_D192_ED03);
        for _ in 0..8 {
            r.next();
        }
        r
    }

    fn next(&mut self) -> u64 {
        let mut x = self.0;
        x ^= x << 13;
        x ^= x >> 7;
        x ^= x << 17;
        self.0 = x;
        x
    }

    fn range(&mut self, lo: usize, hi: usize) -> usize {
        lo + (self.next() % ((hi - lo + 1) as u64)) as usize
    }

    fn chance(&mut self, p: f64) -> bool {
        (self.next() % 1_000_000) as f64 / 1_000_000.0 < p
    }
}

// ---------------------------------------------------------------- domain model

const CONSTS: [&str; 3] = ["a", "b", "c"];
const SVARS: [&str; 3] = ["x", "y", "z"]; // x,y parameters; z precondition-local
const GVARS: [&str; 2] = ["x", "w"]; // goal variables

#[derive(Clone, Debug, PartialEq)]
enum Arg {
    C(u8),
    V(u8),
}

#[derive(Clone, Debug, PartialEq)]
struct Atom {
    pred: usize,
    args: Vec<Arg>,
}

#[derive(Clone, Debug)]
struct Sch {
    name: String,
    params: Vec<u8>,
    pre: Vec<Atom>,
    add: Vec<Atom>,
    del: Vec<Atom>,
    cost: u8,
}

#[derive(Clone, Debug)]
struct Dom {
    arities: Vec<usize>,
    schemas: Vec<Sch>,
    init: Vec<(usize, Vec<u8>)>,
    goal: Vec<Atom>,
}

fn gen_atom(rng: &mut Rng, arities: &[usize], vars: &[u8], pvar: f64) -> Atom {
    let pred = rng.range(0, arities.len() - 1);
    let args = (0..arities[pred])
        .map(|_| {
            if !vars.is_empty() && rng.chance(pvar) {
                Arg::V(vars[rng.range(0, vars.len() - 1)])
            } else {
                Arg::C(rng.range(0, 2) as u8)
            }
        })
        .collect();
    Atom { pred, args }
}

fn atom_vars(a: &Atom) -> impl Iterator<Item = u8> + '_ {
    a.args
        .iter()
        .filter_map(|x| if let Arg::V(v) = x { Some(*v) } else { None })
}

fn generate(seed: u64) -> Dom {
    let mut rng = Rng::new(seed);
    let npred = rng.range(2, 4);
    let arities: Vec<usize> = (0..npred).map(|_| rng.range(0, 2)).collect();
    let nsch = rng.range(2, 5);
    let mut schemas = Vec::new();
    for i in 0..nsch {
        let np = rng.range(0, 2);
        let params: Vec<u8> = (0..np as u8).collect();
        let use_precondition_local = rng.chance(0.15);
        let mut pre_vars = params.clone();
        if use_precondition_local {
            pre_vars.push(2);
        }
        let pre: Vec<Atom> = (0..rng.range(0, 2))
            .map(|_| gen_atom(&mut rng, &arities, &pre_vars, 0.7))
            .collect();
        let mut eff_vars = params.clone();
        if pre.iter().any(|a| atom_vars(a).any(|v| v == 2)) {
            eff_vars.push(2);
        }
        let add: Vec<Atom> = (0..rng.range(1, 3))
            .map(|_| gen_atom(&mut rng, &arities, &eff_vars, 0.7))
            .collect();
        let del: Vec<Atom> = (0..rng.range(0, 2))
            .map(|_| gen_atom(&mut rng, &arities, &eff_vars, 0.7))
            .collect();
        // Drop parameters that appear nowhere (keeps the rejection rate down); SchemaSet decides
        // the rest (`UnusedParameter`, `UnbindableParameter`, etc.).
        let used = |v: u8| {
            pre.iter()
                .chain(&add)
                .chain(&del)
                .any(|a| atom_vars(a).any(|w| w == v))
        };
        let params: Vec<u8> = params.into_iter().filter(|&v| used(v)).collect();
        schemas.push(Sch {
            name: format!("S{i}"),
            params,
            pre,
            add,
            del,
            cost: rng.range(1, 3) as u8,
        });
    }
    let mut init = Vec::new();
    for (p, &ar) in arities.iter().enumerate() {
        for t in 0..3usize.pow(ar as u32) {
            if rng.chance(0.35) {
                init.push((p, tuple(t, ar)));
            }
        }
    }
    let gvars: Vec<u8> = if rng.chance(0.2) {
        if rng.chance(0.3) { vec![0, 1] } else { vec![0] }
    } else {
        vec![]
    };
    let goal = (0..rng.range(1, 3))
        .map(|_| gen_atom(&mut rng, &arities, &gvars, 0.5))
        .collect();
    Dom {
        arities,
        schemas,
        init,
        goal,
    }
}

fn tuple(mut t: usize, ar: usize) -> Vec<u8> {
    (0..ar)
        .map(|_| {
            let c = (t % 3) as u8;
            t /= 3;
            c
        })
        .collect()
}

// ---------------------------------------------------------------- public-API conversion

fn pname(p: usize) -> String {
    format!("p{p}")
}

fn to_term(a: &Arg, vars: &[&str]) -> Term {
    match a {
        Arg::C(c) => Term::Constant(Constant::str(CONSTS[*c as usize]).unwrap()),
        Arg::V(v) => Term::Variable(Variable::new(vars[*v as usize]).unwrap()),
    }
}

fn to_fact(a: &Atom, vars: &[&str]) -> Fact {
    Fact::new(&pname(a.pred), a.args.iter().map(|x| to_term(x, vars))).unwrap()
}

/// Builds the domain through the public planner/fact-store/unification API. Returns `None` when
/// `SchemaSet::create` rejects the generated schemas (an expected rejection, not a bug).
fn build(d: &Dom) -> Option<(State, SchemaSet, Goal)> {
    let state = State::from_facts(d.init.iter().map(|(p, args)| {
        GroundFact::new(
            &pname(*p),
            args.iter()
                .map(|c| Constant::str(CONSTS[*c as usize]).unwrap()),
        )
        .unwrap()
    }));
    let schemas = d.schemas.iter().map(|s| {
        OperatorSchema::new(
            &s.name,
            s.params
                .iter()
                .map(|v| Variable::new(SVARS[*v as usize]).unwrap()),
            s.pre.iter().map(|a| to_fact(a, &SVARS)),
            s.add.iter().map(|a| to_fact(a, &SVARS)),
            s.del.iter().map(|a| to_fact(a, &SVARS)),
        )
        .unwrap()
        .with_cost(ActionCost::Static(Cost::new(f64::from(s.cost)).unwrap()))
    });
    let set = SchemaSet::create(schemas).ok()?;
    let goal = Goal::of(d.goal.iter().map(|a| to_fact(a, &GVARS)));
    Some((state, set, goal))
}

// ---------------------------------------------------------------- brute-force ground truth

struct GroundAction {
    schema: usize,
    pre: u64,
    add: u64,
    del: u64,
    cost: u32,
}

fn offsets(d: &Dom) -> Vec<usize> {
    let mut o = Vec::new();
    let mut acc = 0;
    for &ar in &d.arities {
        o.push(acc);
        acc += 3usize.pow(ar as u32);
    }
    o
}

fn bit(off: &[usize], pred: usize, args: &[u8]) -> u64 {
    let mut idx = 0;
    for (i, c) in args.iter().enumerate() {
        idx += (*c as usize) * 3usize.pow(i as u32);
    }
    1u64 << (off[pred] + idx)
}

fn ground_atom(off: &[usize], a: &Atom, asg: &[u8]) -> u64 {
    let args: Vec<u8> = a
        .args
        .iter()
        .map(|x| match x {
            Arg::C(c) => *c,
            Arg::V(v) => asg[*v as usize],
        })
        .collect();
    bit(off, a.pred, &args)
}

fn mask(off: &[usize], atoms: &[Atom], asg: &[u8]) -> u64 {
    atoms.iter().fold(0, |m, a| m | ground_atom(off, a, asg))
}

/// Every ground instantiation of every schema, keyed by which schema produced it — an
/// independent-of-the-planner semantics for "what does this schema do when grounded", used both
/// as brute-force search actions and to cross-check a returned plan step's stored ground lists
/// (see [`step_matches_domain`]). Deduplicated per schema on identical (pre, add, del) masks (z/y
/// assignments that don't occur in that schema's atoms collapse); *not* deduplicated across
/// schemas, since [`step_matches_domain`] needs the schema identity preserved.
fn ground_actions(d: &Dom) -> Vec<GroundAction> {
    let off = offsets(d);
    let mut out = Vec::new();
    for (si, s) in d.schemas.iter().enumerate() {
        let mut per_schema = Vec::new();
        for k in 0..27usize {
            let t = tuple(k, 3);
            per_schema.push((
                mask(&off, &s.pre, &t),
                mask(&off, &s.add, &t),
                mask(&off, &s.del, &t),
            ));
        }
        per_schema.sort_unstable();
        per_schema.dedup();
        out.extend(per_schema.into_iter().map(|(pre, add, del)| GroundAction {
            schema: si,
            pre,
            add,
            del,
            cost: u32::from(s.cost),
        }));
    }
    out
}

fn init_mask(d: &Dom) -> u64 {
    let off = offsets(d);
    d.init.iter().fold(0, |m, (p, a)| m | bit(&off, *p, a))
}

fn goal_masks(d: &Dom) -> Vec<u64> {
    let off = offsets(d);
    (0..9).map(|k| mask(&off, &d.goal, &tuple(k, 2))).collect()
}

/// Minimum-cost plan of length at most `maxlen`, by exhaustive breadth-first layering over ground
/// actions (state space capped at 2^(sum of predicate arities), which fits in a `u64` for this
/// generator's small predicate/arity bounds). `None` when no such plan exists.
fn brute(d: &Dom, maxlen: usize) -> Option<u32> {
    let acts = ground_actions(d);
    let gms = goal_masks(d);
    let holds = |s: u64| gms.iter().any(|g| g & s == *g);
    let s0 = init_mask(d);
    let mut best: HashMap<u64, u32> = HashMap::new();
    best.insert(s0, 0);
    let mut layer = vec![(s0, 0u32)];
    let mut ans: Option<u32> = if holds(s0) { Some(0) } else { None };
    for _ in 1..=maxlen {
        let mut next: HashMap<u64, u32> = HashMap::new();
        for &(s, c) in &layer {
            for a in &acts {
                if a.pre & s != a.pre {
                    continue;
                }
                let t = (s & !a.del) | a.add;
                let nc = c + a.cost;
                if best.get(&t).is_some_and(|&b| b <= nc) || next.get(&t).is_some_and(|&b| b <= nc)
                {
                    continue;
                }
                next.insert(t, nc);
            }
        }
        for (&t, &c) in &next {
            best.insert(t, c);
            if holds(t) && ans.is_none_or(|bc| c < bc) {
                ans = Some(c);
            }
        }
        layer = next.into_iter().collect();
    }
    ans
}

// ---------------------------------------------------------------- planner run + soundness check

/// Cross-checks one returned plan step's stored ground fact lists against the domain's own
/// ground-action semantics: `(schema, pre-mask, add-mask, delete-mask)` must match some actual
/// grounding of the schema the step names. This does not trust the stored lists the way
/// [`planter_planner::Plan::simulate`]/`validate` do (they apply a step's stored add/delete lists
/// directly, so a step whose stored lists were fabricated rather than derived from its named
/// schema would still "validate"); this check derives the step's effective masks independently
/// and looks them up.
fn step_matches_domain(
    d: &Dom,
    off: &[usize],
    acts: &[GroundAction],
    step: &planter_planner::PlanStep,
) -> bool {
    let Some(si) = d.schemas.iter().position(|s| s.name == step.schema_name()) else {
        return false;
    };
    let to_mask = |facts: &[GroundFact]| -> u64 {
        facts.iter().fold(0, |acc, f| {
            let Ok(p) = f.functor()[1..].parse::<usize>() else {
                return acc | 1 << 63;
            };
            let mut ok = true;
            let args: Vec<u8> = f
                .args()
                .iter()
                .map(|c| {
                    CONSTS
                        .iter()
                        .position(|k| c.to_string() == *k)
                        .unwrap_or_else(|| {
                            ok = false;
                            0
                        }) as u8
                })
                .collect();
            if !ok {
                return acc | 1 << 63;
            }
            acc | bit(off, p, &args)
        })
    };
    let (pre, add, del) = (
        to_mask(step.preconditions()),
        to_mask(step.add_list()),
        to_mask(step.delete_list()),
    );
    acts.iter()
        .any(|g| g.schema == si && g.pre == pre && g.add == add && g.del == del)
}

/// A run's outcome, classified against the brute-force ground truth `bf` (the optimal cost over
/// plans of length at most 5, or `None` if brute force proves the domain unsolvable in that
/// bound): whether the planner solved the domain, and if so, its cost and whether the returned
/// plan is **sound** — meaning all of:
/// - it validates from the initial state and achieves the goal ([`PlanValidity::Valid`]);
/// - its declared total cost matches the sum of its steps' costs;
/// - every step's stored ground lists actually match some grounding of its named schema
///   ([`step_matches_domain`]);
/// - brute force agrees a plan exists at all (`bf.is_some()`) and this plan's cost is not cheaper
///   than the brute-force optimum (a "solution" cheaper than brute force's exhaustive optimum, or
///   found where brute force proved none exists, is a contradiction, not a better answer).
enum Outcome {
    Solved {
        sound: bool,
    },
    /// No plan was returned. `exhausted` is whether the planner reported that none exists.
    Unsolved {
        exhausted: bool,
    },
}

/// A domain and its ground-truth semantics, bundled to keep [`run`]'s argument count sane.
struct DomainTruth<'a> {
    dom: &'a Dom,
    offsets: &'a [usize],
    actions: &'a [GroundAction],
    brute_force: Option<u32>,
}

fn run(
    truth: &DomainTruth<'_>,
    state: &State,
    set: &SchemaSet,
    goal: &Goal,
    branch: bool,
) -> Outcome {
    let opts = PlannerOptions::default()
        .with_strategy(BackwardSettings::default().with_branch_over_tied_conditions(branch))
        .with_max_iterations(Some(20_000))
        .with_max_plan_length(Some(5));
    match planter_planner::plan(state, set, goal, &opts) {
        Ok(solution) => {
            let plan = solution.plan();
            let mut sound = plan.validate(state) == PlanValidity::Valid;
            let declared_cost = plan.total_cost().value();
            let summed_cost: f64 = plan.steps().iter().map(|s| s.cost().value()).sum();
            if (declared_cost - summed_cost).abs() > f64::EPSILON {
                sound = false;
            }
            if !plan
                .steps()
                .iter()
                .all(|s| step_matches_domain(truth.dom, truth.offsets, truth.actions, s))
            {
                sound = false;
            }
            // `Cost` is non-negative by construction (`Cost::new` rejects negative values), so
            // `declared_cost` is always representable as a `u32` here.
            #[allow(clippy::cast_sign_loss)]
            let cost = declared_cost as u32;
            match truth.brute_force {
                None => sound = false, // planner solved what brute force proved unsolvable
                Some(bc) if cost < bc => sound = false, // cheaper than the exhaustive optimum: impossible
                _ => {}
            }
            Outcome::Solved { sound }
        }
        Err(failure) => Outcome::Unsolved {
            exhausted: failure.kind() == PlanningFailureKind::SearchExhausted,
        },
    }
}

// ---------------------------------------------------------------- true limits (ADR-0017)

/// Every state the actions can reach from the start, or `None` when there are more than `most`.
fn reachable(d: &Dom, most: usize) -> Option<Vec<u64>> {
    let actions = ground_actions(d);
    let mut states = vec![init_mask(d)];
    let mut known: HashSet<u64> = states.iter().copied().collect();
    let mut next = 0;
    while next < states.len() {
        let state = states[next];
        next += 1;
        for action in &actions {
            let after = (state & !action.del) | action.add;
            if action.pre & state == action.pre && known.insert(after) {
                states.push(after);
                if states.len() > most {
                    return None;
                }
            }
        }
    }
    Some(states)
}

/// Random limits, each with the least count that is true in every one of `states`. The patterns
/// share only the key, as registration requires.
fn true_limits(rng: &mut Rng, d: &Dom, states: &[u64]) -> Vec<Limit> {
    const KEY: u8 = 0;
    const NAMES: [&str; 5] = ["k", "a", "b", "c", "d"];
    let off = offsets(d);
    let mut limits = Vec::new();
    for _ in 0..4 {
        let keyed = rng.chance(0.5);
        let mut fresh = KEY;
        let mut patterns = Vec::new();
        for _ in 0..rng.range(1, 2) {
            let pred = rng.range(0, d.arities.len() - 1);
            let arity = d.arities[pred];
            if keyed && arity == 0 {
                continue;
            }
            let key_at = rng.range(0, arity.max(1) - 1);
            let args = (0..arity)
                .map(|at| {
                    if keyed && at == key_at {
                        Arg::V(KEY)
                    } else if rng.chance(0.3) {
                        Arg::C(rng.range(0, 2) as u8)
                    } else {
                        fresh += 1;
                        Arg::V(fresh)
                    }
                })
                .collect();
            patterns.push(Atom { pred, args });
        }
        if patterns.is_empty() {
            continue;
        }
        // For each value of the key, the facts that match a pattern.
        let mut groups = [0u64; 3];
        for values in 0..3usize.pow(5) {
            let values = tuple(values, 5);
            let group = if keyed { values[KEY as usize] } else { 0 };
            groups[group as usize] |= mask(&off, &patterns, &values);
        }
        let count = states
            .iter()
            .flat_map(|state| groups.map(|group| (state & group).count_ones()))
            .max()
            .unwrap_or(0);
        limits.push(Limit::new(
            count.max(1),
            keyed.then(|| Variable::new(NAMES[KEY as usize]).unwrap()),
            patterns.iter().map(|pattern| to_fact(pattern, &NAMES)),
        ));
    }
    limits
}

/// A true limit only removes search: `forward` gives the same least cost or the same "impossible"
/// with and without it, and `backward` never calls a goal impossible that has a plan.
#[test]
fn true_limits_change_no_answer() {
    let (mut solvable, mut impossible, mut proved_by_limits) = (0, 0, 0);
    for seed in 1..=3_000 {
        let d = generate(seed);
        let Some((state, plain, goal)) = build(&d) else {
            continue;
        };
        if goal.is_satisfied_by(&state).is_some() {
            continue;
        }
        let Some(states) = reachable(&d, 2_000) else {
            continue;
        };
        let limits = true_limits(&mut Rng::new(seed ^ 0x5EED), &d, &states);
        let limited =
            SchemaSet::create_with_limits(plain.schemas().iter().cloned(), limits.clone()).unwrap();
        let has_plan = states
            .iter()
            .any(|state| goal_masks(&d).iter().any(|goal| goal & state == *goal));

        let forward = |schemas| {
            planter_planner::plan(&state, schemas, &goal, &PlannerOptions::default())
                .map(|success| success.plan().total_cost())
                .map_err(|failure| failure.kind())
        };
        let (without, with) = (forward(&plain), forward(&limited));
        // The strategy refuses some models, but a goal that breaks a limit is answered before that.
        if without != Err(PlanningFailureKind::StrategyCannotHandleModel) {
            assert_eq!(without, with, "seed {seed}, {limits:?}");
            assert_eq!(without.is_ok(), has_plan, "seed {seed}");
        }

        // Without a length limit some searches reject candidates without end and create no node.
        let options = PlannerOptions::default()
            .with_strategy(BackwardSettings::default())
            .with_max_iterations(Some(300))
            .with_max_plan_length(Some(5));
        let has_plan = brute(&d, 5).is_some();
        let backward = |schemas| planter_planner::plan(&state, schemas, &goal, &options);
        let with = backward(&limited);
        let exhausted = |outcome: &Result<_, planter_planner::PlanningFailure>| matches!(outcome, Err(f) if f.kind() == PlanningFailureKind::SearchExhausted);
        if has_plan {
            solvable += 1;
            assert!(!exhausted(&with), "seed {seed}, {limits:?}");
        } else {
            impossible += 1;
            if exhausted(&with) && !exhausted(&backward(&plain)) {
                proved_by_limits += 1;
            }
        }
        match with {
            Ok(success) => assert_eq!(
                success.plan().validate(&state),
                PlanValidity::Valid,
                "seed {seed}"
            ),
            Err(failure) => assert_ne!(
                failure.kind(),
                PlanningFailureKind::LimitBroken,
                "seed {seed}: {failure}"
            ),
        }
    }
    println!("{solvable} solvable, {impossible} impossible, {proved_by_limits} proved by limits");
    // Otherwise the limits did nothing and the test shows nothing.
    assert!(solvable > 300 && impossible > 300 && proved_by_limits > 20);
}

// ---------------------------------------------------------------- the fuzz test

/// Runs the fixed seed set under one option set (`branch = false` for default,
/// `branch = true` for `branchOverTiedConditions`) and returns `(solved, unsound, falsely
/// exhausted)` counts over the brute-force-solvable domains only. Unsolvable-by-brute-force domains are excluded from
/// `solved`'s denominator but a planner "solution" there is still counted `unsound` (see
/// [`Outcome`]).
fn fuzz_option_set(seeds: &[u64], branch: bool) -> (u64, u64, u64) {
    let (mut solved, mut unsound, mut falsely_exhausted) = (0u64, 0u64, 0u64);
    for &seed in seeds {
        let d = generate(seed);
        let Some((state, set, goal)) = build(&d) else {
            continue;
        };
        if goal.is_satisfied_by(&state).is_some() {
            continue; // already satisfied: not a search case
        }
        let offsets = offsets(&d);
        let actions = ground_actions(&d);
        let brute_force = brute(&d, 5);
        let truth = DomainTruth {
            dom: &d,
            offsets: &offsets,
            actions: &actions,
            brute_force,
        };
        match run(&truth, &state, &set, &goal, branch) {
            Outcome::Solved { sound } => {
                if brute_force.is_some() {
                    solved += 1;
                }
                if !sound {
                    unsound += 1;
                }
            }
            Outcome::Unsolved { exhausted } => {
                if exhausted && brute_force.is_some() {
                    falsely_exhausted += 1;
                }
            }
        }
    }
    (solved, unsound, falsely_exhausted)
}

/// Fixed default seed set: 2,000 seeds starting at 1. Smaller than the design's one-time
/// 20,000-domain sweep (see module docs) so `--ignored` runs in reasonable time; overridable via
/// `PLANTER_FUZZ_N` / `PLANTER_FUZZ_BASE` for local investigation, but the floors below are only
/// meaningful for the default set.
const DEFAULT_SEED_COUNT: u64 = 2_000;
const DEFAULT_SEED_BASE: u64 = 1;

/// Solved-count floors for the default seed set: the exact counts measured on this code (release
/// build, three repeated runs, byte-identical output every time — the generator, brute force, and
/// planner runs here are single-threaded and deterministic for a fixed seed, so there is no run
/// variance to leave headroom for). Any drop below these is a real regression. Only meaningful
/// for the default seed set (`DEFAULT_SEED_COUNT` seeds starting at `DEFAULT_SEED_BASE`); the
/// test skips the floor assertions when overridden via `PLANTER_FUZZ_N`/`PLANTER_FUZZ_BASE`.
const DEFAULT_SOLVED_FLOOR: u64 = 535;
const BRANCHING_SOLVED_FLOOR: u64 = 534;

#[test]
#[ignore = "opt-in differential fuzz sweep; run with \
            `cargo test -p planter-planner --test differential_fuzz -- --ignored --nocapture`"]
fn differential_fuzz_is_sound_and_meets_solved_floor() {
    let n: u64 = std::env::var("PLANTER_FUZZ_N")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(DEFAULT_SEED_COUNT);
    let base: u64 = std::env::var("PLANTER_FUZZ_BASE")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(DEFAULT_SEED_BASE);
    let seeds: Vec<u64> = (base..base + n).collect();

    let (solved_default, unsound_default, falsely_exhausted_default) =
        fuzz_option_set(&seeds, false);
    let (solved_branch, unsound_branch, falsely_exhausted_branch) = fuzz_option_set(&seeds, true);

    println!(
        "[differential_fuzz] seeds={n} base={base} default: solved={solved_default} \
         unsound={unsound_default} floor={DEFAULT_SOLVED_FLOOR} | branching: solved={solved_branch} \
         unsound={unsound_branch} floor={BRANCHING_SOLVED_FLOOR}"
    );

    assert_eq!(
        unsound_default, 0,
        "unsound plan(s) returned under default options"
    );
    assert_eq!(
        unsound_branch, 0,
        "unsound plan(s) returned under branchOverTiedConditions"
    );
    // ADR-0020: with revisits unbounded, exhaustion means that no plan exists within the length
    // limit, which is brute force's own.
    assert_eq!(
        (falsely_exhausted_default, falsely_exhausted_branch),
        (0, 0),
        "solvable domain(s) reported as exhausted (default, branching)"
    );

    // The floors are measured for exactly the default seed set; an overridden sweep (local
    // investigation via PLANTER_FUZZ_N/PLANTER_FUZZ_BASE) still gets the soundness assertions above,
    // but not a floor comparison that would not mean what it says.
    if n == DEFAULT_SEED_COUNT && base == DEFAULT_SEED_BASE {
        assert!(
            solved_default >= DEFAULT_SOLVED_FLOOR,
            "solved count regressed under default options: {solved_default} < floor {DEFAULT_SOLVED_FLOOR}"
        );
        assert!(
            solved_branch >= BRANCHING_SOLVED_FLOOR,
            "solved count regressed under branchOverTiedConditions: {solved_branch} < floor {BRANCHING_SOLVED_FLOOR}"
        );
    }
}

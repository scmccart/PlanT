//! What a model states about its own world: [`Limit`], and the two tests of whether one is broken.
//! See "Limits" in `docs/designs/planner.md`.

use std::collections::HashMap;
use std::fmt;
use std::sync::Arc;

use planter_fact_store::State;
use planter_unification::{Fact, GroundFact, Substitution, Term, Variable};

use crate::plan::PlanStep;
use crate::planner::{compare_conditions, compare_ground_facts};

/// A statement that few facts of some shape can hold together, such as "a unit is in one place".
///
/// It says that in every state the operators can reach from the start facts, for each value of the
/// [`key`](Self::key), at most [`count`](Self::count) distinct facts match the
/// [`patterns`](Self::patterns). With no key, all matching facts count together.
///
/// **The planner believes a limit and never checks it against the operators.** A true one lets it
/// answer an impossible goal at once, and drop work under
/// [`Backward`](crate::PlanningStrategy::Backward). A false one can hide a plan, though it can
/// never make the planner return a plan that does not validate.
///
/// This is authoring data. [`SchemaSet::create_with_limits`](crate::SchemaSet::create_with_limits)
/// checks it.
///
/// ```
/// use planter_planner::Limit;
/// use planter_unification::{Fact, Term, Variable};
///
/// // An item is in one room or in the hand.
/// let item = Variable::new("item").unwrap();
/// let room = Variable::new("room").unwrap();
/// let limit = Limit::new(
///     1,
///     [item.clone()],
///     [
///         Fact::new("in", [Term::from(item.clone()), Term::from(room)]).unwrap(),
///         Fact::new("holding", [Term::from(item)]).unwrap(),
///     ],
/// );
/// assert_eq!(limit.to_string(), "limit 1 per ?item in(?item, ?room), holding(?item)");
/// ```
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct Limit {
    count: u32,
    // A set, held without repeats in one fixed order, so that derived equality is set equality.
    key: Arc<[Variable]>,
    patterns: Arc<[Fact]>,
}

impl Limit {
    /// The largest count a limit can have.
    pub const MAX_COUNT: u32 = i32::MAX as u32;

    /// States that at most `count` facts match `patterns` for each value of the variables in `key`.
    ///
    /// The key is a set: its order and any repeats are not kept.
    #[must_use]
    pub fn new(
        count: u32,
        key: impl IntoIterator<Item = Variable>,
        patterns: impl IntoIterator<Item = Fact>,
    ) -> Self {
        let patterns: Arc<[Fact]> = patterns.into_iter().collect();
        let mut key: Vec<Variable> = key.into_iter().collect();
        // By first use in the first pattern, which every key variable of a valid limit is in. The
        // name orders the others, so that equality does not depend on the order they were given in.
        key.sort_by_cached_key(|variable| {
            let first_use = patterns.first().and_then(|pattern| {
                pattern
                    .args()
                    .iter()
                    .position(|term| matches!(term, Term::Variable(v) if v == variable))
            });
            (
                first_use.unwrap_or(usize::MAX),
                variable.name().to_string(),
                variable.generation(),
            )
        });
        key.dedup();
        Self {
            count,
            key: key.into(),
            patterns,
        }
    }

    /// How many facts can hold together.
    #[must_use]
    pub fn count(&self) -> u32 {
        self.count
    }

    /// The variables whose values are counted apart, each once, in the order the first pattern uses
    /// them.
    #[must_use]
    pub fn key(&self) -> &[Variable] {
        &self.key
    }

    /// The facts that count.
    #[must_use]
    pub fn patterns(&self) -> &[Fact] {
        &self.patterns
    }

    fn allows(&self, facts: usize) -> bool {
        u32::try_from(facts).is_ok_and(|facts| facts <= self.count)
    }

    fn could_count(&self, fact: &Fact) -> bool {
        self.patterns
            .iter()
            .any(|pattern| same_shape(pattern, fact))
    }

    // The facts of `state` that break this limit, if any.
    fn broken_in(&self, state: &State) -> Option<Vec<GroundFact>> {
        let mut matches: Vec<(GroundFact, usize, Vec<Term>)> = Vec::new();
        for (index, pattern) in self.patterns.iter().enumerate() {
            for found in state.matches_unordered(pattern, &Substitution::EMPTY) {
                let key = self
                    .key
                    .iter()
                    .map(|variable| found.bindings.walk(&Term::Variable(variable.clone())))
                    .collect();
                matches.push((found.fact, index, key));
            }
        }
        if self.allows(matches.len()) {
            return None;
        }
        matches.sort_unstable_by(|a, b| compare_ground_facts(&a.0, &b.0).then(a.1.cmp(&b.1)));

        let mut groups: HashMap<Vec<Term>, Vec<GroundFact>> = HashMap::new();
        for (fact, _, key) in matches {
            let group = groups.entry(key).or_default();
            // One fact's matches come together, so only the last can be this fact again.
            if group.last() == Some(&fact) {
                continue;
            }
            group.push(fact);
            if !self.allows(group.len()) {
                return Some(std::mem::take(group));
            }
        }
        None
    }

    // The conditions that break this limit under `theta`, if any, with the bindings applied.
    fn broken_by<'a>(
        &self,
        conditions: impl Iterator<Item = &'a Fact>,
        theta: &Substitution,
    ) -> Option<Vec<Fact>> {
        let mut candidates: Vec<Fact> = conditions
            .filter(|condition| self.could_count(condition))
            .map(|condition| theta.apply_fact(condition))
            .collect();
        if self.allows(candidates.len()) {
            return None;
        }
        candidates.sort_by(compare_conditions);

        let mut groups: HashMap<Vec<Term>, Vec<Fact>> = HashMap::new();
        for condition in candidates {
            for pattern in self.patterns.iter() {
                let Some(key) = self.key_of_instance(pattern, &condition) else {
                    continue;
                };
                let group = groups.entry(key).or_default();
                if group
                    .iter()
                    .all(|other| certainly_differ(other, &condition))
                {
                    group.push(condition.clone());
                    if !self.allows(group.len()) {
                        return Some(std::mem::take(group));
                    }
                }
            }
        }
        None
    }

    // The terms of `condition` that face the key, when `condition` is an instance of `pattern`:
    // when every fact it can become matches the pattern.
    fn key_of_instance(&self, pattern: &Fact, condition: &Fact) -> Option<Vec<Term>> {
        if !same_shape(pattern, condition) {
            return None;
        }
        let mut faced: Vec<(&Variable, &Term)> = Vec::with_capacity(pattern.arity());
        for (wanted, term) in pattern.args().iter().zip(condition.args()) {
            match wanted {
                Term::Constant(_) if wanted == term => {}
                Term::Constant(_) => return None,
                Term::Variable(variable) => {
                    match faced.iter().find(|(earlier, _)| *earlier == variable) {
                        Some((_, earlier)) if *earlier != term => return None,
                        Some(_) => {}
                        None => faced.push((variable, term)),
                    }
                }
            }
        }
        self.key
            .iter()
            .map(|variable| {
                faced
                    .iter()
                    .find(|(faced, _)| *faced == variable)
                    .map(|(_, term)| (*term).clone())
            })
            .collect()
    }
}

/// The clause of the `Planter` language that states the limit, without its period. Like every display
/// form, it does not quote strings.
impl fmt::Display for Limit {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "limit {}", self.count)?;
        for (index, variable) in self.key.iter().enumerate() {
            write!(f, "{}{variable}", if index == 0 { " per " } else { ", " })?;
        }
        for (index, pattern) in self.patterns.iter().enumerate() {
            write!(f, "{}{pattern}", if index == 0 { " " } else { ", " })?;
        }
        Ok(())
    }
}

/// What a [`LimitBroken`](crate::PlanningFailureKind::LimitBroken) failure names: a limit the model
/// states, and the state that shows it to be false.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct LimitBreach {
    limit: Limit,
    facts: Vec<GroundFact>,
    step: Option<(usize, PlanStep)>,
}

impl LimitBreach {
    /// The limit. When a state breaks several, it is the first in the order they were stated.
    #[must_use]
    pub fn limit(&self) -> &Limit {
        &self.limit
    }

    /// Facts of the state that the limit says cannot hold together, one more than its count.
    #[must_use]
    pub fn facts(&self) -> &[GroundFact] {
        &self.facts
    }

    /// The index in the plan of the first step after which the limit is broken, counted from 0.
    /// `None` when the start facts break it.
    #[must_use]
    pub fn step_index(&self) -> Option<usize> {
        self.step.as_ref().map(|(index, _)| *index)
    }

    /// The step at [`Self::step_index`].
    #[must_use]
    pub fn step(&self) -> Option<&PlanStep> {
        self.step.as_ref().map(|(_, step)| step)
    }
}

impl fmt::Display for LimitBreach {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "'{}' is broken by ", self.limit)?;
        for (index, fact) in self.facts.iter().enumerate() {
            write!(f, "{}{fact}", if index == 0 { "" } else { ", " })?;
        }
        match &self.step {
            Some((index, step)) => write!(f, " after step {}, {step}", index + 1),
            None => write!(f, " in the start facts"),
        }
    }
}

// The first of `limits` that the start facts break.
pub(crate) fn start_breach(limits: &[Limit], state: &State) -> Option<LimitBreach> {
    limits.iter().find_map(|limit| {
        Some(LimitBreach {
            facts: limit.broken_in(state)?,
            limit: limit.clone(),
            step: None,
        })
    })
}

// The first state after `initial` that breaks one of `limits` when `steps` are applied in order.
// `initial` breaks none.
pub(crate) fn plan_breach(
    limits: &[Limit],
    initial: &State,
    steps: &[PlanStep],
) -> Option<LimitBreach> {
    if limits.is_empty() {
        return None;
    }
    let mut state = initial.clone();
    for (index, step) in steps.iter().enumerate() {
        state = state.apply(
            step.delete_list().iter().cloned(),
            step.add_list().iter().cloned(),
        );
        for limit in limits {
            // The state before kept the limit, so only an added fact can break it.
            let touched = step.add_list().iter().any(|fact| {
                limit.patterns.iter().any(|pattern| {
                    pattern.functor() == fact.functor() && pattern.arity() == fact.arity()
                })
            });
            if !touched {
                continue;
            }
            if let Some(facts) = limit.broken_in(&state) {
                return Some(LimitBreach {
                    limit: limit.clone(),
                    facts,
                    step: Some((index, step.clone())),
                });
            }
        }
    }
    None
}

// The first of `limits` that `conditions` break when they must all hold in one state, and the
// conditions that show it, with the bindings of `theta` applied. It can miss a breach, and never
// reports one that some binding would avoid.
#[allow(clippy::needless_pass_by_value)] // an iterator over borrowed facts is as cheap to pass as a
// reference to it, and callers need not name one.
pub(crate) fn conditions_breach<'l, 'c>(
    limits: &'l [Limit],
    conditions: impl Iterator<Item = &'c Fact> + Clone,
    theta: &Substitution,
) -> Option<(&'l Limit, Vec<Fact>)> {
    limits
        .iter()
        .find_map(|limit| Some((limit, limit.broken_by(conditions.clone(), theta)?)))
}

fn same_shape(a: &Fact, b: &Fact) -> bool {
    a.functor() == b.functor() && a.arity() == b.arity()
}

// Whether no binding can make the two conditions one fact. Two conditions that only a shared
// variable keeps apart are not noticed.
fn certainly_differ(a: &Fact, b: &Fact) -> bool {
    !same_shape(a, b)
        || a.args()
            .iter()
            .zip(b.args())
            .any(|(x, y)| matches!((x, y), (Term::Constant(x), Term::Constant(y)) if x != y))
}

#[cfg(test)]
mod tests {
    use super::*;
    use planter_unification::Constant;

    // `?name` is a variable and anything else a string.
    fn fact(functor: &str, args: &[&str]) -> Fact {
        Fact::new(
            functor,
            args.iter().map(|arg| match arg.strip_prefix('?') {
                Some(name) => Term::Variable(Variable::new(name).unwrap()),
                None => Term::Constant(Constant::str(arg).unwrap()),
            }),
        )
        .unwrap()
    }

    fn state(facts: &[(&str, &[&str])]) -> State {
        State::from_facts(
            facts
                .iter()
                .map(|(functor, args)| fact(functor, args).to_ground().unwrap()),
        )
    }

    fn limit(count: u32, key: &[&str], patterns: &[(&str, &[&str])]) -> Limit {
        Limit::new(
            count,
            key.iter().map(|name| Variable::new(name).unwrap()),
            patterns.iter().map(|(functor, args)| fact(functor, args)),
        )
    }

    fn one_place() -> Limit {
        limit(1, &[], &[("at", &["robot", "?place"])])
    }

    fn one_home() -> Limit {
        limit(
            1,
            &["item"],
            &[("in", &["?item", "?room"]), ("holding", &["?item"])],
        )
    }

    fn breaks(limit: &Limit, conditions: &[Fact]) -> bool {
        limit
            .broken_by(conditions.iter(), &Substitution::EMPTY)
            .is_some()
    }

    #[test]
    fn a_key_is_a_set() {
        let patterns: &[(&str, &[&str])] = &[("on", &["?a", "?b"])];
        let once = limit(1, &["a", "b"], patterns);
        assert_eq!(once, limit(1, &["b", "a", "b"], patterns));
        assert_eq!(once.to_string(), "limit 1 per ?a, ?b on(?a, ?b)");
        assert_ne!(once, limit(1, &["a"], patterns));
        assert_ne!(once, limit(2, &["a", "b"], patterns));
    }

    #[test]
    fn a_state_with_one_place_keeps_the_limit_and_one_with_two_breaks_it() {
        let limit = one_place();
        assert_eq!(limit.broken_in(&state(&[("at", &["robot", "hall"])])), None);
        let facts = limit
            .broken_in(&state(&[
                ("at", &["robot", "lab"]),
                ("at", &["cart", "hall"]),
                ("at", &["robot", "hall"]),
            ]))
            .unwrap();
        let shown: Vec<String> = facts.iter().map(ToString::to_string).collect();
        assert_eq!(shown, ["at(robot, hall)", "at(robot, lab)"]);
    }

    #[test]
    fn a_key_counts_each_value_apart_over_two_kinds_of_fact() {
        let limit = one_home();
        let apart = state(&[("in", &["badge", "office"]), ("holding", &["parcel"])]);
        assert_eq!(limit.broken_in(&apart), None);
        let twice = state(&[("in", &["badge", "office"]), ("holding", &["badge"])]);
        assert_eq!(limit.broken_in(&twice).unwrap().len(), 2);
    }

    #[test]
    fn a_repeated_variable_counts_only_facts_with_equal_arguments() {
        let limit = limit(1, &[], &[("linked", &["?x", "?x"])]);
        let one = state(&[("linked", &["a", "a"]), ("linked", &["a", "b"])]);
        assert_eq!(limit.broken_in(&one), None);
        let two = state(&[("linked", &["a", "a"]), ("linked", &["b", "b"])]);
        assert!(limit.broken_in(&two).is_some());
        // `linked(?p, ?q)` can become a fact that does not count.
        let open = [fact("linked", &["a", "a"]), fact("linked", &["b", "?q"])];
        assert!(!breaks(&limit, &open));
        assert!(breaks(
            &limit,
            &[fact("linked", &["a", "a"]), fact("linked", &["b", "b"])]
        ));
    }

    #[test]
    fn a_fact_that_matches_two_patterns_counts_once() {
        let limit = limit(1, &[], &[("at", &["robot", "?p"]), ("at", &["?u", "hall"])]);
        let both = [("at", &["robot", "hall"] as &[&str])];
        assert_eq!(limit.broken_in(&state(&both)), None);
        assert!(!breaks(&limit, &[fact("at", &["robot", "hall"])]));
    }

    #[test]
    fn conditions_that_could_be_one_fact_break_nothing() {
        let limit = one_place();
        assert!(!breaks(
            &limit,
            &[fact("at", &["robot", "?x"]), fact("at", &["robot", "?y"])]
        ));
        assert!(!breaks(
            &limit,
            &[fact("at", &["robot", "lab"]), fact("at", &["robot", "?y"])]
        ));
        assert!(breaks(
            &limit,
            &[
                fact("at", &["robot", "lab"]),
                fact("at", &["robot", "office"])
            ]
        ));
        // `?u` may be another unit.
        assert!(!breaks(
            &limit,
            &[fact("at", &["robot", "lab"]), fact("at", &["?u", "office"])]
        ));
    }

    #[test]
    fn unbound_keys_are_the_same_only_when_they_are_one_variable() {
        let limit = one_home();
        let same = [fact("in", &["?i", "lab"]), fact("holding", &["?i"])];
        let apart = [fact("in", &["?i", "lab"]), fact("holding", &["?j"])];
        assert!(breaks(&limit, &same));
        assert!(!breaks(&limit, &apart));

        let i = Term::Variable(Variable::new("i").unwrap());
        let badge = Fact::new("k", [Term::Constant(Constant::str("badge").unwrap())]).unwrap();
        let bound = planter_unification::unify_facts(
            &Fact::new("k", [i]).unwrap(),
            &badge,
            &Substitution::EMPTY,
        )
        .unwrap();
        let through_bindings = [fact("in", &["?i", "lab"]), fact("holding", &["badge"])];
        assert!(!breaks(&limit, &through_bindings));
        assert!(limit.broken_by(through_bindings.iter(), &bound).is_some());
    }

    #[test]
    fn a_count_of_two_is_broken_by_three() {
        let limit = limit(2, &[], &[("holding", &["?item", "?hand"])]);
        let three = ["a", "b", "c"].map(|item| fact("holding", &[item, "?h"]));
        assert!(!breaks(&limit, &three[..2]));
        assert!(breaks(&limit, &three));
    }
}

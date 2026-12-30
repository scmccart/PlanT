//! Interchangeable objects (design "Forward Progression", "Interchangeable objects"): objects that
//! differ in name only, so that a step on one of them stands for the same step on the others.

use std::collections::{HashMap, HashSet};
use std::ops::Range;

use super::index;
use super::setup::{Facts, Guard, Operator, Pattern};
use crate::numbers::Number;
use crate::planner::{PlanningFailureKind, compare_constants};

// Stands for the member itself in a fact that names it. No constant has either number.
const BLANK: u32 = u32::MAX;
// Stands for any other candidate, in a signature.
const OTHER: u32 = u32::MAX - 1;

/// The groups of interchangeable objects. A member is numbered across all groups.
pub(super) struct Alike {
    /// Each group's members, in the canonical order of constants.
    groups: Vec<Range<usize>>,
    /// The number of each member, by its constant.
    member_of: HashMap<u32, u32>,
    /// A number for each fact with a member blanked out everywhere it occurs.
    blanked: HashMap<(u32, Vec<u32>), u32>,
    /// For each fact that was [listed](Self::list), the members it names. With each comes the
    /// number of the fact with that member blanked out: two members' numbers are equal exactly
    /// when the blanked facts are.
    mentions: Vec<Vec<(u32, u32)>>,
}

impl Alike {
    pub(super) fn none() -> Self {
        Self {
            groups: Vec::new(),
            member_of: HashMap::new(),
            blanked: HashMap::new(),
            mentions: Vec::new(),
        }
    }

    /// Finds the groups. `priced` lists the constants that a cost function is given. `numeric` says
    /// whether anything compares or computes numbers.
    pub(super) fn detect(
        facts: &Facts,
        operators: &[Operator],
        goal: &[Pattern],
        priced: impl Iterator<Item = u32>,
        numeric: bool,
        guard: Guard,
    ) -> Result<Self, PlanningFailureKind> {
        let mut candidate = vec![false; facts.constants.len()];
        for fact in 0..facts.start_count {
            for &constant in facts.args_of(fact) {
                let number = Number::from_constant(&facts.constants[constant as usize]);
                candidate[constant as usize] = !(numeric && number.is_some());
            }
        }
        let in_goal = goal.iter().flat_map(|pattern| &pattern.args);
        let named = operators
            .iter()
            .flat_map(Operator::named)
            .chain(in_goal.filter_map(|arg| arg.constant()))
            .chain(priced);
        for constant in named {
            candidate[constant as usize] = false;
        }

        let mut alike = Self::none();
        for group in group(facts, &candidate, guard)? {
            let first = alike.member_of.len();
            for constant in group {
                alike
                    .member_of
                    .insert(constant, index(alike.member_of.len()));
            }
            alike.groups.push(first..alike.member_of.len());
        }
        Ok(alike)
    }

    /// The member among a step's values, when they hold exactly one distinct member.
    pub(super) fn member_of(&self, values: &[u32]) -> Option<u32> {
        let mut members = values.iter().filter_map(|c| self.member_of.get(c));
        let &member = members.next()?;
        members.all(|&other| other == member).then_some(member)
    }

    /// Takes in the next fact of the search. Facts are listed in the order of their numbers there.
    pub(super) fn list(&mut self, functor: u32, args: &[u32]) {
        let mut named: Vec<(u32, u32)> = Vec::new();
        for constant in args {
            let Some(&member) = self.member_of.get(constant) else {
                continue;
            };
            if named.iter().any(|&(known, _)| known == member) {
                continue;
            }
            let key = (functor, replace(args, *constant, BLANK));
            let next = index(self.blanked.len());
            named.push((member, *self.blanked.entry(key).or_insert(next)));
        }
        self.mentions.push(named);
    }

    /// Which members a step may name in this state: each group's first member in every situation.
    /// A member's situation is the set of changeable facts of the state that name it, with the
    /// member blanked out.
    pub(super) fn first_in_situation(&self, state: &[u32]) -> Vec<bool> {
        let mut situations: Vec<Vec<u32>> = vec![Vec::new(); self.member_of.len()];
        if !self.member_of.is_empty() {
            for &fact in state {
                for &(member, blanked) in &self.mentions[fact as usize] {
                    situations[member as usize].push(blanked);
                }
            }
        }
        for situation in &mut situations {
            situation.sort_unstable();
        }
        let mut first = vec![false; self.member_of.len()];
        for group in &self.groups {
            let mut seen: HashSet<&[u32]> = HashSet::new();
            for member in group.clone() {
                first[member] = seen.insert(&situations[member]);
            }
        }
        first
    }
}

fn replace(args: &[u32], from: u32, to: u32) -> Vec<u32> {
    args.iter()
        .map(|&constant| if constant == from { to } else { constant })
        .collect()
}

// Groups of two or more candidates that are alike, each in the canonical order of constants. Being
// alike carries over from pair to pair, so a candidate is compared with one member of a group.
fn group(
    facts: &Facts,
    candidate: &[bool],
    guard: Guard,
) -> Result<Vec<Vec<u32>>, PlanningFailureKind> {
    let mut named_in: Vec<Vec<usize>> = vec![Vec::new(); candidate.len()];
    for fact in 0..facts.start_count {
        for &constant in facts.args_of(fact) {
            let list = &mut named_in[constant as usize];
            if candidate[constant as usize] && list.last() != Some(&fact) {
                list.push(fact);
            }
        }
    }
    let mut candidates: Vec<usize> = (0..candidate.len()).filter(|&c| candidate[c]).collect();
    candidates
        .sort_unstable_by(|&a, &b| compare_constants(&facts.constants[a], &facts.constants[b]));

    let mut groups: Vec<Vec<u32>> = Vec::new();
    // Two alike candidates have equal signatures, so only the groups with a candidate's own
    // signature are worth comparing it with.
    let mut by_signature: HashMap<Vec<(u32, Vec<u32>)>, Vec<usize>> = HashMap::new();
    for constant in candidates {
        guard.check()?;
        let mut signature: Vec<(u32, Vec<u32>)> = named_in[constant]
            .iter()
            .map(|&fact| {
                let args = facts.args_of(fact).iter().map(|&other| match other {
                    other if other as usize == constant => BLANK,
                    other if candidate[other as usize] => OTHER,
                    other => other,
                });
                (facts.functor_of(fact), args.collect())
            })
            .collect();
        signature.sort_unstable();
        let similar = by_signature.entry(signature).or_default();
        let constant = index(constant);
        let known = similar
            .iter()
            .copied()
            .find(|&group| are_alike(facts, &named_in, groups[group][0], constant));
        if let Some(group) = known {
            groups[group].push(constant);
        } else {
            similar.push(groups.len());
            groups.push(vec![constant]);
        }
    }
    groups.retain(|group| group.len() > 1);
    Ok(groups)
}

// Whether swapping the two in every start fact gives the same set of facts. A swap undoes itself,
// so it is enough that every fact it changes becomes a start fact.
fn are_alike(facts: &Facts, named_in: &[Vec<usize>], a: u32, b: u32) -> bool {
    [a, b]
        .iter()
        .flat_map(|&constant| &named_in[constant as usize])
        .all(|&fact| {
            let swapped: Vec<u32> = facts
                .args_of(fact)
                .iter()
                .map(|&constant| match constant {
                    c if c == a => b,
                    c if c == b => a,
                    c => c,
                })
                .collect();
            facts.is_start_fact(facts.functor_of(fact), &swapped)
        })
}

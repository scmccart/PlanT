//! Standardize-apart renaming: mints process-wide-fresh variable generations so that two
//! instantiations of the same schema (or the same pattern) never share a variable.
//!
//! Skipping this step is a silent wrong-answer bug, not a loud error — two independent uses of
//! `?tree` collapse onto the same binding instead of being unifiable independently (see
//! `docs/reference/unification.md` § Standardizing Apart). [`Renaming`] is the machinery that
//! prevents it: each instance is transient working state for exactly one standardize-apart pass,
//! remembering the original→fresh mapping it has minted so far so that every occurrence of the
//! same original variable, seen through that one instance, renames to the same fresh variable.

use std::collections::HashMap;
use std::sync::atomic::{AtomicU64, Ordering};

use crate::fact::Fact;
use crate::term::{Symbol, Term, Variable};

/// Process-wide source of fresh generations. Starts at `1` — generation `0` is reserved for
/// publicly constructed variables ([`Variable::new`](crate::term::Variable::new)), so no minted
/// generation can ever collide with one a caller wrote by hand.
static NEXT_GENERATION: AtomicU64 = AtomicU64::new(1);

/// One standardize-apart renaming pass: mints a fresh, globally-unique generation for every
/// distinct variable it is asked to rename, remembering the mapping so repeated occurrences of
/// the same original variable — through this one instance — resolve to the same fresh variable.
///
/// The instance itself is transient working state, not a shared, reusable value: its methods
/// take `&mut self` because renaming is an inherently stateful, sequential process (the second
/// call to [`Renaming::rename`] for a given variable must see what the first call minted). Two
/// separate `Renaming` instances share no state — and therefore mint disjoint fresh variables —
/// even when asked to rename the exact same original variable, which is the property
/// standardize-apart depends on.
#[derive(Debug, Default)]
pub struct Renaming {
    minted: HashMap<Variable, Variable>,
}

impl Renaming {
    /// Starts a new, empty renaming pass.
    #[must_use]
    pub fn fresh() -> Self {
        Self {
            minted: HashMap::new(),
        }
    }

    /// Renames `variable`, returning the fresh variable this instance has associated with it.
    ///
    /// The first call for a given `variable` mints a brand-new generation from the process-wide
    /// counter and remembers it; every later call for that same `variable` (identified by its
    /// full `(name, generation)` identity — see below) returns the same fresh variable rather
    /// than minting again.
    ///
    /// Re-renaming an already-generated variable (one whose `generation` is already non-zero —
    /// itself the output of an earlier `Renaming`) **replaces** the generation rather than
    /// stacking a new suffix onto it: renaming `?tree#5` yields `?tree#<fresh>`, still named
    /// `tree`. Because the cache key is the full original `Variable` (name *and* generation),
    /// `?tree` and `?tree#5` are distinct keys and rename independently.
    ///
    /// # Panics
    ///
    /// Never in practice: `variable`'s name was already validated non-empty and non-whitespace
    /// by its own construction, so rebuilding it as a fresh `Symbol` cannot fail.
    pub fn rename(&mut self, variable: &Variable) -> Variable {
        if let Some(existing) = self.minted.get(variable) {
            return existing.clone();
        }
        let generation = NEXT_GENERATION.fetch_add(1, Ordering::Relaxed);
        let name = Symbol::new(variable.name())
            .expect("variable name was already validated by its own construction");
        let fresh = Variable::with_generation(name, generation);
        self.minted.insert(variable.clone(), fresh.clone());
        fresh
    }

    /// Applies this renaming to `term`: a variable is renamed (via [`Renaming::rename`], so
    /// repeats through this instance stay consistent); a constant passes through unchanged.
    pub fn apply_term(&mut self, term: &Term) -> Term {
        match term {
            Term::Constant(_) => term.clone(),
            Term::Variable(variable) => Term::Variable(self.rename(variable)),
        }
    }

    /// Applies this renaming to every argument of `fact`, leaving constant arguments untouched.
    ///
    /// Returns a cheap clone of `fact` (sharing the same `Arc`-backed argument buffer) when
    /// `fact` is already ground — there are no variables to rename — rather than rebuilding an
    /// equal-but-distinct fact.
    ///
    /// # Panics
    ///
    /// Never in practice: rebuilding reuses `fact`'s already-validated, non-empty functor, so the
    /// internal `Fact::new` call cannot fail.
    pub fn apply_fact(&mut self, fact: &Fact) -> Fact {
        if fact.is_ground() {
            return fact.clone();
        }

        let args: Vec<Term> = fact.args().iter().map(|arg| self.apply_term(arg)).collect();
        Fact::new(fact.functor(), args).expect("functor already validated by `fact`")
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::Substitution;
    use crate::term::Constant;
    use crate::unify::unify_facts;
    use std::collections::HashSet;
    use std::thread;

    fn var(name: &str) -> Variable {
        Variable::new(name).unwrap()
    }

    fn var_term(name: &str) -> Term {
        Term::Variable(var(name))
    }

    fn const_term(value: &str) -> Term {
        Term::Constant(Constant::str(value).unwrap())
    }

    // --- per-instance cache consistency ---

    #[test]
    fn rename_same_variable_twice_through_one_instance_returns_same_fresh_variable() {
        let mut renaming = Renaming::fresh();
        let tree = var("tree");

        let first = renaming.rename(&tree);
        let second = renaming.rename(&tree);

        assert_eq!(first, second);
        assert_ne!(first, tree);
        assert_eq!(first.name(), "tree");
        assert_ne!(first.generation(), 0);
    }

    #[test]
    fn apply_term_on_constant_passes_through_unchanged() {
        let mut renaming = Renaming::fresh();
        let oak3 = const_term("oak3");

        assert_eq!(renaming.apply_term(&oak3), oak3);
    }

    #[test]
    fn apply_term_and_rename_share_the_same_cache() {
        let mut renaming = Renaming::fresh();
        let tree = var("tree");

        let via_rename = renaming.rename(&tree);
        let via_apply_term = renaming.apply_term(&var_term("tree"));

        assert_eq!(Term::Variable(via_rename), via_apply_term);
    }

    #[test]
    fn apply_fact_maps_shared_variable_to_the_same_fresh_variable_across_facts() {
        let mut renaming = Renaming::fresh();
        let mature = Fact::new("mature", [var_term("tree")]).unwrap();
        let holds = Fact::new("holds", [var_term("who"), var_term("tree")]).unwrap();

        let renamed_mature = renaming.apply_fact(&mature);
        let renamed_holds = renaming.apply_fact(&holds);

        // ?tree's fresh copy in the first fact must be the exact same variable as in the second.
        assert_eq!(renamed_mature.args()[0], renamed_holds.args()[1]);
        assert_ne!(renamed_mature.args()[0], var_term("tree"));
        assert_ne!(renamed_holds.args()[0], var_term("who"));
    }

    #[test]
    fn apply_fact_on_constant_argument_leaves_it_unchanged() {
        let mut renaming = Renaming::fresh();
        let fact = Fact::new("at", [const_term("agent"), var_term("place")]).unwrap();

        let applied = renaming.apply_fact(&fact);

        assert_eq!(applied.args()[0], const_term("agent"));
        assert_ne!(applied.args()[1], var_term("place"));
    }

    #[test]
    fn apply_fact_on_ground_fact_returns_cheap_clone() {
        let fact = Fact::new("mature", [const_term("oak3")]).unwrap();

        let applied = Renaming::fresh().apply_fact(&fact);

        assert_eq!(fact.args().as_ptr(), applied.args().as_ptr());
    }

    // --- two instances share nothing ---

    #[test]
    fn two_instances_renaming_the_same_variable_produce_disjoint_fresh_variables() {
        let tree = var("tree");

        let a = Renaming::fresh().rename(&tree);
        let b = Renaming::fresh().rename(&tree);

        assert_ne!(a, b);
    }

    #[test]
    fn two_instances_renaming_the_same_pattern_share_no_variables() {
        let pattern = Fact::new("mature", [var_term("tree")]).unwrap();

        let copy_a = Renaming::fresh().apply_fact(&pattern);
        let copy_b = Renaming::fresh().apply_fact(&pattern);

        assert_ne!(copy_a, copy_b);
        assert_ne!(copy_a.args()[0], copy_b.args()[0]);
    }

    // --- standardize-apart failure mode: cross-talk between independently renamed copies ---

    #[test]
    fn renamed_copies_unify_independently_against_different_constants_from_shared_substitution() {
        // The silent-wrong-answer failure mode: without standardize-apart, both copies of
        // `mature(?tree)` share one variable, so binding it to `oak3` on one side would forbid
        // binding it to `birch7` on the other. With fresh, per-instance generations, both
        // unifications succeed independently from the SAME starting substitution, and neither
        // copy's fresh variable is touched by the other's binding.
        let pattern = Fact::new("mature", [var_term("tree")]).unwrap();
        let copy_a = Renaming::fresh().apply_fact(&pattern);
        let copy_b = Renaming::fresh().apply_fact(&pattern);

        let oak3 = Fact::new("mature", [const_term("oak3")]).unwrap();
        let birch7 = Fact::new("mature", [const_term("birch7")]).unwrap();

        let bound_on_a = unify_facts(&copy_a, &oak3, &Substitution::EMPTY).unwrap();
        let bound_on_both = unify_facts(&copy_b, &birch7, &bound_on_a).unwrap();

        assert_eq!(bound_on_both.walk(&copy_a.args()[0]), const_term("oak3"));
        assert_eq!(bound_on_both.walk(&copy_b.args()[0]), const_term("birch7"));
    }

    // --- re-renaming replaces the generation ---

    #[test]
    fn re_renaming_an_already_generated_variable_replaces_generation_rather_than_stacking() {
        let tree = var("tree");
        let first_generation = Renaming::fresh().rename(&tree);

        let re_renamed = Renaming::fresh().rename(&first_generation);

        assert_eq!(re_renamed.name(), "tree");
        assert_ne!(re_renamed.generation(), first_generation.generation());
        assert!(re_renamed.to_string().starts_with("?tree#"));
    }

    #[test]
    fn re_renaming_a_variable_with_a_large_generation_still_replaces_rather_than_stacks() {
        let already_generated = Variable::with_generation(Symbol::new("tree").unwrap(), u64::MAX);

        let renamed = Renaming::fresh().rename(&already_generated);

        assert_eq!(renamed.name(), "tree");
        assert_ne!(renamed.generation(), u64::MAX);
        assert!(renamed.to_string().starts_with("?tree#"));
    }

    #[test]
    fn renamed_copy_of_an_authored_variable_has_a_name_without_the_marker() {
        let authored = Variable::new("tree").unwrap();

        let renamed = Renaming::fresh().rename(&authored);

        assert_eq!(renamed.name(), "tree");
        assert!(!renamed.name().starts_with('?'));
    }

    // --- concurrency: pairwise-distinct generations across threads ---

    #[test]
    fn many_threads_renaming_many_variables_yield_pairwise_distinct_generations() {
        const THREAD_COUNT: usize = 8;
        const RENAMINGS_PER_THREAD: usize = 1000;

        let handles: Vec<_> = (0..THREAD_COUNT)
            .map(|thread_index| {
                thread::spawn(move || {
                    let mut generations = Vec::with_capacity(RENAMINGS_PER_THREAD);
                    for i in 0..RENAMINGS_PER_THREAD {
                        let mut renaming = Renaming::fresh();
                        let fresh = renaming
                            .rename(&Variable::new(&format!("v{thread_index}_{i}")).unwrap());
                        generations.push(fresh.generation());
                    }
                    generations
                })
            })
            .collect();

        let mut seen = HashSet::new();
        for handle in handles {
            for generation in handle.join().unwrap() {
                assert!(
                    seen.insert(generation),
                    "generation {generation} minted twice"
                );
            }
        }

        assert_eq!(seen.len(), THREAD_COUNT * RENAMINGS_PER_THREAD);
    }
}

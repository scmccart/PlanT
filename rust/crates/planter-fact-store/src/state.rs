//! Immutable, indexed fact-set states.

use std::collections::hash_map::DefaultHasher;
use std::collections::{HashMap, HashSet};
use std::hash::{Hash, Hasher};
use std::sync::Arc;

use planter_unification::{Fact, GroundFact, Substitution, Symbol, unify_facts};

use crate::ordering::CandidateOrdering;
use crate::query_match::QueryMatch;

/// The functor/arity pair used to index [`State`] buckets.
///
/// `pub(crate)`: an implementation detail of the store's indexing scheme, appearing in no
/// public signature.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub(crate) struct FunctorKey(Symbol, usize);

impl FunctorKey {
    /// Builds the index key for a fact of the given `functor` and `arity`.
    ///
    /// # Panics
    ///
    /// Never, in practice: `functor` always originates from an already-constructed
    /// [`Fact`]/[`GroundFact`], whose constructor already enforced the non-empty,
    /// non-whitespace rule [`Symbol::new`] re-checks here.
    fn new(functor: &str, arity: usize) -> Self {
        let symbol = Symbol::new(functor).unwrap_or_else(|_| {
            unreachable!("functor already validated by Fact/GroundFact construction")
        });
        Self(symbol, arity)
    }
}

/// An immutable set of ground facts under the closed-world assumption, indexed by
/// functor/arity. The store *is* the state: there is no separate mutable database object, only
/// values and the derivations ([`add`](State::add), [`remove`](State::remove),
/// [`apply`](State::apply)) that produce new ones sharing structure with their parent.
///
/// Backed by an `Arc`-wrapped hash map from [`FunctorKey`] to an `Arc`-wrapped hash-set bucket
/// of [`GroundFact`]s. A derivation touches only the buckets named by its deletes/adds; every
/// other bucket is shared by `Arc` reference with the parent, so a derived state's untouched
/// buckets remain `Arc::ptr_eq` to the parent's, and discarding a derived state is ordinary
/// deallocation. Redundant transitions — deleting an absent fact, adding a present one — are
/// silent no-ops (pure set semantics).
///
/// Structural equality: two states are equal iff their fact sets are equal. The default
/// candidate ordering is query configuration, not state, and is excluded from both equality and
/// the hash. `count` and the hash are cached at construction — facts are immutable, so neither
/// ever invalidates — and equality short-circuits on count, then hash, then bucket-key count,
/// before the per-bucket set comparison.
#[derive(Clone, Debug)]
pub struct State {
    buckets: Arc<HashMap<FunctorKey, Arc<HashSet<GroundFact>>>>,
    count: usize,
    hash: u64,
    default_ordering: Option<CandidateOrdering>,
}

impl State {
    /// The empty state: no facts, no default ordering.
    #[must_use]
    pub fn empty() -> Self {
        Self {
            buckets: Arc::new(HashMap::new()),
            count: 0,
            hash: 0,
            default_ordering: None,
        }
    }

    /// Builds a state from a fact enumeration; duplicate facts are deduplicated (set
    /// semantics). No default candidate ordering.
    #[must_use]
    pub fn from_facts(facts: impl IntoIterator<Item = GroundFact>) -> Self {
        Self::from_facts_with_ordering(facts, None)
    }

    /// Builds a state from a fact enumeration, as [`from_facts`](State::from_facts), with
    /// `default_ordering` as its default candidate ordering (see [`matches`](State::matches)).
    ///
    /// Builds each touched bucket as a uniquely-owned `HashSet`, wrapping every bucket in an
    /// `Arc` only once construction is complete, so one bucket of *n* facts is built in linear
    /// time rather than the *n* re-clones a fold over [`add`](State::add) would perform (nothing
    /// else can observe the map while it is being built, so no clone is needed along the way).
    #[must_use]
    pub fn from_facts_with_ordering(
        facts: impl IntoIterator<Item = GroundFact>,
        default_ordering: Option<CandidateOrdering>,
    ) -> Self {
        let mut buckets: HashMap<FunctorKey, HashSet<GroundFact>> = HashMap::new();
        let mut count = 0usize;
        let mut hash = 0u64;

        for fact in facts {
            let key = FunctorKey::new(fact.functor(), fact.arity());
            let fact_hash = hash_fact(&fact);
            let bucket = buckets.entry(key).or_default();
            if bucket.insert(fact) {
                count += 1;
                hash ^= fact_hash;
            }
        }

        let buckets = buckets
            .into_iter()
            .map(|(key, set)| (key, Arc::new(set)))
            .collect();

        Self {
            buckets: Arc::new(buckets),
            count,
            hash,
            default_ordering,
        }
    }

    /// Returns a derived state with `fact` present; a no-op (returns a cheap clone of `self`)
    /// if `fact` is already present.
    #[must_use]
    pub fn add(&self, fact: GroundFact) -> Self {
        let key = FunctorKey::new(fact.functor(), fact.arity());
        if self
            .buckets
            .get(&key)
            .is_some_and(|bucket| bucket.contains(&fact))
        {
            return self.clone();
        }

        let hash = self.hash ^ hash_fact(&fact);
        let mut buckets = (*self.buckets).clone();
        let bucket = buckets
            .entry(key)
            .or_insert_with(|| Arc::new(HashSet::new()));
        Arc::make_mut(bucket).insert(fact);

        Self {
            buckets: Arc::new(buckets),
            count: self.count + 1,
            hash,
            default_ordering: self.default_ordering.clone(),
        }
    }

    /// Returns a derived state with `fact` absent; a no-op (returns a cheap clone of `self`) if
    /// `fact` is already absent.
    #[must_use]
    pub fn remove(&self, fact: &GroundFact) -> Self {
        let key = FunctorKey::new(fact.functor(), fact.arity());
        let Some(bucket) = self.buckets.get(&key) else {
            return self.clone();
        };
        if !bucket.contains(fact) {
            return self.clone();
        }

        let mut buckets = (*self.buckets).clone();
        if let Some(bucket) = buckets.get_mut(&key) {
            let set = Arc::make_mut(bucket);
            set.remove(fact);
            if set.is_empty() {
                buckets.remove(&key);
            }
        }

        Self {
            buckets: Arc::new(buckets),
            count: self.count - 1,
            hash: self.hash ^ hash_fact(fact),
            default_ordering: self.default_ordering.clone(),
        }
    }

    /// Returns `(self − deletes) ∪ adds`, deletes applied before adds — a fact present in both
    /// lists ends up present in the result.
    ///
    /// The outer bucket map is cloned lazily, on the first effect that actually changes
    /// something: membership is always checked against the (possibly still shared) current
    /// bucket *before* any [`Arc::make_mut`], so an effect that changes nothing — deleting an
    /// absent fact, adding a present one — never clones a bucket for nothing, exactly as
    /// [`add`](State::add)/[`remove`](State::remove) already guarantee for a single effect. Once
    /// the outer map has been cloned, later effects reuse it; the first touch to a given bucket
    /// still shared with `self` clones that bucket, but every further delete or add against the
    /// same bucket within this call finds it already uniquely owned and mutates in place. A call
    /// whose every effect is a no-op returns a state sharing `self`'s outer `Arc` (and every
    /// bucket) unchanged; `self` itself is never mutated.
    #[must_use]
    pub fn apply(
        &self,
        deletes: impl IntoIterator<Item = GroundFact>,
        adds: impl IntoIterator<Item = GroundFact>,
    ) -> Self {
        let mut buckets: Option<HashMap<FunctorKey, Arc<HashSet<GroundFact>>>> = None;
        let mut count = self.count;
        let mut hash = self.hash;

        let current = |buckets: &Option<HashMap<FunctorKey, Arc<HashSet<GroundFact>>>>,
                       key: &FunctorKey| {
            buckets.as_ref().unwrap_or(&self.buckets).get(key).cloned()
        };

        for fact in deletes {
            let key = FunctorKey::new(fact.functor(), fact.arity());
            // The membership check is its own statement so the `Arc` `current` hands back is
            // dropped once the condition is evaluated, before `Arc::make_mut` runs below —
            // otherwise that temporary would hold the strong count at 2 and force `make_mut` to
            // clone the bucket on every delete, not just the first touch (see the regression
            // this comment guards against: an earlier draft bound it with `let`, so it lived to
            // the end of the loop body instead).
            if !current(&buckets, &key).is_some_and(|bucket| bucket.contains(&fact)) {
                continue;
            }
            let map = buckets.get_or_insert_with(|| (*self.buckets).clone());
            let Some(slot) = map.get_mut(&key) else {
                // Unreachable: `current` just confirmed this key present in whichever map
                // (`map` or `self.buckets`) it read from, and `map` is that same map from here
                // on. Handled as a no-op rather than `expect`, so this function never panics.
                continue;
            };
            let set = Arc::make_mut(slot);
            set.remove(&fact);
            if set.is_empty() {
                map.remove(&key);
            }
            count -= 1;
            hash ^= hash_fact(&fact);
        }

        for fact in adds {
            let key = FunctorKey::new(fact.functor(), fact.arity());
            if current(&buckets, &key).is_some_and(|bucket| bucket.contains(&fact)) {
                continue;
            }
            let fact_hash = hash_fact(&fact);
            let map = buckets.get_or_insert_with(|| (*self.buckets).clone());
            let slot = map.entry(key).or_insert_with(|| Arc::new(HashSet::new()));
            Arc::make_mut(slot).insert(fact);
            count += 1;
            hash ^= fact_hash;
        }

        match buckets {
            Some(buckets) => Self {
                buckets: Arc::new(buckets),
                count,
                hash,
                default_ordering: self.default_ordering.clone(),
            },
            None => self.clone(),
        }
    }

    /// Whether `fact` is present in this state.
    #[must_use]
    pub fn contains(&self, fact: &GroundFact) -> bool {
        let key = FunctorKey::new(fact.functor(), fact.arity());
        self.buckets
            .get(&key)
            .is_some_and(|bucket| bucket.contains(fact))
    }

    /// The total fact count across all buckets, cached at construction.
    #[must_use]
    pub fn len(&self) -> usize {
        self.count
    }

    /// Whether this state has no facts.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.count == 0
    }

    /// The default candidate ordering this state was given, or `None` if it was given none.
    ///
    /// It is the ordering [`matches`](State::matches) falls back to when a query supplies none.
    /// A state derived from this one by [`add`](State::add), [`remove`](State::remove), or
    /// [`apply`](State::apply) reports the same ordering. The planner reads it so that it can
    /// break the ordering's ties itself: `matches` leaves facts the ordering ranks equal in an
    /// unspecified relative order.
    #[must_use]
    pub fn default_ordering(&self) -> Option<&CandidateOrdering> {
        self.default_ordering.as_ref()
    }

    /// Every fact in this state, in unspecified order: it can differ between two states that hold
    /// the same facts, and between runs. A host that needs a repeatable order sorts the facts
    /// with an ordering that ranks no two facts equal.
    pub fn facts(&self) -> impl Iterator<Item = &GroundFact> + '_ {
        self.buckets.values().flat_map(|bucket| bucket.iter())
    }

    /// Answers `pattern` against this state under `substitution`, lazily yielding a
    /// [`QueryMatch`] per matching fact with the substitution extended to carry the bindings
    /// that made it match. The input substitution is never mutated; each yielded
    /// [`QueryMatch::bindings`] extends it independently.
    ///
    /// `pattern` is applied under `substitution` first (a condition like `near(agent, ?tree)`
    /// may already be partially or fully ground under accumulated bindings). If the applied
    /// pattern is ground, the closed-world answer is a membership check — one `QueryMatch` with
    /// the substitution unchanged if present, none if absent — with no unification, no bucket
    /// touched, and no ordering consulted. Otherwise only the pattern's own `(functor, arity)`
    /// bucket is enumerated (a missing bucket is zero candidates and zero work); `ordering`, if
    /// given, wins over this state's default ordering, and the effective ordering (if any) sorts
    /// that bucket before unification runs candidate by candidate.
    ///
    /// The order of the matches is unspecified wherever the effective ordering does not decide
    /// it: between facts the ordering ranks equal, and between all facts when there is no
    /// ordering. It can differ between two states that hold the same facts, and between runs. A
    /// host that needs a repeatable order supplies an ordering that ranks no two facts equal. The
    /// planner does not rely on this order: it sorts a condition's matches itself.
    pub fn matches<'a>(
        &'a self,
        pattern: &Fact,
        substitution: &Substitution,
        ordering: Option<&CandidateOrdering>,
    ) -> impl Iterator<Item = QueryMatch> + 'a {
        self.matches_in(
            pattern,
            substitution,
            ordering.or(self.default_ordering.as_ref()),
        )
    }

    /// [`matches`](Self::matches) with no ordering applied at all, not even this state's default:
    /// the matches come in the bucket's own unspecified order.
    ///
    /// For the planner, which sorts a condition's matches itself by the host's ordering and then
    /// the canonical order, so a sort here would be done twice. Not part of the supported API.
    #[doc(hidden)]
    pub fn matches_unordered<'a>(
        &'a self,
        pattern: &Fact,
        substitution: &Substitution,
    ) -> impl Iterator<Item = QueryMatch> + 'a {
        self.matches_in(pattern, substitution, None)
    }

    fn matches_in<'a>(
        &'a self,
        pattern: &Fact,
        substitution: &Substitution,
        effective_ordering: Option<&CandidateOrdering>,
    ) -> Box<dyn Iterator<Item = QueryMatch> + 'a> {
        let applied = substitution.apply_fact(pattern);

        if let Some(ground) = applied.to_ground() {
            let found = self.contains(&ground);
            let bindings = substitution.clone();
            let single = found.then_some(QueryMatch {
                fact: ground,
                bindings,
            });
            return Box::new(single.into_iter());
        }

        let key = FunctorKey::new(applied.functor(), applied.arity());
        let Some(bucket) = self.buckets.get(&key) else {
            return Box::new(std::iter::empty());
        };

        let substitution = substitution.clone();

        match effective_ordering {
            Some(ord) => {
                let mut sorted: Vec<&GroundFact> = bucket.iter().collect();
                sorted.sort_by(|a, b| ord.compare(a, b));
                Box::new(sorted.into_iter().filter_map(move |candidate| {
                    let candidate_fact = Fact::from(candidate.clone());
                    unify_facts(&applied, &candidate_fact, &substitution).map(|bindings| {
                        QueryMatch {
                            fact: candidate.clone(),
                            bindings,
                        }
                    })
                }))
            }
            None => Box::new(bucket.iter().filter_map(move |candidate| {
                let candidate_fact = Fact::from(candidate.clone());
                unify_facts(&applied, &candidate_fact, &substitution).map(|bindings| QueryMatch {
                    fact: candidate.clone(),
                    bindings,
                })
            })),
        }
    }
}

impl PartialEq for State {
    fn eq(&self, other: &Self) -> bool {
        if Arc::ptr_eq(&self.buckets, &other.buckets) {
            return true;
        }
        if self.count != other.count
            || self.hash != other.hash
            || self.buckets.len() != other.buckets.len()
        {
            return false;
        }
        self.buckets.iter().all(|(key, bucket)| {
            other
                .buckets
                .get(key)
                .is_some_and(|other_bucket| bucket == other_bucket)
        })
    }
}

impl Eq for State {}

impl Hash for State {
    fn hash<H: Hasher>(&self, state: &mut H) {
        state.write_u64(self.hash);
    }
}

// Order-independent: bucket and hash-map enumeration order are unspecified, so per-fact hashes
// are combined with XOR rather than a sequential hasher, which would be sensitive to
// enumeration order. `add`/`remove` maintain the running XOR incrementally (XOR is its own
// inverse), which is equivalent to recomputing it from the full fact set at every construction.
fn hash_fact(fact: &GroundFact) -> u64 {
    let mut hasher = DefaultHasher::new();
    fact.hash(&mut hasher);
    hasher.finish()
}

#[cfg(test)]
mod tests {
    use std::cmp::Ordering as CmpOrdering;
    use std::sync::Arc;

    use planter_unification::{Constant, Fact, Substitution, Term, Variable};

    use super::*;

    fn gfact(functor: &str, args: &[&str]) -> GroundFact {
        GroundFact::new(functor, args.iter().map(|a| Constant::str(a).unwrap())).unwrap()
    }

    fn pattern(functor: &str, args: Vec<Term>) -> Fact {
        Fact::new(functor, args).unwrap()
    }

    fn var(name: &str) -> Term {
        Term::Variable(Variable::new(name).unwrap())
    }

    fn constant(value: &str) -> Term {
        Term::Constant(Constant::str(value).unwrap())
    }

    // --- transition arithmetic ---

    #[test]
    fn empty_state_has_no_facts() {
        let state = State::empty();
        assert_eq!(state.len(), 0);
        assert!(state.is_empty());
        assert_eq!(state.facts().count(), 0);
    }

    #[test]
    fn add_increases_count_and_membership() {
        let state = State::empty().add(gfact("at", &["agent", "camp"]));
        assert_eq!(state.len(), 1);
        assert!(state.contains(&gfact("at", &["agent", "camp"])));
    }

    #[test]
    fn from_facts_deduplicates() {
        let state = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("at", &["agent", "camp"]),
        ]);
        assert_eq!(state.len(), 1);
    }

    #[test]
    fn from_facts_deduplicates_count_and_hash_against_the_single_fact_build() {
        // Pins the bulk-construction path (Task 10): a duplicate in the input must not be
        // XORed into the running hash a second time.
        let single = State::from_facts([gfact("at", &["agent", "camp"])]);
        let duplicated = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("at", &["agent", "camp"]),
        ]);
        assert_eq!(single.count, duplicated.count);
        assert_eq!(single.hash, duplicated.hash);
        assert_eq!(single, duplicated);
    }

    #[test]
    fn remove_decreases_count_and_membership() {
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let removed = state.remove(&gfact("at", &["agent", "camp"]));
        assert_eq!(removed.len(), 0);
        assert!(!removed.contains(&gfact("at", &["agent", "camp"])));
    }

    #[test]
    fn apply_deletes_before_adds_keeps_fact_present_in_both_lists() {
        let state = State::from_facts([gfact("axeAvailable", &[])]);
        let result = state.apply([gfact("axeAvailable", &[])], [gfact("axeAvailable", &[])]);
        assert_eq!(result.len(), 1);
        assert!(result.contains(&gfact("axeAvailable", &[])));
    }

    #[test]
    fn apply_deleting_and_re_adding_the_same_fact_restores_the_original_hash() {
        // The fact is deleted then re-added: its hash is XORed in, out, and back in, leaving
        // the running hash exactly where it started — this is the XOR-twice-cancels case the
        // per-effect `Arc::make_mut` loop must not shortcut.
        let state = State::from_facts([gfact("axeAvailable", &[])]);
        let result = state.apply([gfact("axeAvailable", &[])], [gfact("axeAvailable", &[])]);
        assert_eq!(result, state);
        assert_eq!(result.hash, state.hash);
    }

    #[test]
    fn apply_deletes_then_adds_arithmetic() {
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let result = state.apply(
            [gfact("at", &["agent", "camp"])],
            [gfact("at", &["agent", "shed"])],
        );
        assert_eq!(result.len(), 1);
        assert!(!result.contains(&gfact("at", &["agent", "camp"])));
        assert!(result.contains(&gfact("at", &["agent", "shed"])));
    }

    #[test]
    fn apply_emptying_a_bucket_removes_its_key() {
        let state = State::from_facts([gfact("axeAvailable", &[])]);
        let result = state.apply([gfact("axeAvailable", &[])], []);
        let key = FunctorKey::new("axeAvailable", 0);
        assert!(!result.buckets.contains_key(&key));
        assert_eq!(result.len(), 0);
    }

    #[test]
    fn apply_with_absent_delete_and_present_add_is_a_full_noop() {
        // Both effects hit the "no-op" guard: the delete of an absent fact must not touch the
        // hash, and the add of a fact already present must not touch it either.
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let result = state.apply(
            [gfact("at", &["agent", "shed"])],
            [gfact("at", &["agent", "camp"])],
        );
        assert_eq!(result, state);
        assert_eq!(result.hash, state.hash);
        assert_eq!(result.len(), state.len());
    }

    #[test]
    fn apply_whose_every_effect_is_a_noop_shares_the_outer_map_with_the_source() {
        // Neither effect changes anything, so the outer bucket map must never be cloned: the
        // lazy-clone guard should leave it `None` for the whole call.
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let result = state.apply(
            [gfact("at", &["agent", "shed"])],
            [gfact("at", &["agent", "camp"])],
        );
        assert!(Arc::ptr_eq(&state.buckets, &result.buckets));
    }

    #[test]
    fn apply_adding_an_already_present_fact_does_not_clone_that_bucket() {
        // `make_mut` must not run before membership is checked: re-asserting a fact that is
        // already true must leave its bucket exactly as shared as it was before the call.
        let state = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("holds", &["agent", "axe1"]),
        ]);
        let at_key = FunctorKey::new("at", 2);

        let result = state.apply([], [gfact("at", &["agent", "camp"])]);

        assert!(Arc::ptr_eq(
            state.buckets.get(&at_key).unwrap(),
            result.buckets.get(&at_key).unwrap()
        ));
    }

    #[test]
    fn apply_leaves_the_source_state_unchanged_and_only_clones_the_touched_bucket() {
        let state = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("holds", &["agent", "axe1"]),
        ]);
        let at_key = FunctorKey::new("at", 2);
        let holds_key = FunctorKey::new("holds", 2);

        let result = state.apply(
            [gfact("at", &["agent", "camp"])],
            [gfact("at", &["agent", "shed"])],
        );

        // The source is untouched by the derivation.
        assert_eq!(state.len(), 2);
        assert!(state.contains(&gfact("at", &["agent", "camp"])));

        // The touched bucket was cloned rather than mutated in place...
        assert!(!Arc::ptr_eq(
            state.buckets.get(&at_key).unwrap(),
            result.buckets.get(&at_key).unwrap()
        ));
        // ...but the untouched bucket is still shared by `Arc` reference.
        assert!(Arc::ptr_eq(
            state.buckets.get(&holds_key).unwrap(),
            result.buckets.get(&holds_key).unwrap()
        ));
    }

    #[test]
    fn apply_carries_the_default_ordering_through() {
        let descending = CandidateOrdering::new(|a: &GroundFact, b: &GroundFact| {
            b.to_string().cmp(&a.to_string())
        });
        let state = State::from_facts_with_ordering(
            [
                gfact("holds", &["agent", "axe1"]),
                gfact("holds", &["agent", "saw1"]),
            ],
            Some(descending),
        );
        let result = state.apply([], [gfact("holds", &["agent", "hatchet1"])]);

        let pat = pattern("holds", vec![var("who"), var("what")]);
        let results: Vec<_> = result
            .matches(&pat, &Substitution::EMPTY, None)
            .map(|m| m.fact)
            .collect();
        assert_eq!(
            results,
            vec![
                gfact("holds", &["agent", "saw1"]),
                gfact("holds", &["agent", "hatchet1"]),
                gfact("holds", &["agent", "axe1"]),
            ]
        );
    }

    // --- no-op short-circuits ---

    #[test]
    fn add_existing_fact_is_noop_and_shares_buckets() {
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let added = state.add(gfact("at", &["agent", "camp"]));
        assert_eq!(state, added);
        assert!(Arc::ptr_eq(&state.buckets, &added.buckets));
    }

    #[test]
    fn remove_absent_fact_is_noop_and_shares_buckets() {
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let removed = state.remove(&gfact("at", &["agent", "shed"]));
        assert_eq!(state, removed);
        assert!(Arc::ptr_eq(&state.buckets, &removed.buckets));
    }

    #[test]
    fn remove_from_missing_bucket_is_noop() {
        let state = State::empty();
        let removed = state.remove(&gfact("nonexistent", &[]));
        assert_eq!(state, removed);
    }

    // --- structural sharing ---

    #[test]
    fn add_shares_untouched_buckets_with_parent() {
        let state = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("holds", &["agent", "axe1"]),
        ]);
        let derived = state.add(gfact("at", &["agent", "shed"]));

        let key = FunctorKey::new("holds", 2);
        let parent_bucket = state.buckets.get(&key).unwrap();
        let derived_bucket = derived.buckets.get(&key).unwrap();
        assert!(Arc::ptr_eq(parent_bucket, derived_bucket));

        // parent stays fully valid and unchanged
        assert_eq!(state.len(), 2);
        assert!(state.contains(&gfact("at", &["agent", "camp"])));
    }

    #[test]
    fn remove_shares_untouched_buckets_with_parent() {
        let state = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("holds", &["agent", "axe1"]),
        ]);
        let derived = state.remove(&gfact("at", &["agent", "camp"]));

        let key = FunctorKey::new("holds", 2);
        let parent_bucket = state.buckets.get(&key).unwrap();
        let derived_bucket = derived.buckets.get(&key).unwrap();
        assert!(Arc::ptr_eq(parent_bucket, derived_bucket));
    }

    #[test]
    fn apply_shares_untouched_buckets_across_the_whole_call() {
        let state = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("holds", &["agent", "axe1"]),
            gfact("mature", &["oak3"]),
        ]);
        let derived = state.apply(
            [gfact("at", &["agent", "camp"])],
            [gfact("at", &["agent", "shed"])],
        );

        let holds_key = FunctorKey::new("holds", 2);
        let mature_key = FunctorKey::new("mature", 1);
        assert!(Arc::ptr_eq(
            state.buckets.get(&holds_key).unwrap(),
            derived.buckets.get(&holds_key).unwrap()
        ));
        assert!(Arc::ptr_eq(
            state.buckets.get(&mature_key).unwrap(),
            derived.buckets.get(&mature_key).unwrap()
        ));
    }

    #[test]
    fn empty_buckets_are_removed_so_bucket_keys_stay_canonical() {
        let state = State::from_facts([gfact("axeAvailable", &[])]);
        let removed = state.remove(&gfact("axeAvailable", &[]));
        let key = FunctorKey::new("axeAvailable", 0);
        assert!(!removed.buckets.contains_key(&key));
    }

    // --- matches: ground fast path ---

    #[test]
    fn matches_ground_pattern_present_yields_one_match_with_unchanged_substitution() {
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let pat = pattern("at", vec![constant("agent"), constant("camp")]);
        let results: Vec<_> = state.matches(&pat, &Substitution::EMPTY, None).collect();
        assert_eq!(results.len(), 1);
        assert_eq!(results[0].fact, gfact("at", &["agent", "camp"]));
        assert_eq!(results[0].bindings, Substitution::EMPTY);
    }

    #[test]
    fn matches_ground_pattern_absent_yields_nothing() {
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let pat = pattern("at", vec![constant("agent"), constant("shed")]);
        let results: Vec<_> = state.matches(&pat, &Substitution::EMPTY, None).collect();
        assert_eq!(results, []);
    }

    #[test]
    fn matches_ground_pattern_does_not_touch_bucket() {
        // A bucket with only a non-matching fact still returns no matches via the fast path,
        // proving the probe is membership-only (no unification against the present fact).
        let state = State::from_facts([gfact("at", &["agent", "shed"])]);
        let pat = pattern("at", vec![constant("agent"), constant("camp")]);
        assert_eq!(state.matches(&pat, &Substitution::EMPTY, None).count(), 0);
    }

    #[test]
    fn matches_applies_substitution_before_checking_groundness() {
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let pat = pattern("at", vec![var("who"), constant("camp")]);
        // Build a substitution binding `?who` via unification rather than the crate-private
        // `Substitution::bind`, exactly as a real caller (the planner) would accumulate one.
        let who_bound_to_agent = pattern("who", vec![var("who")]);
        let who_ground = pattern("who", vec![constant("agent")]);
        let theta = unify_facts(&who_bound_to_agent, &who_ground, &Substitution::EMPTY).unwrap();

        let results: Vec<_> = state.matches(&pat, &theta, None).collect();
        assert_eq!(results.len(), 1);
        assert_eq!(results[0].bindings, theta);
    }

    // --- matches: non-ground / bucket enumeration ---

    #[test]
    fn matches_missing_bucket_yields_nothing() {
        let state = State::empty();
        let pat = pattern("at", vec![var("who"), var("where")]);
        assert_eq!(state.matches(&pat, &Substitution::EMPTY, None).count(), 0);
    }

    #[test]
    fn matches_non_ground_pattern_binds_variables_per_candidate() {
        let state = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("at", &["axe1", "shed"]),
        ]);
        let pat = pattern("at", vec![constant("agent"), var("where")]);
        let results: Vec<_> = state.matches(&pat, &Substitution::EMPTY, None).collect();
        assert_eq!(results.len(), 1);
        assert_eq!(results[0].fact, gfact("at", &["agent", "camp"]));
    }

    #[test]
    fn matches_only_enumerates_the_matching_functor_arity_bucket() {
        let state = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("holds", &["agent", "axe1"]),
        ]);
        let pat = pattern("holds", vec![var("who"), var("what")]);
        let results: Vec<_> = state.matches(&pat, &Substitution::EMPTY, None).collect();
        assert_eq!(results.len(), 1);
        assert_eq!(results[0].fact, gfact("holds", &["agent", "axe1"]));
    }

    // --- ordering: yield order, never equality ---

    #[test]
    fn ordering_argument_controls_yield_order() {
        let state = State::from_facts([
            gfact("holds", &["agent", "axe1"]),
            gfact("holds", &["agent", "saw1"]),
        ]);
        let pat = pattern("holds", vec![var("who"), var("what")]);

        let ascending = CandidateOrdering::new(|a: &GroundFact, b: &GroundFact| {
            a.to_string().cmp(&b.to_string())
        });
        let ascending_results: Vec<_> = state
            .matches(&pat, &Substitution::EMPTY, Some(&ascending))
            .map(|m| m.fact)
            .collect();
        assert_eq!(
            ascending_results,
            vec![
                gfact("holds", &["agent", "axe1"]),
                gfact("holds", &["agent", "saw1"])
            ]
        );

        let descending = CandidateOrdering::new(|a: &GroundFact, b: &GroundFact| {
            b.to_string().cmp(&a.to_string())
        });
        let descending_results: Vec<_> = state
            .matches(&pat, &Substitution::EMPTY, Some(&descending))
            .map(|m| m.fact)
            .collect();
        assert_eq!(
            descending_results,
            vec![
                gfact("holds", &["agent", "saw1"]),
                gfact("holds", &["agent", "axe1"])
            ]
        );
    }

    #[test]
    fn per_call_ordering_wins_over_default_ordering() {
        let ascending = CandidateOrdering::new(|a: &GroundFact, b: &GroundFact| {
            a.to_string().cmp(&b.to_string())
        });
        let descending = CandidateOrdering::new(|a: &GroundFact, b: &GroundFact| {
            b.to_string().cmp(&a.to_string())
        });

        let state = State::from_facts_with_ordering(
            [
                gfact("holds", &["agent", "axe1"]),
                gfact("holds", &["agent", "saw1"]),
            ],
            Some(ascending),
        );
        let pat = pattern("holds", vec![var("who"), var("what")]);

        let results: Vec<_> = state
            .matches(&pat, &Substitution::EMPTY, Some(&descending))
            .map(|m| m.fact)
            .collect();
        assert_eq!(
            results,
            vec![
                gfact("holds", &["agent", "saw1"]),
                gfact("holds", &["agent", "axe1"])
            ]
        );
    }

    #[test]
    fn default_ordering_applies_when_no_per_call_ordering_given() {
        let descending = CandidateOrdering::new(|a: &GroundFact, b: &GroundFact| {
            b.to_string().cmp(&a.to_string())
        });
        let state = State::from_facts_with_ordering(
            [
                gfact("holds", &["agent", "axe1"]),
                gfact("holds", &["agent", "saw1"]),
            ],
            Some(descending),
        );
        let pat = pattern("holds", vec![var("who"), var("what")]);

        let results: Vec<_> = state
            .matches(&pat, &Substitution::EMPTY, None)
            .map(|m| m.fact)
            .collect();
        assert_eq!(
            results,
            vec![
                gfact("holds", &["agent", "saw1"]),
                gfact("holds", &["agent", "axe1"])
            ]
        );
    }

    // --- reading the default ordering (fact-store "A state's default ordering can be read by the
    // planner") ---

    // `CandidateOrdering` has no equality, so these tests recognise the ordering a state reports
    // by what it answers: `descending` ranks `axe1` after `saw1`, which neither rendering order
    // ascending nor an ordering that ranks all facts equal would.
    fn assert_is_the_descending_ordering(ordering: Option<&CandidateOrdering>) {
        let ordering = ordering.expect("expected the state to report a default ordering");
        let axe = gfact("holds", &["agent", "axe1"]);
        let saw = gfact("holds", &["agent", "saw1"]);
        assert_eq!(ordering.compare(&axe, &saw), CmpOrdering::Greater);
        assert_eq!(ordering.compare(&saw, &axe), CmpOrdering::Less);
        assert_eq!(ordering.compare(&axe, &axe), CmpOrdering::Equal);
    }

    fn state_with_descending_default() -> State {
        let descending = CandidateOrdering::new(|a: &GroundFact, b: &GroundFact| {
            b.to_string().cmp(&a.to_string())
        });
        State::from_facts_with_ordering(
            [
                gfact("holds", &["agent", "axe1"]),
                gfact("holds", &["agent", "saw1"]),
            ],
            Some(descending),
        )
    }

    #[test]
    fn default_ordering_reads_the_ordering_the_state_was_given() {
        let state = state_with_descending_default();

        assert_is_the_descending_ordering(state.default_ordering());
    }

    #[test]
    fn default_ordering_is_none_for_a_state_given_no_ordering() {
        let facts = [gfact("holds", &["agent", "axe1"])];

        assert!(State::empty().default_ordering().is_none());
        assert!(
            State::from_facts(facts.clone())
                .default_ordering()
                .is_none()
        );
        assert!(
            State::from_facts_with_ordering(facts, None)
                .default_ordering()
                .is_none()
        );
    }

    #[test]
    fn default_ordering_is_the_same_on_every_derived_state() {
        let state = state_with_descending_default();
        let axe = gfact("holds", &["agent", "axe1"]);
        let hatchet = gfact("holds", &["agent", "hatchet1"]);

        // A derivation that changes the fact set, and one that changes nothing.
        assert_is_the_descending_ordering(
            state
                .apply([axe.clone()], [hatchet.clone()])
                .default_ordering(),
        );
        assert_is_the_descending_ordering(state.apply([], []).default_ordering());
        assert_is_the_descending_ordering(state.add(hatchet.clone()).default_ordering());
        assert_is_the_descending_ordering(state.remove(&axe).default_ordering());

        // A state given no ordering does not gain one by derivation.
        let unordered = State::from_facts([axe.clone()]);
        assert!(
            unordered
                .apply([axe], [hatchet])
                .default_ordering()
                .is_none()
        );
    }

    #[test]
    fn ordering_never_affects_equality_or_result_set() {
        let ordering = CandidateOrdering::new(|_: &GroundFact, _: &GroundFact| CmpOrdering::Equal);
        let unordered = State::from_facts([gfact("at", &["agent", "camp"])]);
        let ordered =
            State::from_facts_with_ordering([gfact("at", &["agent", "camp"])], Some(ordering));
        assert_eq!(unordered, ordered);
    }

    #[test]
    fn ordering_never_consulted_on_ground_fast_path() {
        // An ordering that panics if invoked proves the fast path never calls it.
        let panics = CandidateOrdering::new(|_: &GroundFact, _: &GroundFact| {
            panic!("ordering must not be consulted on the ground fast path")
        });
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let pat = pattern("at", vec![constant("agent"), constant("camp")]);
        let results: Vec<_> = state
            .matches(&pat, &Substitution::EMPTY, Some(&panics))
            .collect();
        assert_eq!(results.len(), 1);
    }

    // --- equality ladder + hashing ---

    #[test]
    fn equal_fact_sets_are_equal_regardless_of_insertion_order() {
        let a = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("holds", &["agent", "axe1"]),
        ]);
        let b = State::from_facts([
            gfact("holds", &["agent", "axe1"]),
            gfact("at", &["agent", "camp"]),
        ]);
        assert_eq!(a, b);
    }

    #[test]
    fn different_fact_sets_are_not_equal() {
        let a = State::from_facts([gfact("at", &["agent", "camp"])]);
        let b = State::from_facts([gfact("at", &["agent", "shed"])]);
        assert_ne!(a, b);
    }

    #[test]
    fn different_counts_are_not_equal() {
        let a = State::from_facts([gfact("at", &["agent", "camp"])]);
        let b = State::from_facts([gfact("at", &["agent", "camp"]), gfact("mature", &["oak3"])]);
        assert_ne!(a, b);
    }

    #[test]
    fn hash_is_order_insensitive() {
        use std::collections::hash_map::DefaultHasher;

        let a = State::from_facts([
            gfact("at", &["agent", "camp"]),
            gfact("holds", &["agent", "axe1"]),
        ]);
        let b = State::from_facts([
            gfact("holds", &["agent", "axe1"]),
            gfact("at", &["agent", "camp"]),
        ]);

        let hash_of = |s: &State| {
            let mut hasher = DefaultHasher::new();
            s.hash(&mut hasher);
            hasher.finish()
        };
        assert_eq!(hash_of(&a), hash_of(&b));
    }

    #[test]
    fn add_then_remove_restores_original_hash() {
        let state = State::from_facts([gfact("at", &["agent", "camp"])]);
        let round_tripped = state
            .add(gfact("holds", &["agent", "axe1"]))
            .remove(&gfact("holds", &["agent", "axe1"]));
        assert_eq!(state, round_tripped);
        assert_eq!(state.hash, round_tripped.hash);
    }

    // --- send + sync ---

    fn assert_send_sync<T: Send + Sync>() {}

    #[test]
    fn public_types_are_send_and_sync() {
        assert_send_sync::<State>();
        assert_send_sync::<QueryMatch>();
        assert_send_sync::<CandidateOrdering>();
    }
}

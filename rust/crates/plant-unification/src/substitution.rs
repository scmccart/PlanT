//! Substitutions: persistent bindings `Variable ↦ Term`.

use std::collections::{HashMap, HashSet};
use std::fmt;
use std::sync::Arc;

use crate::fact::Fact;
use crate::term::{Term, Variable};

/// One frame of the persistent binding chain: `var ↦ term`, plus the parent frame it extends.
#[derive(Debug)]
struct Node {
    var: Variable,
    term: Term,
    parent: Option<Arc<Node>>,
}

/// Persistent bindings `Variable ↦ Term`, represented as an immutable `Arc` cons chain.
///
/// Extending a substitution ([`Substitution::bind`]) allocates one new frame on top of the
/// existing chain and returns a new value; the parent chain is untouched and stays fully valid,
/// which is what makes a choice point "keep the old reference" and backtracking free — no
/// structure is ever copied or mutated in place.
///
/// Bindings may chain (`?log ↦ ?tree ↦ oak3`). [`Substitution::walk`] dereferences a term
/// through the chain to its end (a constant or an unbound variable) lazily, at read time — this
/// does no path compression, so repeated `walk` calls over the same chain re-walk it each time.
/// [`Substitution::bind`] is `pub(crate)`: only the unifier (a later task) may extend a
/// substitution, and only with an already-walked (unbound) variable, which is what keeps every
/// stored chain finite and rules out cycles like `{?x↦?y, ?y↦?x}`.
#[derive(Clone, Debug)]
pub struct Substitution(Option<Arc<Node>>);

/// The chain-length cutoff [`PartialEq`] uses to choose between its two comparison strategies: at
/// or under this many frames, a quadratic scan ([`Substitution::eq_small`]) beats allocating the
/// `HashMap`s [`Substitution::resolved_bindings`] needs to stay `O(n)` on long chains. Measured
/// with `benches/substitution_eq.rs`: `eq_small` stays faster than both `resolved_bindings` and
/// the pre-memoization implementation through chains of at least 32 frames, and its quadratic
/// term starts to dominate by 48–64. 32 sits inside that margin — comfortably above the
/// planner's typical binding count (a handful) and short of where `eq_small` starts to lose.
const SMALL_CHAIN_THRESHOLD: usize = 32;

impl Substitution {
    /// The empty substitution — no bindings.
    pub const EMPTY: Self = Self(None);

    /// Dereferences a binding chain until it reaches a constant or an unbound variable.
    ///
    /// No path compression: the chain itself is never mutated, so repeated calls re-walk it.
    #[must_use]
    pub fn walk(&self, term: &Term) -> Term {
        let mut current = term.clone();
        while let Term::Variable(variable) = &current {
            match self.get(variable) {
                Some(bound) => current = bound.clone(),
                None => break,
            }
        }
        current
    }

    /// Full replacement of `term` under this substitution. Terms are flat (a [`Term`] is a
    /// [`Constant`](crate::term::Constant) or a `Variable`), so replacement is exactly walking
    /// the binding chain to its end.
    #[must_use]
    pub fn apply_term(&self, term: &Term) -> Term {
        self.walk(term)
    }

    /// Applies this substitution to every argument of `fact`, leaving unbound ones untouched.
    ///
    /// Returns a cheap clone of `fact` (sharing the same `Arc`-backed argument buffer) when no
    /// argument is actually affected, rather than rebuilding an equal-but-distinct fact.
    ///
    /// # Panics
    ///
    /// Never in practice: rebuilding reuses `fact`'s already-validated, non-empty functor, so
    /// the internal `Fact::new` call cannot fail.
    #[must_use]
    pub fn apply_fact(&self, fact: &Fact) -> Fact {
        if fact.is_ground() {
            return fact.clone();
        }

        let args = fact.args();
        let mut rebuilt: Option<Vec<Term>> = None;
        for (index, arg) in args.iter().enumerate() {
            let applied = self.walk(arg);
            if applied != *arg {
                let rebuilt = rebuilt.get_or_insert_with(|| args.to_vec());
                rebuilt[index] = applied;
            }
        }

        match rebuilt {
            None => fact.clone(),
            Some(args) => {
                Fact::new(fact.functor(), args).expect("functor already validated by `fact`")
            }
        }
    }

    /// Looks up `variable`'s most recent direct binding — exactly one hop, with no further
    /// chain resolution (unlike [`Substitution::walk`]). `None` if `variable` is unbound.
    #[must_use]
    pub fn get(&self, variable: &Variable) -> Option<&Term> {
        let mut node = self.0.as_deref();
        while let Some(n) = node {
            if &n.var == variable {
                return Some(&n.term);
            }
            node = n.parent.as_deref();
        }
        None
    }

    /// The number of distinct bound variables — not the chain's length; a variable rebound more
    /// than once still counts once.
    #[must_use]
    pub fn len(&self) -> usize {
        self.distinct_vars().len()
    }

    /// Whether this substitution has no bindings.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.0.is_none()
    }

    /// An O(1) IDENTITY test — not [`PartialEq`]'s walked-resolution EQUALITY (ADR-0006) — for
    /// "is `other` the same value `self` already is", the question a caller asks when it wants to
    /// know whether an operation that returned `other` actually changed anything, without paying
    /// for [`len`](Self::len)'s or `==`'s cost to find out.
    ///
    /// Two substitutions share a chain when they are both empty, or when both wrap the same
    /// `Arc`-allocated chain head — which happens exactly when one was produced by cloning the
    /// other (`Substitution` derives `Clone`, and cloning an `Arc` bumps its reference count
    /// rather than copying the chain), including transitively (a clone of a clone still points at
    /// the original allocation). [`bind`](Self::bind) always allocates a *new* head on top of the
    /// old one, so a substitution can never come to share a chain with a strict extension of
    /// itself — `shares_chain_with` therefore answers "no new binding was added between these two
    /// values", which is a stronger, cheaper claim than `len() == len()` and does not require
    /// walking anything.
    ///
    /// This is identity, not equality: two substitutions built independently through different
    /// `bind` sequences can resolve to the exact same bindings (and compare `==`) while sharing no
    /// chain at all, and this method correctly answers `false` for that pair. Never use it in
    /// place of `==` (or in place of [`len`](Self::len)) where the *documented, walked* contract
    /// those give is what's actually needed — it answers a narrower question.
    #[must_use]
    pub fn shares_chain_with(&self, other: &Self) -> bool {
        match (&self.0, &other.0) {
            (None, None) => true,
            (Some(mine), Some(theirs)) => Arc::ptr_eq(mine, theirs),
            _ => false,
        }
    }

    /// Iterates over this substitution's bindings, one pair per distinct variable (a rebound
    /// variable yields only its most recent binding).
    ///
    /// Order: oldest-bound variable first; a rebound variable is repositioned to where its most
    /// recent binding was made. This is a stable, deterministic order over a given chain, used
    /// by [`Display`](fmt::Display); it is not a promise that matches any particular external
    /// convention.
    pub fn iter(&self) -> impl Iterator<Item = (Variable, Term)> + '_ {
        let mut seen = HashSet::new();
        let mut newest_first = Vec::new();
        let mut node = self.0.as_deref();
        while let Some(n) = node {
            if seen.insert(n.var.clone()) {
                newest_first.push((n.var.clone(), n.term.clone()));
            }
            node = n.parent.as_deref();
        }
        newest_first.into_iter().rev()
    }

    fn distinct_vars(&self) -> HashSet<Variable> {
        let mut vars = HashSet::new();
        let mut node = self.0.as_deref();
        while let Some(n) = node {
            vars.insert(n.var.clone());
            node = n.parent.as_deref();
        }
        vars
    }

    /// The number of frames in this substitution's chain (not the number of *distinct* bound
    /// variables — a rebound variable contributes one frame per binding). A plain `Arc` walk
    /// with a counter: no allocation, unlike [`distinct_vars`](Self::distinct_vars) or
    /// [`resolved_bindings`](Self::resolved_bindings). Used only to pick between `eq`'s two
    /// strategies below.
    fn chain_len(&self) -> usize {
        let mut node = self.0.as_deref();
        let mut count = 0;
        while let Some(n) = node {
            count += 1;
            node = n.parent.as_deref();
        }
        count
    }

    /// Every distinct bound variable, in an order-independent but allocation-light form: a `Vec`
    /// rather than a `HashSet`. Only ever called on chains at or under
    /// [`SMALL_CHAIN_THRESHOLD`], where a linear "have we seen this one" scan costs less than
    /// hashing.
    fn distinct_vars_small(&self) -> Vec<Variable> {
        let mut vars: Vec<Variable> = Vec::new();
        let mut node = self.0.as_deref();
        while let Some(n) = node {
            if !vars.contains(&n.var) {
                vars.push(n.var.clone());
            }
            node = n.parent.as_deref();
        }
        vars
    }

    /// `eq`'s small-substitution path: compares two substitutions of at most
    /// [`SMALL_CHAIN_THRESHOLD`] frames each without allocating a `HashMap`. Directly checks the
    /// documented contract — same bound-variable set, same term via [`walk`](Self::walk) for
    /// each — rather than going through [`resolved_bindings`](Self::resolved_bindings)'s
    /// map-equality proof, which only pays off once a chain is long enough that memoizing walks
    /// beats re-walking them.
    ///
    /// Quadratic in the number of distinct variables (a linear membership scan per variable), but
    /// bounded by `SMALL_CHAIN_THRESHOLD` on both sides, so this is still cheaper in practice than
    /// the two `HashMap` allocations `resolved_bindings` would need for the same handful of
    /// bindings.
    fn eq_small(&self, other: &Self) -> bool {
        let mine = self.distinct_vars_small();
        let theirs = other.distinct_vars_small();
        mine.len() == theirs.len()
            && mine.iter().all(|variable| {
                theirs.contains(variable)
                    && self.walk(&Term::Variable(variable.clone()))
                        == other.walk(&Term::Variable(variable.clone()))
            })
    }

    /// Every distinct bound variable, mapped to the term it [`walk`](Self::walk)s to, plus every
    /// distinct *unbound* variable any of those walks ends at, mapped to itself — computed with
    /// one pass over the chain and one memoized resolution per variable, rather than re-walking
    /// the chain from scratch for each one.
    ///
    /// A single traversal collects each variable's most recent (first-encountered from the head)
    /// raw binding — the same one [`get`](Self::get) would return. Resolving that raw binding to
    /// its final term reuses a shared cache: walking `?x` through `?x ↦ ?y ↦ oak3` also resolves
    /// `?y` for free, so a chain of length *n* costs *O(n)* total across every variable it binds,
    /// not *O(n)* per variable.
    ///
    /// The unbound-terminal entries are what let two maps' [`HashMap::eq`] stand in for the
    /// documented contract below: a bound variable can never map to itself (chains are acyclic —
    /// see [`bind`](Self::bind)), so the two kinds of key stay distinguishable, and comparing the
    /// maps is exactly "same bound variables, same walked resolution, and any unbound variable a
    /// walk ends at must be the same variable on both sides".
    fn resolved_bindings(&self) -> HashMap<Variable, Term> {
        let mut raw: HashMap<Variable, Term> = HashMap::new();
        let mut node = self.0.as_deref();
        while let Some(n) = node {
            if !raw.contains_key(&n.var) {
                raw.insert(n.var.clone(), n.term.clone());
            }
            node = n.parent.as_deref();
        }

        let mut resolved: HashMap<Variable, Term> = HashMap::with_capacity(raw.len());
        let variables: Vec<Variable> = raw.keys().cloned().collect();
        for variable in variables {
            resolve_via_cache(&variable, &raw, &mut resolved);
        }
        resolved
    }

    /// Extends this substitution with `variable ↦ term`, returning a new value; this instance —
    /// and any other value sharing structure with it — is untouched.
    ///
    /// Restricted to the crate: only the unifier may call this, and only with an already-walked
    /// (unbound) variable, which keeps every stored chain finite and rules out cycles like
    /// `{?x↦?y, ?y↦?x}`.
    #[must_use]
    pub(crate) fn bind(&self, variable: Variable, term: Term) -> Self {
        Self(Some(Arc::new(Node {
            var: variable,
            term,
            parent: self.0.clone(),
        })))
    }
}

/// Resolves `start` to its final term under `raw` (each variable's most recent binding, one
/// hop), memoizing every variable visited along the way into `resolved` so later calls for the
/// same or overlapping chains are `O(1)`.
///
/// No recursion: chains can be long, so this walks a `Vec`-backed path iteratively and then
/// back-fills every variable on that path with the final term, rather than recursing one stack
/// frame per hop. `raw` is guaranteed acyclic — [`Substitution::bind`] only ever extends with an
/// already-unbound variable — so this always terminates.
fn resolve_via_cache(
    start: &Variable,
    raw: &HashMap<Variable, Term>,
    resolved: &mut HashMap<Variable, Term>,
) -> Term {
    if let Some(cached) = resolved.get(start) {
        return cached.clone();
    }

    let mut path = vec![start.clone()];
    let mut current = start.clone();
    let result = loop {
        match raw.get(&current) {
            None => break Term::Variable(current),
            Some(Term::Constant(constant)) => break Term::Constant(constant.clone()),
            Some(Term::Variable(next)) => {
                if let Some(cached) = resolved.get(next) {
                    break cached.clone();
                }
                let next = next.clone();
                path.push(next.clone());
                current = next;
            }
        }
    };

    for variable in path {
        resolved.insert(variable, result.clone());
    }
    result
}

impl Default for Substitution {
    fn default() -> Self {
        Self::EMPTY
    }
}

impl PartialEq for Substitution {
    /// Order-independent structural equality: two substitutions are equal iff they bind the
    /// same set of variables and each variable resolves, via [`Substitution::walk`], to the
    /// same term in both. Binding insertion order never matters.
    fn eq(&self, other: &Self) -> bool {
        if self.chain_len() <= SMALL_CHAIN_THRESHOLD && other.chain_len() <= SMALL_CHAIN_THRESHOLD {
            // Short enough that a direct walk-and-compare beats allocating two `HashMap`s.
            return self.eq_small(other);
        }

        // `HashMap`'s `PartialEq` is exactly "same keys, same values regardless of order", which
        // stands in for the documented contract once the unbound-terminal keys are accounted
        // for — see `resolved_bindings`'s doc comment.
        self.resolved_bindings() == other.resolved_bindings()
    }
}

impl Eq for Substitution {}

impl fmt::Display for Substitution {
    /// Renders every binding as `{?x ↦ oak3, ?y ↦ ?x}`, or `{}` when empty.
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        let mut bindings = self.iter().peekable();
        if bindings.peek().is_none() {
            return write!(f, "{{}}");
        }
        write!(f, "{{")?;
        let mut first = true;
        for (variable, term) in bindings {
            if !first {
                write!(f, ", ")?;
            }
            write!(f, "{variable} ↦ {term}")?;
            first = false;
        }
        write!(f, "}}")
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::term::Constant;

    fn var(name: &str) -> Variable {
        Variable::new(name).unwrap()
    }

    fn constant_term(value: &str) -> Term {
        Term::Constant(Constant::str(value).unwrap())
    }

    fn variable_term(name: &str) -> Term {
        Term::Variable(var(name))
    }

    // --- empty ---

    #[test]
    fn empty_has_no_bindings() {
        assert_eq!(Substitution::EMPTY.len(), 0);
        assert!(Substitution::EMPTY.is_empty());
    }

    #[test]
    fn default_is_empty() {
        assert_eq!(Substitution::default(), Substitution::EMPTY);
    }

    // --- shares_chain_with: identity, not equality ---

    #[test]
    fn shares_chain_with_the_same_value_is_true() {
        let theta = Substitution::EMPTY.bind(var("x"), constant_term("oak3"));
        assert!(theta.shares_chain_with(&theta));
    }

    #[test]
    fn shares_chain_with_after_a_bind_is_false() {
        let theta = Substitution::EMPTY.bind(var("x"), constant_term("oak3"));
        let extended = theta.bind(var("y"), constant_term("birch7"));
        assert!(!theta.shares_chain_with(&extended));
        assert!(!extended.shares_chain_with(&theta));
    }

    #[test]
    fn shares_chain_with_a_clone_is_true() {
        let theta = Substitution::EMPTY.bind(var("x"), constant_term("oak3"));
        let cloned = theta.clone();
        assert!(theta.shares_chain_with(&cloned));
        // A clone of a clone still points at the same allocation (Arc refcount, not a copy).
        let cloned_again = cloned.clone();
        assert!(theta.shares_chain_with(&cloned_again));
    }

    #[test]
    fn shares_chain_with_two_separately_built_empty_substitutions_is_true() {
        // Defined answer for the empty case: both wrap `None`, with no `Arc` to compare, so two
        // independently-constructed empty substitutions are defined to share a chain — the empty
        // substitution is a single, unique value regardless of how many times it's constructed.
        let a = Substitution::EMPTY;
        let b: Substitution = Substitution::default();
        assert!(a.shares_chain_with(&b));
    }

    #[test]
    fn shares_chain_with_is_identity_not_equality_independently_built_equal_substitutions_may_differ()
     {
        // Two chains built through different `bind` sequences can resolve to the exact same
        // bindings (and compare `==`) while sharing no underlying allocation at all.
        let via_one_path = Substitution::EMPTY.bind(var("x"), constant_term("oak3"));
        let via_another_path = Substitution::EMPTY.bind(var("x"), constant_term("oak3"));
        assert_eq!(
            via_one_path, via_another_path,
            "equal by ADR-0006 walked-resolution equality"
        );
        assert!(
            !via_one_path.shares_chain_with(&via_another_path),
            "but NOT sharing a chain — separately allocated"
        );
    }

    // --- walk ---

    #[test]
    fn walk_on_unbound_variable_returns_the_variable_itself() {
        let x = variable_term("x");
        assert_eq!(Substitution::EMPTY.walk(&x), x);
    }

    #[test]
    fn walk_on_constant_returns_the_constant() {
        let oak3 = constant_term("oak3");
        assert_eq!(Substitution::EMPTY.walk(&oak3), oak3);
    }

    #[test]
    fn walk_on_directly_bound_variable_returns_the_bound_term() {
        let x = var("x");
        let oak3 = constant_term("oak3");
        let substitution = Substitution::EMPTY.bind(x.clone(), oak3.clone());

        assert_eq!(substitution.walk(&Term::Variable(x)), oak3);
    }

    #[test]
    fn walk_follows_chain_to_its_end() {
        // {?x ↦ ?y, ?y ↦ oak3}: walking ?x must yield oak3, not stop at ?y.
        let x = var("x");
        let y = var("y");
        let oak3 = constant_term("oak3");
        let substitution = Substitution::EMPTY
            .bind(x.clone(), Term::Variable(y.clone()))
            .bind(y, oak3.clone());

        assert_eq!(substitution.walk(&Term::Variable(x)), oak3);
    }

    #[test]
    fn walk_follows_chain_to_an_unbound_variable() {
        let x = var("x");
        let y = var("y");
        let substitution = Substitution::EMPTY.bind(x.clone(), Term::Variable(y.clone()));

        assert_eq!(substitution.walk(&Term::Variable(x)), Term::Variable(y));
    }

    #[test]
    fn apply_term_follows_chain_like_walk() {
        let x = var("x");
        let y = var("y");
        let oak3 = constant_term("oak3");
        let substitution = Substitution::EMPTY
            .bind(x.clone(), Term::Variable(y.clone()))
            .bind(y, oak3.clone());

        assert_eq!(substitution.apply_term(&Term::Variable(x)), oak3);
    }

    // --- get: one hop vs walk: full chain ---

    #[test]
    fn get_returns_only_one_hop_while_walk_follows_the_full_chain() {
        let x = var("x");
        let y = var("y");
        let oak3 = constant_term("oak3");
        let substitution = Substitution::EMPTY
            .bind(x.clone(), Term::Variable(y.clone()))
            .bind(y.clone(), oak3.clone());

        assert_eq!(substitution.get(&x), Some(&Term::Variable(y)));
        assert_eq!(substitution.walk(&Term::Variable(x)), oak3);
    }

    #[test]
    fn get_on_unbound_variable_returns_none() {
        assert_eq!(Substitution::EMPTY.get(&var("x")), None);
    }

    // --- apply_fact ---

    #[test]
    fn apply_fact_substitutes_through_chains_in_all_argument_positions() {
        let tree = var("tree");
        let log = var("log");
        let oak3 = constant_term("oak3");
        let substitution = Substitution::EMPTY
            .bind(log.clone(), Term::Variable(tree.clone()))
            .bind(tree, oak3.clone());
        let fact = Fact::new("at", [variable_term("log"), variable_term("tree")]).unwrap();

        let applied = substitution.apply_fact(&fact);

        assert_eq!(applied, Fact::new("at", [oak3.clone(), oak3]).unwrap());
        let _ = log;
    }

    #[test]
    fn apply_fact_leaves_unbound_arguments_untouched() {
        let fact = Fact::new("at", [constant_term("agent"), variable_term("place")]).unwrap();

        let applied = Substitution::EMPTY.apply_fact(&fact);

        assert_eq!(applied, fact);
    }

    #[test]
    fn apply_fact_on_already_ground_fact_returns_cheap_clone() {
        let fact = Fact::new("mature", [constant_term("oak3")]).unwrap();

        let applied = Substitution::EMPTY.apply_fact(&fact);

        assert_eq!(fact.args().as_ptr(), applied.args().as_ptr());
    }

    #[test]
    fn apply_fact_with_no_applicable_bindings_returns_cheap_clone() {
        let fact = Fact::new("mature", [variable_term("tree")]).unwrap();

        let applied = Substitution::EMPTY.apply_fact(&fact);

        assert_eq!(fact.args().as_ptr(), applied.args().as_ptr());
    }

    #[test]
    fn apply_fact_on_partially_bound_fact_substitutes_only_bound_arguments() {
        let place = var("place");
        let camp = constant_term("camp");
        let substitution = Substitution::EMPTY.bind(place, camp.clone());
        let fact = Fact::new("at", [constant_term("agent"), variable_term("place")]).unwrap();

        let applied = substitution.apply_fact(&fact);

        assert_eq!(
            applied,
            Fact::new("at", [constant_term("agent"), camp]).unwrap()
        );
    }

    // --- bind: persistence ---

    #[test]
    fn bind_returns_new_instance_leaving_parent_unchanged() {
        let x = var("x");
        let oak3 = constant_term("oak3");
        let parent = Substitution::EMPTY;

        let extended = parent.bind(x.clone(), oak3.clone());

        assert_eq!(parent.len(), 0);
        assert_eq!(extended.len(), 1);
        assert_eq!(
            parent.walk(&Term::Variable(x.clone())),
            Term::Variable(x.clone())
        );
        assert_eq!(extended.walk(&Term::Variable(x)), oak3);
    }

    #[test]
    fn ancestors_stay_valid_after_further_extension() {
        let x = var("x");
        let y = var("y");
        let oak3 = constant_term("oak3");
        let birch7 = constant_term("birch7");

        let with_x = Substitution::EMPTY.bind(x.clone(), oak3.clone());
        let with_x_and_y = with_x.clone().bind(y.clone(), birch7.clone());

        // Extending returned a new value; `with_x` must answer exactly as it did before.
        assert_eq!(with_x.len(), 1);
        assert_eq!(with_x.walk(&Term::Variable(x.clone())), oak3);
        assert_eq!(with_x.get(&y), None);

        assert_eq!(with_x_and_y.len(), 2);
        assert_eq!(with_x_and_y.walk(&Term::Variable(x)), oak3);
        assert_eq!(with_x_and_y.walk(&Term::Variable(y)), birch7);
    }

    // --- equality ---

    #[test]
    fn same_bindings_are_equal() {
        let x = var("x");
        let oak3 = constant_term("oak3");

        let a = Substitution::EMPTY.bind(x.clone(), oak3.clone());
        let b = Substitution::EMPTY.bind(x, oak3);

        assert_eq!(a, b);
    }

    #[test]
    fn same_bindings_in_different_insertion_order_are_equal() {
        let x = var("x");
        let y = var("y");
        let oak3 = constant_term("oak3");
        let birch7 = constant_term("birch7");

        let a = Substitution::EMPTY
            .bind(x.clone(), oak3.clone())
            .bind(y.clone(), birch7.clone());
        let b = Substitution::EMPTY.bind(y, birch7).bind(x, oak3);

        assert_eq!(a, b);
    }

    #[test]
    fn different_bindings_are_not_equal() {
        let x = var("x");
        let a = Substitution::EMPTY.bind(x.clone(), constant_term("oak3"));
        let b = Substitution::EMPTY.bind(x, constant_term("birch7"));

        assert_ne!(a, b);
    }

    #[test]
    fn empty_substitutions_are_equal() {
        assert_eq!(Substitution::EMPTY, Substitution::EMPTY);
    }

    #[test]
    fn equality_follows_walked_resolution_not_literal_binding_shape() {
        // {?x ↦ ?y, ?y ↦ a} and {?y ↦ a, ?x ↦ a} bind ?x to different literal terms (?y vs a)
        // but both walk ?x to the same resolved term `a`, and bind the same variable set — they
        // must compare equal via the walked-resolution definition of `PartialEq`.
        let x = var("x");
        let y = var("y");
        let a = constant_term("a");

        let indirect = Substitution::EMPTY
            .bind(x.clone(), Term::Variable(y.clone()))
            .bind(y.clone(), a.clone());
        let direct = Substitution::EMPTY.bind(y, a.clone()).bind(x, a);

        assert_eq!(indirect, direct);
    }

    #[test]
    fn unbound_walked_variable_is_not_equal_to_a_different_unbound_walked_variable() {
        // {?x ↦ ?y} (y left unbound) vs {?x ↦ ?z}: ?x resolves to two different unbound
        // variables, so these must NOT be equal even though both bind exactly one variable.
        let x = var("x");
        let a = Substitution::EMPTY.bind(x.clone(), variable_term("y"));
        let b = Substitution::EMPTY.bind(x, variable_term("z"));

        assert_ne!(a, b);
    }

    #[test]
    fn different_variable_sets_are_not_equal() {
        let a = Substitution::EMPTY.bind(var("x"), constant_term("oak3"));
        let b = Substitution::EMPTY.bind(var("y"), constant_term("oak3"));

        assert_ne!(a, b);
    }

    // --- equality: both sides above `SMALL_CHAIN_THRESHOLD`, exercising `resolved_bindings` ---
    // (the `HashMap`-backed path `eq_small` exists to avoid paying for on short substitutions).
    // Everything above this point builds substitutions of a handful of frames, so — post the
    // size-adaptive dispatch in `eq` — none of it reaches `resolved_bindings`. These do.

    #[test]
    fn long_equal_pair_walks_to_same_terms_despite_different_binding_shapes() {
        // Same idea as `equality_follows_walked_resolution_not_literal_binding_shape`, scaled
        // past the threshold on both sides: `indirect` is one long chain `v0 ↦ v1 ↦ ... ↦ a`;
        // `direct` binds every variable straight to `a`. Different raw shapes, same walked
        // resolution for every variable — must compare equal via `resolved_bindings`.
        let count = SMALL_CHAIN_THRESHOLD + 8;
        let vars: Vec<Variable> = (0..count).map(|i| var(&format!("v{i}"))).collect();
        let a_val = constant_term("a");

        let mut indirect = Substitution::EMPTY;
        for i in (0..count).rev() {
            let rhs = if i + 1 == count {
                a_val.clone()
            } else {
                Term::Variable(vars[i + 1].clone())
            };
            indirect = indirect.bind(vars[i].clone(), rhs);
        }

        let mut direct = Substitution::EMPTY;
        for variable in &vars {
            direct = direct.bind(variable.clone(), a_val.clone());
        }

        assert!(indirect.chain_len() > SMALL_CHAIN_THRESHOLD);
        assert!(direct.chain_len() > SMALL_CHAIN_THRESHOLD);
        assert_eq!(indirect, direct);
    }

    #[test]
    fn long_unequal_pair_via_hashmap_path_are_not_equal() {
        // Same shape as the equal-pair case above, but the last variable resolves to a
        // different constant on each side.
        let count = SMALL_CHAIN_THRESHOLD + 8;
        let vars: Vec<Variable> = (0..count).map(|i| var(&format!("w{i}"))).collect();
        let a_val = constant_term("a");
        let b_val = constant_term("b");

        let mut a = Substitution::EMPTY;
        for variable in &vars {
            a = a.bind(variable.clone(), a_val.clone());
        }

        let mut b = Substitution::EMPTY;
        for (index, variable) in vars.iter().enumerate() {
            let value = if index + 1 == count {
                b_val.clone()
            } else {
                a_val.clone()
            };
            b = b.bind(variable.clone(), value);
        }

        assert!(a.chain_len() > SMALL_CHAIN_THRESHOLD);
        assert!(b.chain_len() > SMALL_CHAIN_THRESHOLD);
        assert_ne!(a, b);
    }

    #[test]
    fn mixed_size_equal_pair_short_and_long_sides_walk_to_same_terms() {
        // `short` is at or under the threshold; `long` binds the same three variables but is
        // padded with shadowed rebindings first — `get`/`walk` only ever see a variable's most
        // recent binding, so the padding is invisible to the walked-resolution contract while
        // still pushing `chain_len` past the threshold. `eq` must route this pair through
        // `resolved_bindings` on both sides (its dispatch requires *both* sides small to take
        // `eq_small`), and the two must still compare equal.
        let x = var("x");
        let y = var("y");
        let z = var("z");
        let oak3 = constant_term("oak3");
        let birch7 = constant_term("birch7");
        let camp = constant_term("camp");
        let junk = constant_term("junk");

        let short = Substitution::EMPTY
            .bind(x.clone(), oak3.clone())
            .bind(y.clone(), birch7.clone())
            .bind(z.clone(), camp.clone());

        let mut long = Substitution::EMPTY;
        for _ in 0..SMALL_CHAIN_THRESHOLD {
            long = long
                .bind(x.clone(), junk.clone())
                .bind(y.clone(), junk.clone())
                .bind(z.clone(), junk.clone());
        }
        long = long
            .bind(x.clone(), oak3.clone())
            .bind(y.clone(), birch7.clone())
            .bind(z.clone(), camp.clone());

        assert!(short.chain_len() <= SMALL_CHAIN_THRESHOLD);
        assert!(long.chain_len() > SMALL_CHAIN_THRESHOLD);
        assert_eq!(short, long);
        assert_eq!(long, short);
    }

    #[test]
    fn mixed_size_unequal_pair_are_not_equal() {
        // Same padded-long-vs-short construction as the equal-pair case, but `long`'s final
        // binding for `z` differs from `short`'s.
        let x = var("x");
        let y = var("y");
        let z = var("z");
        let oak3 = constant_term("oak3");
        let birch7 = constant_term("birch7");
        let camp = constant_term("camp");
        let different = constant_term("different");
        let junk = constant_term("junk");

        let short = Substitution::EMPTY
            .bind(x.clone(), oak3.clone())
            .bind(y.clone(), birch7.clone())
            .bind(z.clone(), camp.clone());

        let mut long = Substitution::EMPTY;
        for _ in 0..SMALL_CHAIN_THRESHOLD {
            long = long
                .bind(x.clone(), junk.clone())
                .bind(y.clone(), junk.clone())
                .bind(z.clone(), junk.clone());
        }
        long = long
            .bind(x.clone(), oak3.clone())
            .bind(y.clone(), birch7.clone())
            .bind(z.clone(), different.clone());

        assert!(short.chain_len() <= SMALL_CHAIN_THRESHOLD);
        assert!(long.chain_len() > SMALL_CHAIN_THRESHOLD);
        assert_ne!(short, long);
        assert_ne!(long, short);
    }

    // --- iter / len ---

    #[test]
    fn iter_yields_one_pair_per_distinct_variable() {
        let x = var("x");
        let y = var("y");
        let oak3 = constant_term("oak3");
        let birch7 = constant_term("birch7");
        let substitution = Substitution::EMPTY
            .bind(x.clone(), oak3.clone())
            .bind(y.clone(), birch7.clone());

        let mut pairs: Vec<_> = substitution.iter().collect();
        pairs.sort_by_key(|(v, _)| v.name().to_string());

        assert_eq!(pairs, vec![(x, oak3), (y, birch7)]);
        assert_eq!(substitution.len(), 2);
    }

    // --- Display ---

    #[test]
    fn display_renders_empty_as_braces() {
        assert_eq!(Substitution::EMPTY.to_string(), "{}");
    }

    #[test]
    fn display_renders_single_binding_in_reference_notation() {
        let substitution = Substitution::EMPTY.bind(var("x"), constant_term("oak3"));
        assert_eq!(substitution.to_string(), "{?x ↦ oak3}");
    }

    #[test]
    fn display_renders_multiple_bindings_deterministically() {
        let substitution = Substitution::EMPTY
            .bind(var("x"), constant_term("oak3"))
            .bind(var("y"), variable_term("x"));

        assert_eq!(substitution.to_string(), "{?x ↦ oak3, ?y ↦ ?x}");
    }
}

//! Substitutions: persistent bindings `Variable ↦ Term`.

use std::collections::HashSet;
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
        let self_vars = self.distinct_vars();
        let other_vars = other.distinct_vars();
        if self_vars != other_vars {
            return false;
        }
        self_vars.iter().all(|variable| {
            let term = Term::Variable(variable.clone());
            self.walk(&term) == other.walk(&term)
        })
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

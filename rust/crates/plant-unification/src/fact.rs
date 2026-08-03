//! Flat facts: `Fact` (a functor applied to `Term` arguments) and the constants-only
//! `GroundFact`.
//!
//! Flatness is structural: a `Fact`'s arguments are [`Term`](crate::term::Term)s, and `Fact`
//! itself is not a `Term` — nesting a fact inside a term (or another fact) is unrepresentable,
//! exactly as in the C# reference (see `docs/designs/planner.md` § term model).

use std::fmt;
use std::hash::{Hash, Hasher};
use std::sync::Arc;

use crate::term::{Constant, Symbol, Term, TermError};

/// A flat fact: a functor applied to zero or more [`Term`] arguments.
///
/// Groundness is checked once at construction and cached in [`Fact::is_ground`]; no consumer
/// needs to re-walk the arguments to ask whether a fact is variable-free.
#[derive(Clone, Debug)]
pub struct Fact {
    functor: Symbol,
    args: Arc<[Term]>,
    is_ground: bool,
}

impl Fact {
    /// Builds a fact from `functor` applied to `args`.
    ///
    /// # Errors
    ///
    /// Returns [`TermError::EmptySymbol`] if `functor` is empty or whitespace-only.
    pub fn new(functor: &str, args: impl IntoIterator<Item = Term>) -> Result<Self, TermError> {
        let functor = Symbol::new(functor)?;
        let args: Arc<[Term]> = args.into_iter().collect();
        let is_ground = args.iter().all(|arg| matches!(arg, Term::Constant(_)));
        Ok(Self {
            functor,
            args,
            is_ground,
        })
    }

    /// The fact's functor name.
    #[must_use]
    pub fn functor(&self) -> &str {
        &self.functor
    }

    /// The fact's arguments, in order.
    #[must_use]
    pub fn args(&self) -> &[Term] {
        &self.args
    }

    /// The fact's arity: the number of arguments.
    #[must_use]
    pub fn arity(&self) -> usize {
        self.args.len()
    }

    /// Whether every argument is a constant (variable-free), cached at construction.
    #[must_use]
    pub fn is_ground(&self) -> bool {
        self.is_ground
    }

    /// Converts to a [`GroundFact`] if every argument is a constant, otherwise `None`.
    ///
    /// Parse-don't-validate: this is the sole boundary that upgrades the runtime-checked
    /// [`Fact::is_ground`] flag into the type-level guarantee `GroundFact` carries.
    #[must_use]
    pub fn to_ground(&self) -> Option<GroundFact> {
        if !self.is_ground {
            return None;
        }
        let args: Arc<[Constant]> = self
            .args
            .iter()
            .map(|arg| match arg {
                Term::Constant(c) => c.clone(),
                Term::Variable(_) => unreachable!("is_ground guarantees no Variable arguments"),
            })
            .collect();
        Some(GroundFact {
            functor: self.functor.clone(),
            args,
        })
    }
}

impl PartialEq for Fact {
    fn eq(&self, other: &Self) -> bool {
        self.functor == other.functor && self.args == other.args
    }
}

impl Eq for Fact {}

impl Hash for Fact {
    fn hash<H: Hasher>(&self, state: &mut H) {
        self.functor.hash(state);
        self.args.hash(state);
    }
}

impl fmt::Display for Fact {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write_functor_and_args(f, &self.functor, self.args.iter())
    }
}

/// A ground (variable-free) fact: a functor applied to zero or more [`Constant`] arguments.
///
/// Groundness is structural, not a runtime-checked flag: there is no `Variable` variant a
/// `GroundFact`'s arguments could hold. `From<GroundFact> for Fact` rewraps the constants as
/// terms cheaply; the reverse direction is [`Fact::to_ground`].
#[derive(Clone, Debug)]
pub struct GroundFact {
    functor: Symbol,
    args: Arc<[Constant]>,
}

impl GroundFact {
    /// Builds a ground fact from `functor` applied to `args`.
    ///
    /// # Errors
    ///
    /// Returns [`TermError::EmptySymbol`] if `functor` is empty or whitespace-only.
    pub fn new(functor: &str, args: impl IntoIterator<Item = Constant>) -> Result<Self, TermError> {
        let functor = Symbol::new(functor)?;
        let args: Arc<[Constant]> = args.into_iter().collect();
        Ok(Self { functor, args })
    }

    /// The fact's functor name.
    #[must_use]
    pub fn functor(&self) -> &str {
        &self.functor
    }

    /// The fact's arguments, in order.
    #[must_use]
    pub fn args(&self) -> &[Constant] {
        &self.args
    }

    /// The fact's arity: the number of arguments.
    #[must_use]
    pub fn arity(&self) -> usize {
        self.args.len()
    }
}

impl From<GroundFact> for Fact {
    fn from(value: GroundFact) -> Self {
        let is_ground = true;
        let args: Arc<[Term]> = value.args.iter().cloned().map(Term::Constant).collect();
        Self {
            functor: value.functor,
            args,
            is_ground,
        }
    }
}

impl PartialEq for GroundFact {
    fn eq(&self, other: &Self) -> bool {
        self.functor == other.functor && self.args == other.args
    }
}

impl Eq for GroundFact {}

impl Hash for GroundFact {
    fn hash<H: Hasher>(&self, state: &mut H) {
        // Must agree with `Fact`'s hash for any cross-type-equal pair: hash the functor, then
        // reproduce exactly what `[Term]`'s `Hash` impl does over the argument slice (a length
        // prefix followed by each element), with each argument wrapped as the `Term` it becomes
        // via `From<GroundFact> for Fact`. Hashing `self.args` (an `Arc<[Constant]>`) directly
        // would hash a different element type and is not guaranteed to agree even for
        // cross-type-equal values.
        self.functor.hash(state);
        self.args.len().hash(state);
        for arg in self.args.iter() {
            Term::Constant(arg.clone()).hash(state);
        }
    }
}

impl PartialEq<Fact> for GroundFact {
    fn eq(&self, other: &Fact) -> bool {
        self.functor == other.functor
            && self.args.len() == other.args.len()
            && self
                .args
                .iter()
                .zip(other.args.iter())
                .all(|(g, t)| matches!(t, Term::Constant(c) if c == g))
    }
}

impl PartialEq<GroundFact> for Fact {
    fn eq(&self, other: &GroundFact) -> bool {
        other == self
    }
}

impl fmt::Display for GroundFact {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write_functor_and_args(
            f,
            &self.functor,
            self.args.iter().map(|c| c as &dyn fmt::Display),
        )
    }
}

fn write_functor_and_args<'a, T, I>(
    f: &mut fmt::Formatter<'_>,
    functor: &Symbol,
    args: I,
) -> fmt::Result
where
    T: fmt::Display + ?Sized + 'a,
    I: Iterator<Item = &'a T>,
{
    let mut args = args.peekable();
    if args.peek().is_none() {
        return write!(f, "{functor}");
    }
    write!(f, "{functor}(")?;
    let mut first = true;
    for arg in args {
        if !first {
            write!(f, ", ")?;
        }
        write!(f, "{arg}")?;
        first = false;
    }
    write!(f, ")")
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::term::Variable;
    use std::collections::hash_map::DefaultHasher;

    fn hash_of<T: Hash>(value: &T) -> u64 {
        let mut hasher = DefaultHasher::new();
        value.hash(&mut hasher);
        hasher.finish()
    }

    fn constant_term(value: &str) -> Term {
        Term::Constant(Constant::str(value).unwrap())
    }

    fn variable_term(name: &str) -> Term {
        Term::Variable(Variable::new(name).unwrap())
    }

    // --- construction / validation ---

    #[test]
    fn empty_functor_rejected() {
        let err = Fact::new("", []).unwrap_err();
        assert!(err.to_string().to_lowercase().contains("empty"));
    }

    #[test]
    fn whitespace_functor_rejected() {
        let err = Fact::new("   ", []).unwrap_err();
        assert!(matches!(err, TermError::EmptySymbol { .. }));
    }

    #[test]
    fn ground_fact_empty_functor_rejected() {
        let err = GroundFact::new("", []).unwrap_err();
        assert!(err.to_string().to_lowercase().contains("empty"));
    }

    // --- is_ground ---

    #[test]
    fn propositional_fact_is_ground() {
        let fact = Fact::new("axeAvailable", []).unwrap();
        assert!(fact.is_ground());
        assert_eq!(fact.arity(), 0);
    }

    #[test]
    fn ground_multi_arg_fact_is_ground() {
        let fact = Fact::new("at", [constant_term("agent"), constant_term("camp")]).unwrap();
        assert!(fact.is_ground());
    }

    #[test]
    fn pattern_fact_is_not_ground() {
        let fact = Fact::new("mature", [variable_term("tree")]).unwrap();
        assert!(!fact.is_ground());
    }

    #[test]
    fn partially_bound_fact_is_not_ground() {
        let fact = Fact::new("at", [constant_term("agent"), variable_term("place")]).unwrap();
        assert!(!fact.is_ground());
    }

    // --- to_ground ---

    #[test]
    fn to_ground_on_ground_fact_succeeds_preserving_functor_and_arguments() {
        let fact = Fact::new("mature", [constant_term("oak3")]).unwrap();

        let ground = fact.to_ground().unwrap();

        assert_eq!(ground.functor(), "mature");
        assert_eq!(ground.args(), &[Constant::str("oak3").unwrap()]);
    }

    #[test]
    fn to_ground_on_propositional_fact_succeeds_with_no_arguments() {
        let fact = Fact::new("axeAvailable", []).unwrap();

        let ground = fact.to_ground().unwrap();

        assert_eq!(ground.functor(), "axeAvailable");
        assert!(ground.args().is_empty());
    }

    #[test]
    fn to_ground_on_pattern_fact_fails() {
        let fact = Fact::new("mature", [variable_term("tree")]).unwrap();

        assert!(fact.to_ground().is_none());
    }

    // --- Fact equality ---

    #[test]
    fn same_functor_and_arguments_are_equal_with_same_hash() {
        let a = Fact::new("mature", [constant_term("oak3")]).unwrap();
        let b = Fact::new("mature", [constant_term("oak3")]).unwrap();

        assert_eq!(a, b);
        assert_eq!(hash_of(&a), hash_of(&b));
    }

    #[test]
    fn different_functor_not_equal() {
        let a = Fact::new("mature", [constant_term("oak3")]).unwrap();
        let b = Fact::new("young", [constant_term("oak3")]).unwrap();

        assert_ne!(a, b);
    }

    #[test]
    fn different_arity_not_equal() {
        let a = Fact::new("at", [constant_term("agent")]).unwrap();
        let b = Fact::new("at", [constant_term("agent"), constant_term("camp")]).unwrap();

        assert_ne!(a, b);
    }

    #[test]
    fn different_argument_not_equal() {
        let a = Fact::new("mature", [constant_term("oak3")]).unwrap();
        let b = Fact::new("mature", [constant_term("birch7")]).unwrap();

        assert_ne!(a, b);
    }

    // --- GroundFact equality ---

    #[test]
    fn ground_fact_same_functor_and_arguments_are_equal_with_same_hash() {
        let a = GroundFact::new("mature", [Constant::str("oak3").unwrap()]).unwrap();
        let b = GroundFact::new("mature", [Constant::str("oak3").unwrap()]).unwrap();

        assert_eq!(a, b);
        assert_eq!(hash_of(&a), hash_of(&b));
    }

    #[test]
    fn ground_fact_different_argument_not_equal() {
        let a = GroundFact::new("mature", [Constant::str("oak3").unwrap()]).unwrap();
        let b = GroundFact::new("mature", [Constant::str("birch7").unwrap()]).unwrap();

        assert_ne!(a, b);
    }

    // --- cross-type equality and hash agreement ---

    #[test]
    fn ground_fact_and_equivalent_fact_are_equal_both_directions_with_same_hash() {
        let fact = Fact::new("mature", [constant_term("oak3")]).unwrap();
        let ground = GroundFact::new("mature", [Constant::str("oak3").unwrap()]).unwrap();

        assert_eq!(fact, ground);
        assert_eq!(ground, fact);
        assert_eq!(hash_of(&fact), hash_of(&ground));
    }

    #[test]
    fn ground_fact_pair_are_equal_both_directions_via_fact_image() {
        let a: Fact = GroundFact::new("mature", [Constant::str("oak3").unwrap()])
            .unwrap()
            .into();
        let b: Fact = GroundFact::new("mature", [Constant::str("oak3").unwrap()])
            .unwrap()
            .into();

        assert_eq!(a, b);
        assert_eq!(b, a);
    }

    #[test]
    fn ground_fact_and_non_equivalent_fact_are_not_equal() {
        let fact = Fact::new("mature", [constant_term("oak3")]).unwrap();
        let ground = GroundFact::new("mature", [Constant::str("birch7").unwrap()]).unwrap();

        assert_ne!(fact, ground);
        assert_ne!(ground, fact);
    }

    #[test]
    fn ground_fact_and_fact_with_variable_argument_are_not_equal() {
        let fact = Fact::new("mature", [variable_term("tree")]).unwrap();
        let ground = GroundFact::new("mature", [Constant::str("oak3").unwrap()]).unwrap();

        assert_ne!(fact, ground);
        assert_ne!(ground, fact);
    }

    #[test]
    fn from_ground_fact_rewraps_constants_as_terms() {
        let ground = GroundFact::new(
            "at",
            [Constant::str("agent").unwrap(), Constant::from(1_i64)],
        )
        .unwrap();

        let fact: Fact = ground.into();

        assert!(fact.is_ground());
        assert_eq!(
            fact.args(),
            &[
                Term::Constant(Constant::str("agent").unwrap()),
                Term::Constant(Constant::from(1_i64))
            ]
        );
    }

    // --- Display ---

    #[test]
    fn propositional_fact_display_renders_functor_only() {
        let fact = Fact::new("axeAvailable", []).unwrap();
        assert_eq!(fact.to_string(), "axeAvailable");
    }

    #[test]
    fn pattern_fact_display_renders_reference_notation() {
        let fact = Fact::new("mature", [variable_term("tree")]).unwrap();
        assert_eq!(fact.to_string(), "mature(?tree)");
    }

    #[test]
    fn multi_arg_fact_display_renders_reference_notation() {
        let fact = Fact::new("at", [constant_term("agent"), constant_term("camp")]).unwrap();
        assert_eq!(fact.to_string(), "at(agent, camp)");
    }

    #[test]
    fn ground_fact_display_renders_reference_notation() {
        let ground = GroundFact::new(
            "at",
            [
                Constant::str("agent").unwrap(),
                Constant::str("camp").unwrap(),
            ],
        )
        .unwrap();
        assert_eq!(ground.to_string(), "at(agent, camp)");
    }

    #[test]
    fn ground_fact_zero_arity_display_renders_bare_functor() {
        let ground = GroundFact::new("raining", []).unwrap();
        assert_eq!(ground.to_string(), "raining");
    }
}

//! Numbers that operators and goals can compare and that operators can change (design "Numbers",
//! ADR-0021): expressions, comparisons, and computed facts, with the one arithmetic that the
//! search, simulation and validation share.
//!
//! Evaluation is total. It gives a number or nothing, and never an error: an operand that is not a
//! number, an integer result outside 64 signed bits and a double result that is not finite all give
//! nothing.

use std::cmp::Ordering;
use std::fmt;

use planter_unification::{
    Constant, Fact, Renaming, Substitution, Symbol, Term, TermError, Variable,
};

/// A number: an integer or a double constant.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct Number(Constant);

impl Number {
    /// The finite double `value`.
    ///
    /// # Errors
    ///
    /// Returns [`TermError::NonFiniteDouble`] if `value` is `NaN` or infinite.
    pub fn double(value: f64) -> Result<Self, TermError> {
        Constant::double(value).map(Self)
    }

    /// The number `constant` is, or `None` when it is a string or a boolean.
    #[must_use]
    pub fn from_constant(constant: &Constant) -> Option<Self> {
        matches!(constant, Constant::Long(_) | Constant::Double(_)).then(|| Self(constant.clone()))
    }

    /// This number as a constant.
    #[must_use]
    pub fn constant(&self) -> &Constant {
        &self.0
    }

    // `self + other`, or `self − other`. Two integers give an integer, anything else a double.
    fn combine(&self, sign: Sign, other: &Self) -> Option<Self> {
        if let (Constant::Long(a), Constant::Long(b)) = (&self.0, &other.0) {
            return match sign {
                Sign::Plus => a.checked_add(*b),
                Sign::Minus => a.checked_sub(*b),
            }
            .map(Self::from);
        }
        let (a, b) = (self.nearest_double(), other.nearest_double());
        Self::double(match sign {
            Sign::Plus => a + b,
            Sign::Minus => a - b,
        })
        .ok()
    }

    #[allow(clippy::cast_precision_loss)] // the design's rule: the nearest double, ties to even.
    fn nearest_double(&self) -> f64 {
        match &self.0 {
            Constant::Long(value) => *value as f64,
            Constant::Double(value) => value.get(),
            Constant::Str(_) | Constant::Bool(_) => unreachable!("a number holds a number"),
        }
    }

    // By exact value, also between an integer and a double.
    fn compare(&self, other: &Self) -> Ordering {
        match (&self.0, &other.0) {
            (Constant::Long(a), Constant::Long(b)) => a.cmp(b),
            (Constant::Long(a), _) => compare_mixed(*a, other.nearest_double()),
            (_, Constant::Long(b)) => compare_mixed(*b, self.nearest_double()).reverse(),
            _ => self
                .nearest_double()
                .partial_cmp(&other.nearest_double())
                .expect("a number is finite"),
        }
    }
}

impl From<i64> for Number {
    fn from(value: i64) -> Self {
        Self(Constant::Long(value))
    }
}

impl fmt::Display for Number {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        self.0.fmt(f)
    }
}

// Converting the integer would lose its last digits, so the double's whole part is converted
// instead, which is exact once it is known to be in range.
fn compare_mixed(integer: i64, double: f64) -> Ordering {
    const TWO_TO_63: f64 = 9_223_372_036_854_775_808.0;
    if double >= TWO_TO_63 {
        return Ordering::Less;
    }
    if double < -TWO_TO_63 {
        return Ordering::Greater;
    }
    let whole = double.trunc();
    #[allow(clippy::cast_possible_truncation)] // whole and in range, by the checks above.
    let by_whole = integer.cmp(&(whole as i64));
    by_whole.then_with(|| whole.partial_cmp(&double).expect("a number is finite"))
}

/// `+` or `-`, between two operands of a [`Sum`].
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum Sign {
    /// `+`
    Plus,
    /// `-`
    Minus,
}

impl fmt::Display for Sign {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(match self {
            Self::Plus => "+",
            Self::Minus => "-",
        })
    }
}

/// One operand of an [`Expression`].
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub enum Operand {
    /// A variable, which a precondition or a goal condition has to bind.
    Variable(Variable),
    /// A number.
    Number(Number),
}

impl Operand {
    fn evaluate(&self, value_of: &impl Fn(&Variable) -> Option<Constant>) -> Option<Number> {
        match self {
            Self::Variable(variable) => Number::from_constant(&value_of(variable)?),
            Self::Number(number) => Some(number.clone()),
        }
    }

    fn renamed(&self, renaming: &mut Renaming) -> Self {
        match self {
            Self::Variable(variable) => Self::Variable(renaming.rename(variable)),
            Self::Number(_) => self.clone(),
        }
    }
}

impl From<Variable> for Operand {
    fn from(variable: Variable) -> Self {
        Self::Variable(variable)
    }
}

impl From<Number> for Operand {
    fn from(number: Number) -> Self {
        Self::Number(number)
    }
}

impl From<i64> for Operand {
    fn from(value: i64) -> Self {
        Self::Number(value.into())
    }
}

impl fmt::Display for Operand {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Variable(variable) => variable.fmt(f),
            Self::Number(number) => number.fmt(f),
        }
    }
}

/// One operand, or several joined by `+` and `-` and read from left to right.
///
/// Two expressions are equal when they are written alike. Nothing is worked out, so `?h - 2 - 1` is
/// not equal to `?h - 3`.
///
/// ```
/// use planter_planner::{Expression, Operand};
/// use planter_unification::Variable;
///
/// let health = Variable::new("h").unwrap();
/// assert_eq!(Expression::of(health).minus(3).to_string(), "?h - 3");
/// ```
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct Expression {
    first: Operand,
    rest: Vec<(Sign, Operand)>,
}

impl Expression {
    /// The expression of one operand.
    #[must_use]
    pub fn of(operand: impl Into<Operand>) -> Self {
        Self {
            first: operand.into(),
            rest: Vec::new(),
        }
    }

    /// This expression, `+ operand`.
    #[must_use]
    pub fn plus(self, operand: impl Into<Operand>) -> Self {
        self.then(Sign::Plus, operand)
    }

    /// This expression, `- operand`.
    #[must_use]
    pub fn minus(self, operand: impl Into<Operand>) -> Self {
        self.then(Sign::Minus, operand)
    }

    /// This expression, then `sign` and `operand`.
    #[must_use]
    pub fn then(mut self, sign: Sign, operand: impl Into<Operand>) -> Self {
        self.rest.push((sign, operand.into()));
        self
    }

    /// The first operand.
    #[must_use]
    pub fn first(&self) -> &Operand {
        &self.first
    }

    /// The operands after the first, each with the sign before it.
    #[must_use]
    pub fn rest(&self) -> &[(Sign, Operand)] {
        &self.rest
    }

    /// Whether this is a sum: two operands or more.
    #[must_use]
    pub fn is_sum(&self) -> bool {
        !self.rest.is_empty()
    }

    /// The variables, in the order they are written. One that is written twice comes twice.
    pub fn variables(&self) -> impl Iterator<Item = &Variable> {
        std::iter::once(&self.first)
            .chain(self.rest.iter().map(|(_, operand)| operand))
            .filter_map(|operand| match operand {
                Operand::Variable(variable) => Some(variable),
                Operand::Number(_) => None,
            })
    }

    /// The number this expression gives when `value_of` holds the values of its variables, or `None`
    /// when it gives nothing.
    #[must_use]
    pub fn evaluate(&self, value_of: impl Fn(&Variable) -> Option<Constant>) -> Option<Number> {
        self.rest
            .iter()
            .try_fold(self.first.evaluate(&value_of)?, |total, (sign, operand)| {
                total.combine(*sign, &operand.evaluate(&value_of)?)
            })
    }

    fn renamed(&self, renaming: &mut Renaming) -> Self {
        Self {
            first: self.first.renamed(renaming),
            rest: self
                .rest
                .iter()
                .map(|(sign, operand)| (*sign, operand.renamed(renaming)))
                .collect(),
        }
    }
}

impl fmt::Display for Expression {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        self.first.fmt(f)?;
        self.rest
            .iter()
            .try_for_each(|(sign, operand)| write!(f, " {sign} {operand}"))
    }
}

/// How the two sides of a [`Comparison`] must stand to each other.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum Relation {
    /// `<`
    Less,
    /// `<=`
    AtMost,
    /// `>`
    Greater,
    /// `>=`
    AtLeast,
}

impl fmt::Display for Relation {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(match self {
            Self::Less => "<",
            Self::AtMost => "<=",
            Self::Greater => ">",
            Self::AtLeast => ">=",
        })
    }
}

/// A condition on numbers, such as `?ammo >= 1`. It is not a fact, and it binds no variable.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct Comparison {
    left: Expression,
    relation: Relation,
    right: Expression,
}

impl Comparison {
    /// The comparison `left relation right`.
    #[must_use]
    pub fn new(left: Expression, relation: Relation, right: Expression) -> Self {
        Self {
            left,
            relation,
            right,
        }
    }

    /// The left side.
    #[must_use]
    pub fn left(&self) -> &Expression {
        &self.left
    }

    /// The relation the sides must have.
    #[must_use]
    pub fn relation(&self) -> Relation {
        self.relation
    }

    /// The right side.
    #[must_use]
    pub fn right(&self) -> &Expression {
        &self.right
    }

    /// The variables of both sides, in the order they are written.
    pub fn variables(&self) -> impl Iterator<Item = &Variable> {
        self.left.variables().chain(self.right.variables())
    }

    /// Whether the comparison is true when `value_of` holds the values of its variables. It is false
    /// when either side gives nothing. The two exact values are compared, so the integer 4 and the
    /// double 4.0 are neither greater nor less than each other.
    #[must_use]
    pub fn holds(&self, value_of: impl Fn(&Variable) -> Option<Constant>) -> bool {
        let (Some(left), Some(right)) = (
            self.left.evaluate(&value_of),
            self.right.evaluate(&value_of),
        ) else {
            return false;
        };
        let order = left.compare(&right);
        match self.relation {
            Relation::Less => order.is_lt(),
            Relation::AtMost => order.is_le(),
            Relation::Greater => order.is_gt(),
            Relation::AtLeast => order.is_ge(),
        }
    }

    pub(crate) fn holds_under(&self, bindings: &Substitution) -> bool {
        self.holds(|variable| bound(variable, bindings))
    }

    pub(crate) fn renamed(&self, renaming: &mut Renaming) -> Self {
        Self {
            left: self.left.renamed(renaming),
            relation: self.relation,
            right: self.right.renamed(renaming),
        }
    }
}

fn bound(variable: &Variable, bindings: &Substitution) -> Option<Constant> {
    match bindings.walk(&Term::Variable(variable.clone())) {
        Term::Constant(constant) => Some(constant),
        Term::Variable(_) => None,
    }
}

impl fmt::Display for Comparison {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{} {} {}", self.left, self.relation, self.right)
    }
}

/// One argument of a fact that an operator adds.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub enum EffectArgument {
    /// A constant or a variable.
    Term(Term),
    /// A sum, always of two operands or more: an expression of one operand becomes a
    /// [`EffectArgument::Term`] when the effect is built.
    Sum(Expression),
}

impl From<Term> for EffectArgument {
    fn from(term: Term) -> Self {
        Self::Term(term)
    }
}

impl From<Expression> for EffectArgument {
    fn from(expression: Expression) -> Self {
        if expression.is_sum() {
            return Self::Sum(expression);
        }
        Self::Term(match expression.first {
            Operand::Variable(variable) => Term::Variable(variable),
            Operand::Number(number) => Term::Constant(number.0),
        })
    }
}

impl fmt::Display for EffectArgument {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Term(term) => term.fmt(f),
            Self::Sum(sum) => sum.fmt(f),
        }
    }
}

/// A fact with at least one [`Sum`](EffectArgument::Sum) among its arguments, which becomes a fact
/// when the step is made. Built with [`Effect::new`].
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct ComputedFact {
    functor: Symbol,
    args: Vec<EffectArgument>,
}

impl ComputedFact {
    /// The functor.
    #[must_use]
    pub fn functor(&self) -> &str {
        &self.functor
    }

    /// The arguments, in order.
    #[must_use]
    pub fn args(&self) -> &[EffectArgument] {
        &self.args
    }

    fn renamed(&self, renaming: &mut Renaming) -> Self {
        let args = self.args.iter().map(|arg| match arg {
            EffectArgument::Term(term) => EffectArgument::Term(renaming.apply_term(term)),
            EffectArgument::Sum(sum) => EffectArgument::Sum(sum.renamed(renaming)),
        });
        Self {
            functor: self.functor.clone(),
            args: args.collect(),
        }
    }
}

/// What an operator adds: a fact as it is written, or one with a computed number.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub enum Effect {
    /// A fact without a sum.
    Fact(Fact),
    /// A fact with one sum or more.
    Computed(ComputedFact),
}

impl Effect {
    /// The effect `functor(args…)`. It is an [`Effect::Fact`] when no argument is a sum.
    ///
    /// # Errors
    ///
    /// Returns [`TermError::EmptySymbol`] if `functor` is blank.
    pub fn new(
        functor: &str,
        args: impl IntoIterator<Item = EffectArgument>,
    ) -> Result<Self, TermError> {
        // An `EffectArgument::Sum` built by hand can hold one operand, so each is taken again.
        let args: Vec<EffectArgument> = args
            .into_iter()
            .map(|arg| match arg {
                EffectArgument::Sum(sum) => sum.into(),
                EffectArgument::Term(_) => arg,
            })
            .collect();
        let terms: Option<Vec<Term>> = args
            .iter()
            .map(|arg| match arg {
                EffectArgument::Term(term) => Some(term.clone()),
                EffectArgument::Sum(_) => None,
            })
            .collect();
        Ok(match terms {
            Some(terms) => Self::Fact(Fact::new(functor, terms)?),
            None => Self::Computed(ComputedFact {
                functor: Symbol::new(functor)?,
                args,
            }),
        })
    }

    /// The fact, when no argument is a sum.
    #[must_use]
    pub fn as_fact(&self) -> Option<&Fact> {
        match self {
            Self::Fact(fact) => Some(fact),
            Self::Computed(_) => None,
        }
    }

    /// The functor.
    #[must_use]
    pub fn functor(&self) -> &str {
        match self {
            Self::Fact(fact) => fact.functor(),
            Self::Computed(computed) => computed.functor(),
        }
    }

    /// The number of arguments.
    #[must_use]
    pub fn arity(&self) -> usize {
        match self {
            Self::Fact(fact) => fact.arity(),
            Self::Computed(computed) => computed.args.len(),
        }
    }

    /// The variables that stand as arguments of their own, outside any sum, in order.
    pub(crate) fn plain_variables(&self) -> Vec<&Variable> {
        fn variable(term: &Term) -> Option<&Variable> {
            match term {
                Term::Variable(variable) => Some(variable),
                Term::Constant(_) => None,
            }
        }
        match self {
            Self::Fact(fact) => fact.args().iter().filter_map(variable).collect(),
            Self::Computed(computed) => computed
                .args
                .iter()
                .filter_map(|arg| match arg {
                    EffectArgument::Term(term) => variable(term),
                    EffectArgument::Sum(_) => None,
                })
                .collect(),
        }
    }

    /// The variables of the sums, in order.
    pub(crate) fn sum_variables(&self) -> impl Iterator<Item = &Variable> {
        let args = match self {
            Self::Fact(_) => &[][..],
            Self::Computed(computed) => &computed.args,
        };
        args.iter()
            .filter_map(|arg| match arg {
                EffectArgument::Term(_) => None,
                EffectArgument::Sum(sum) => Some(sum),
            })
            .flat_map(Expression::variables)
    }

    pub(crate) fn renamed(&self, renaming: &mut Renaming) -> Self {
        match self {
            Self::Fact(fact) => Self::Fact(renaming.apply_fact(fact)),
            Self::Computed(computed) => Self::Computed(computed.renamed(renaming)),
        }
    }
}

impl From<Fact> for Effect {
    fn from(fact: Fact) -> Self {
        Self::Fact(fact)
    }
}

impl PartialEq<Fact> for Effect {
    fn eq(&self, other: &Fact) -> bool {
        self.as_fact() == Some(other)
    }
}

impl fmt::Display for Effect {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Fact(fact) => fact.fmt(f),
            Self::Computed(computed) => {
                write!(f, "{}(", computed.functor)?;
                for (index, arg) in computed.args.iter().enumerate() {
                    if index > 0 {
                        f.write_str(", ")?;
                    }
                    arg.fmt(f)?;
                }
                f.write_str(")")
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn var(name: &str) -> Variable {
        Variable::new(name).unwrap()
    }

    fn double(value: f64) -> Number {
        Number::double(value).unwrap()
    }

    fn nothing_bound(_: &Variable) -> Option<Constant> {
        None
    }

    fn compare(left: impl Into<Operand>, relation: Relation, right: impl Into<Operand>) -> bool {
        Comparison::new(Expression::of(left), relation, Expression::of(right)).holds(nothing_bound)
    }

    fn sum(first: impl Into<Operand>, sign: Sign, second: impl Into<Operand>) -> Option<Number> {
        Expression::of(first)
            .then(sign, second)
            .evaluate(nothing_bound)
    }

    #[test]
    fn a_sum_is_read_from_left_to_right() {
        let sum = Expression::of(var("a")).minus(2).minus(1);

        assert_eq!(sum.evaluate(|_| Some(10.into())), Some(7.into()));
    }

    #[test]
    fn a_double_on_either_side_gives_a_double() {
        assert_eq!(sum(4, Sign::Minus, double(1.0)), Some(double(3.0)));
        assert_eq!(sum(double(1.0), Sign::Plus, 4), Some(double(5.0)));
        assert_ne!(sum(4, Sign::Minus, 1), Some(double(3.0)));
    }

    #[test]
    fn an_integer_is_converted_to_the_nearest_double_ties_to_even() {
        // 2^53 + 1 lies halfway between two doubles, and 2^53 + 3 likewise.
        let halfway = |offset: i64| sum(9_007_199_254_740_992 + offset, Sign::Plus, double(0.0));

        assert_eq!(halfway(1), Some(double(9_007_199_254_740_992.0)));
        assert_eq!(halfway(3), Some(double(9_007_199_254_740_996.0)));
    }

    #[test]
    fn a_result_outside_its_range_gives_nothing() {
        assert_eq!(sum(i64::MAX, Sign::Plus, 1), None);
        assert_eq!(sum(i64::MIN, Sign::Minus, 1), None);
        assert_eq!(sum(double(f64::MAX), Sign::Plus, double(f64::MAX)), None);
    }

    #[test]
    fn a_later_operand_does_not_bring_an_overflow_back() {
        let sum = Expression::of(i64::MAX).plus(1).minus(1);

        assert_eq!(sum.evaluate(nothing_bound), None);
    }

    #[test]
    fn a_result_of_negative_zero_is_zero() {
        let Some(zero) = sum(double(-0.0), Sign::Minus, double(0.0)) else {
            panic!("zero is a number");
        };

        assert!(zero.nearest_double().is_sign_positive());
    }

    #[test]
    fn an_operand_that_is_not_a_number_gives_nothing() {
        let health = Expression::of(var("h"));

        for constant in [Constant::str("none").unwrap(), true.into()] {
            assert_eq!(health.evaluate(|_| Some(constant.clone())), None);
            for relation in [Relation::AtMost, Relation::AtLeast] {
                let comparison = Comparison::new(health.clone(), relation, health.clone());
                assert!(!comparison.holds(|_| Some(constant.clone())));
            }
        }
        assert_eq!(health.evaluate(nothing_bound), None);
    }

    #[test]
    fn each_relation_holds_where_it_should() {
        let table = [
            (Relation::Less, [true, false, false]),
            (Relation::AtMost, [true, true, false]),
            (Relation::Greater, [false, false, true]),
            (Relation::AtLeast, [false, true, true]),
        ];
        for (relation, expected) in table {
            assert_eq!([1, 2, 3].map(|left| compare(left, relation, 2)), expected);
        }
    }

    #[test]
    fn an_integer_and_a_double_are_compared_by_exact_value() {
        assert!(compare(4, Relation::AtMost, double(4.0)));
        assert!(compare(4, Relation::AtLeast, double(4.0)));
        assert!(compare(
            9_007_199_254_740_993,
            Relation::Greater,
            double(9_007_199_254_740_992.0)
        ));
        assert!(compare(double(-1.5), Relation::Less, -1));
        assert!(compare(-2, Relation::Less, double(-1.5)));
        // 2^63 is one more than the largest integer, which converts to it.
        assert!(compare(
            i64::MAX,
            Relation::Less,
            double(9_223_372_036_854_775_808.0)
        ));
        assert!(compare(
            i64::MIN,
            Relation::AtLeast,
            double(-9_223_372_036_854_775_808.0)
        ));
        assert!(compare(i64::MIN, Relation::Greater, double(-1e300)));
    }

    #[test]
    fn expressions_are_equal_only_when_written_alike() {
        let health = || Expression::of(var("h"));

        assert_eq!(health().minus(3), health().minus(3));
        assert_ne!(health().minus(2).minus(1), health().minus(3));
        assert_ne!(health().plus(-3), health().minus(3));
    }

    #[test]
    fn an_effect_without_a_sum_is_a_fact() {
        let args = [
            Expression::of(var("e")).into(),
            EffectArgument::Sum(Expression::of(3)),
        ];
        let effect = Effect::new("hp", args).unwrap();

        let expected = [Term::Variable(var("e")), Term::Constant(3.into())];
        assert_eq!(effect.as_fact(), Some(&Fact::new("hp", expected).unwrap()));
        assert!(Effect::new(" ", []).is_err());
    }

    #[test]
    fn numbers_display_as_the_language_writes_them() {
        let effect = Effect::new(
            "hp",
            [
                Term::Variable(var("e")).into(),
                Expression::of(var("h")).minus(-5).into(),
            ],
        )
        .unwrap();
        assert_eq!(effect.to_string(), "hp(?e, ?h - -5)");

        let comparison = Comparison::new(
            Expression::of(var("h")),
            Relation::AtMost,
            Expression::of(0),
        );
        assert_eq!(comparison.to_string(), "?h <= 0");
    }
}

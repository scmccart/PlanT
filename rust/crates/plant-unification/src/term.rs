//! The term model: symbols, constants, variables, and the flat `Term` union.
//!
//! Facts (a later task) are built from `Term` values but are themselves not `Term`s — flatness
//! is structural, so nested compounds are unrepresentable and no occurs check is ever needed.

use std::fmt;
use std::hash::{Hash, Hasher};
use std::sync::Arc;

/// A validated, non-empty, non-whitespace-only name, shared cheaply via `Arc<str>`.
///
/// `Symbol` backs functor names, string constants, and variable names. Construction is the only
/// place the non-empty/non-whitespace rule is checked; every holder of a `Symbol` has a proof
/// that rule held, so no consumer re-validates.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct Symbol(Arc<str>);

impl Symbol {
    /// Builds a `Symbol` from `value`.
    ///
    /// # Errors
    ///
    /// Returns [`TermError::EmptySymbol`] if `value` is empty or consists only of whitespace.
    pub fn new(value: &str) -> Result<Self, TermError> {
        if value.trim().is_empty() {
            return Err(TermError::EmptySymbol {
                value: value.to_string(),
            });
        }
        Ok(Self(Arc::from(value)))
    }
}

impl std::ops::Deref for Symbol {
    type Target = str;

    fn deref(&self) -> &str {
        &self.0
    }
}

impl fmt::Display for Symbol {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{}", self.0)
    }
}

/// A finite, zero-normalized floating-point value.
///
/// The only way to build a `FiniteDouble` is [`FiniteDouble::new`], so `Constant::Double` cannot
/// be constructed with `NaN`, infinity, or an un-normalized `-0.0` by any path — including direct
/// enum construction — which is what makes `Eq`/`Hash` on [`Constant`] (via `f64::to_bits`) sound.
#[derive(Clone, Copy, Debug)]
pub struct FiniteDouble(f64);

impl FiniteDouble {
    /// Builds a `FiniteDouble` from `value`.
    ///
    /// Normalizes `-0.0` to `0.0`: `Eq`/`Hash` on `Double` compare via `f64::to_bits`, which
    /// (unlike `==`) distinguishes the two zero bit patterns. Without normalization,
    /// `Double(-0.0)` and `Double(0.0)` — numerically equal, `-0.0 == 0.0` — would compare
    /// unequal and hash differently, silently splitting one fact bucket into two. The .NET
    /// reference uses standard `double` equality, under which `-0.0 == 0.0`, so this
    /// normalization keeps port parity (see `Cost::new`, which normalizes for the same reason).
    ///
    /// # Errors
    ///
    /// Returns [`TermError::NonFiniteDouble`] if `value` is `NaN` or infinite.
    pub fn new(value: f64) -> Result<Self, TermError> {
        if !value.is_finite() {
            return Err(TermError::NonFiniteDouble { value });
        }
        let value = if value == 0.0 { 0.0 } else { value };
        Ok(Self(value))
    }

    /// The wrapped value: always finite, and never `-0.0`.
    #[must_use]
    pub fn get(&self) -> f64 {
        self.0
    }
}

/// Writes `value` exactly as .NET's `double.ToString(CultureInfo.InvariantCulture)` renders it —
/// the cross-language rendering rule in `docs/designs/planner.md` ("Substitutions and
/// Rendering"): plain shortest round-trip decimal for zero and magnitudes in `[1e-4, 1e17)`,
/// otherwise `1.5E+20` / `1E-05` style, and `NaN` / `Infinity` / `-Infinity` when non-finite.
///
/// The exponent is read from Rust's `LowerExp` output rather than computed with `log10`, which
/// would misclassify values on either side of a power of ten.
///
/// # Examples
///
/// ```
/// use std::fmt;
/// use plant_unification::fmt_double;
///
/// struct Rendered(f64);
///
/// impl fmt::Display for Rendered {
///     fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
///         fmt_double(self.0, f)
///     }
/// }
///
/// assert_eq!(Rendered(1.5e20).to_string(), "1.5E+20");
/// assert_eq!(Rendered(0.00001).to_string(), "1E-05");
/// assert_eq!(Rendered(4.5).to_string(), "4.5");
/// assert_eq!(Rendered(f64::NEG_INFINITY).to_string(), "-Infinity");
/// ```
///
/// # Errors
///
/// Returns the underlying formatter's error, if any.
pub fn fmt_double(value: f64, f: &mut fmt::Formatter<'_>) -> fmt::Result {
    if value.is_nan() {
        return write!(f, "NaN");
    }
    if value.is_infinite() {
        return write!(f, "{}", if value > 0.0 { "Infinity" } else { "-Infinity" });
    }
    if value == 0.0 {
        return write!(f, "0");
    }
    // Shortest round-trip mantissa and decimal exponent, e.g. "1.5e20" or "9.99e-5". `LowerExp`
    // always emits `<mantissa>e<integer>` for a finite non-zero f64; the fallbacks below are
    // unreachable and exist only so this function has no panic path.
    let sci = format!("{value:e}");
    let parsed = sci
        .split_once('e')
        .and_then(|(mantissa, exponent)| Some((mantissa, exponent.parse::<i32>().ok()?)));
    let Some((mantissa, exponent)) = parsed else {
        return write!(f, "{value}");
    };
    if exponent >= 17 || exponent <= -5 {
        let sign = if exponent < 0 { '-' } else { '+' };
        write!(f, "{mantissa}E{sign}{:02}", exponent.abs())
    } else {
        write!(f, "{value}")
    }
}

/// A ground (variable-free) value: a string, an integer, a floating-point number, or a boolean.
///
/// Cross-variant comparisons are never equal and never coerce: `Long(1)`, `Double(1.0)`, and
/// `Str("1")` are three distinct, unequal values. `Double` is finite by construction, which is
/// what makes `Eq`/`Hash` (via `f64::to_bits`) sound.
#[derive(Clone, Debug)]
pub enum Constant {
    /// A string constant, e.g. `oak3`.
    Str(Symbol),
    /// A signed 64-bit integer constant, e.g. `42`.
    Long(i64),
    /// A finite floating-point constant, e.g. `4.5`. Never `NaN` or infinite.
    ///
    /// ```compile_fail
    /// use plant_unification::term::{Constant, FiniteDouble};
    /// // FiniteDouble's field is private, so this cannot construct an unvalidated payload:
    /// let _ = Constant::Double(FiniteDouble(f64::NAN));
    /// ```
    Double(FiniteDouble),
    /// A boolean constant, `true` or `false`.
    Bool(bool),
}

impl Constant {
    /// Builds a string constant from `value`.
    ///
    /// # Errors
    ///
    /// Returns [`TermError::EmptySymbol`] if `value` is empty or whitespace-only.
    pub fn str(value: &str) -> Result<Self, TermError> {
        Ok(Self::Str(Symbol::new(value)?))
    }

    /// Builds a floating-point constant from `value`.
    ///
    /// Normalizes `-0.0` to `0.0`: `Eq`/`Hash` on `Double` compare via `f64::to_bits`, which
    /// (unlike `==`) distinguishes the two zero bit patterns. Without normalization,
    /// `Double(-0.0)` and `Double(0.0)` — numerically equal, `-0.0 == 0.0` — would compare
    /// unequal and hash differently, silently splitting one fact bucket into two. The .NET
    /// reference uses standard `double` equality, under which `-0.0 == 0.0`, so this
    /// normalization keeps port parity (see `Cost::new`, which normalizes for the same reason).
    ///
    /// # Errors
    ///
    /// Returns [`TermError::NonFiniteDouble`] if `value` is `NaN` or infinite.
    pub fn double(value: f64) -> Result<Self, TermError> {
        Ok(Self::Double(FiniteDouble::new(value)?))
    }
}

impl From<i64> for Constant {
    fn from(value: i64) -> Self {
        Self::Long(value)
    }
}

impl From<bool> for Constant {
    fn from(value: bool) -> Self {
        Self::Bool(value)
    }
}

impl PartialEq for Constant {
    fn eq(&self, other: &Self) -> bool {
        match (self, other) {
            (Self::Str(a), Self::Str(b)) => a == b,
            (Self::Long(a), Self::Long(b)) => a == b,
            (Self::Double(a), Self::Double(b)) => a.0.to_bits() == b.0.to_bits(),
            (Self::Bool(a), Self::Bool(b)) => a == b,
            _ => false,
        }
    }
}

impl Eq for Constant {}

impl Hash for Constant {
    fn hash<H: Hasher>(&self, state: &mut H) {
        match self {
            Self::Str(s) => {
                0u8.hash(state);
                s.hash(state);
            }
            Self::Long(l) => {
                1u8.hash(state);
                l.hash(state);
            }
            Self::Double(d) => {
                2u8.hash(state);
                d.0.to_bits().hash(state);
            }
            Self::Bool(b) => {
                3u8.hash(state);
                b.hash(state);
            }
        }
    }
}

impl fmt::Display for Constant {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Str(s) => write!(f, "{s}"),
            Self::Long(l) => write!(f, "{l}"),
            Self::Double(d) => fmt_double(d.0, f),
            Self::Bool(b) => write!(f, "{b}"),
        }
    }
}

/// A logic variable, identified by `(name, generation)`.
///
/// Publicly constructed variables always carry generation `0`. Non-zero generations are minted
/// only by standardize-apart renaming (a later task), which reaches into this module through a
/// crate-private constructor so the invariant that public callers can never fabricate a
/// generation stays structural.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct Variable {
    name: Symbol,
    generation: u64,
}

impl Variable {
    /// Builds a fresh, generation-0 variable named `name`.
    ///
    /// # Errors
    ///
    /// Returns [`TermError::EmptySymbol`] if `name` is empty or whitespace-only.
    pub fn new(name: &str) -> Result<Self, TermError> {
        Ok(Self {
            name: Symbol::new(name)?,
            generation: 0,
        })
    }

    /// Builds a variable with an explicit `generation`.
    ///
    /// Restricted to the crate: only renaming machinery may mint a non-zero generation, which
    /// preserves the invariant that publicly constructed variables are always generation 0.
    pub(crate) fn with_generation(name: Symbol, generation: u64) -> Self {
        Self { name, generation }
    }

    /// The variable's name, independent of generation.
    #[must_use]
    pub fn name(&self) -> &str {
        &self.name
    }

    /// The variable's generation: `0` for every publicly constructed variable, non-zero only for
    /// a variable minted by standardize-apart renaming.
    #[must_use]
    pub fn generation(&self) -> u64 {
        self.generation
    }
}

impl fmt::Display for Variable {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        if self.generation == 0 {
            write!(f, "?{}", self.name)
        } else {
            write!(f, "?{}#{}", self.name, self.generation)
        }
    }
}

/// A flat term: a ground constant or a logic variable.
///
/// Terms never nest — a `Term` cannot contain another `Term` or a compound — which is what makes
/// the unifier's occurs check unnecessary by construction (see `docs/designs/planner.md`).
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub enum Term {
    /// A ground value.
    Constant(Constant),
    /// A logic variable.
    Variable(Variable),
}

impl From<Constant> for Term {
    fn from(value: Constant) -> Self {
        Self::Constant(value)
    }
}

impl From<Variable> for Term {
    fn from(value: Variable) -> Self {
        Self::Variable(value)
    }
}

impl fmt::Display for Term {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Constant(c) => write!(f, "{c}"),
            Self::Variable(v) => write!(f, "{v}"),
        }
    }
}

/// Construction-contract violations for the term model.
///
/// Every fallible constructor in this module returns `Err(TermError)` rather than panicking;
/// this is the Rust idiom's channel for what C#'s `ArgumentException` construction contract
/// expresses (see `docs/adr/0004-multi-language-implementations-in-one-repository.md`).
#[derive(Clone, Debug, PartialEq)]
#[non_exhaustive]
pub enum TermError {
    /// A symbol (functor name, string constant, or variable name) was empty or consisted only of
    /// whitespace.
    EmptySymbol {
        /// The rejected input, verbatim.
        value: String,
    },
    /// A `Double` constant was constructed from a non-finite value (`NaN` or infinite).
    NonFiniteDouble {
        /// The rejected value.
        value: f64,
    },
}

impl fmt::Display for TermError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::EmptySymbol { value } => write!(
                f,
                "symbol must be non-empty and not all whitespace, got {value:?}"
            ),
            Self::NonFiniteDouble { value } => {
                write!(f, "double constant must be finite, got ")?;
                fmt_double(*value, f)
            }
        }
    }
}

impl std::error::Error for TermError {}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::hash_map::DefaultHasher;

    fn hash_of<T: Hash>(value: &T) -> u64 {
        let mut hasher = DefaultHasher::new();
        value.hash(&mut hasher);
        hasher.finish()
    }

    // --- Symbol ---

    #[test]
    fn symbol_rejects_empty_value() {
        let err = Symbol::new("").unwrap_err();
        assert_eq!(
            err,
            TermError::EmptySymbol {
                value: String::new()
            }
        );
        assert!(err.to_string().to_lowercase().contains("empty"));
    }

    #[test]
    fn symbol_rejects_whitespace_only_value() {
        let err = Symbol::new("   ").unwrap_err();
        assert_eq!(
            err,
            TermError::EmptySymbol {
                value: "   ".to_string()
            }
        );
    }

    #[test]
    fn symbol_deref_exposes_str() {
        let symbol = Symbol::new("oak3").unwrap();
        assert_eq!(&*symbol, "oak3");
    }

    // --- Constant: value semantics ---

    #[test]
    fn str_constant_same_value_equal_with_same_hash() {
        let a = Constant::str("oak3").unwrap();
        let b = Constant::str("oak3").unwrap();
        assert_eq!(a, b);
        assert_eq!(hash_of(&a), hash_of(&b));
    }

    #[test]
    fn str_constant_different_value_not_equal() {
        assert_ne!(
            Constant::str("oak3").unwrap(),
            Constant::str("birch7").unwrap()
        );
    }

    #[test]
    fn long_constant_same_value_equal_with_same_hash() {
        let a = Constant::from(42_i64);
        let b = Constant::from(42_i64);
        assert_eq!(a, b);
        assert_eq!(hash_of(&a), hash_of(&b));
    }

    #[test]
    fn double_constant_same_value_equal_with_same_hash() {
        let a = Constant::double(4.5).unwrap();
        let b = Constant::double(4.5).unwrap();
        assert_eq!(a, b);
        assert_eq!(hash_of(&a), hash_of(&b));
    }

    #[test]
    fn bool_constant_same_value_equal_with_same_hash() {
        let a = Constant::from(true);
        let b = Constant::from(true);
        assert_eq!(a, b);
        assert_eq!(hash_of(&a), hash_of(&b));
    }

    #[test]
    fn long_and_double_with_equivalent_numeric_value_not_equal() {
        let long_one = Constant::from(1_i64);
        let double_one = Constant::double(1.0).unwrap();
        assert_ne!(long_one, double_one);
    }

    #[test]
    fn str_and_bool_with_equivalent_textual_value_not_equal() {
        let string_true = Constant::str("true").unwrap();
        let bool_true = Constant::from(true);
        assert_ne!(string_true, bool_true);
    }

    #[test]
    fn str_and_long_with_equivalent_textual_value_not_equal() {
        let string_one = Constant::str("1").unwrap();
        let long_one = Constant::from(1_i64);
        assert_ne!(string_one, long_one);
    }

    #[test]
    fn all_cross_variant_constants_with_shared_textual_value_are_pairwise_unequal() {
        let long_one = Constant::from(1_i64);
        let double_one = Constant::double(1.0).unwrap();
        let str_one = Constant::str("1").unwrap();
        let candidates = [long_one, double_one, str_one];
        for (i, a) in candidates.iter().enumerate() {
            for (j, b) in candidates.iter().enumerate() {
                if i != j {
                    assert_ne!(a, b, "candidate {i} unexpectedly equal to candidate {j}");
                }
            }
        }
    }

    #[test]
    fn double_constant_normalizes_negative_zero() {
        let negative_zero = Constant::double(-0.0).unwrap();
        let positive_zero = Constant::double(0.0).unwrap();
        assert_eq!(negative_zero, positive_zero);
        assert_eq!(hash_of(&negative_zero), hash_of(&positive_zero));
        assert_eq!(negative_zero.to_string(), "0");
    }

    #[test]
    fn double_constant_rejects_nan() {
        let err = Constant::double(f64::NAN).unwrap_err();
        assert!(matches!(err, TermError::NonFiniteDouble { value } if value.is_nan()));
        assert!(err.to_string().to_lowercase().contains("finite"));
    }

    #[test]
    fn double_constant_rejects_positive_infinity() {
        let err = Constant::double(f64::INFINITY).unwrap_err();
        assert_eq!(
            err,
            TermError::NonFiniteDouble {
                value: f64::INFINITY
            }
        );
    }

    #[test]
    fn double_constant_rejects_negative_infinity() {
        let err = Constant::double(f64::NEG_INFINITY).unwrap_err();
        assert_eq!(
            err,
            TermError::NonFiniteDouble {
                value: f64::NEG_INFINITY
            }
        );
    }

    #[test]
    fn double_constant_error_names_the_offending_value() {
        let err = Constant::double(f64::INFINITY).unwrap_err();
        assert!(err.to_string().contains("Infinity"));
    }

    #[test]
    fn from_i64_and_bool_are_infallible() {
        assert_eq!(Constant::from(42_i64), Constant::Long(42));
        assert_eq!(Constant::from(true), Constant::Bool(true));
    }

    // --- fmt_double ---

    struct Rendered(f64);

    impl fmt::Display for Rendered {
        fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
            fmt_double(self.0, f)
        }
    }

    /// Every pair is pinned against .NET 10's `double.ToString(InvariantCulture)` output,
    /// probed on 2026-09-15 (design 13, "The Rust double formatter" and "Testing Approach").
    #[test]
    fn fmt_double_matches_dotnet_invariant_rendering() {
        let cases: &[(f64, &str)] = &[
            (1e16, "10000000000000000"),
            (9.999_999_999_999_998e16, "99999999999999980"),
            (1e17, "1E+17"),
            (1.5e20, "1.5E+20"),
            (1.234_567_890_123_456_8e20, "1.2345678901234568E+20"),
            (f64::MAX, "1.7976931348623157E+308"),
            (0.001, "0.001"),
            (0.0001, "0.0001"),
            (0.00012, "0.00012"),
            (9.99e-5, "9.99E-05"),
            (1e-5, "1E-05"),
            (1.234e-5, "1.234E-05"),
            (1e-7, "1E-07"),
            (2.225_073_858_507_201_4e-308, "2.2250738585072014E-308"),
            (5e-324, "5E-324"),
            (0.0, "0"),
            (-1e17, "-1E+17"),
            (-1e-5, "-1E-05"),
            (-0.5, "-0.5"),
            (123.456, "123.456"),
            (4.5, "4.5"),
            (0.1 + 0.2, "0.30000000000000004"),
            (1.0 / 3.0, "0.3333333333333333"),
            (123_456_789_012_345.67, "123456789012345.67"),
            (9_007_199_254_740_992.0, "9007199254740992"),
            (100.0, "100"),
            (1e22, "1E+22"),
            (1e23, "1E+23"),
            (f64::NAN, "NaN"),
            (f64::INFINITY, "Infinity"),
            (f64::NEG_INFINITY, "-Infinity"),
        ];
        for (value, expected) in cases {
            assert_eq!(
                Rendered(*value).to_string(),
                *expected,
                "fmt_double({value:?}) rendered differently from .NET"
            );
        }
    }

    /// `Constant::Double` renders through `fmt_double`: the design's three scenarios (large
    /// constant in a plan step, small constant, everyday value unchanged).
    #[test]
    fn double_constant_display_routes_through_fmt_double() {
        assert_eq!(Constant::double(1.5e20).unwrap().to_string(), "1.5E+20");
        assert_eq!(Constant::double(0.00001).unwrap().to_string(), "1E-05");
        assert_eq!(Constant::double(4.5).unwrap().to_string(), "4.5");
    }

    #[test]
    fn non_finite_double_error_message_renders_value_like_dotnet() {
        assert_eq!(
            Constant::double(f64::NAN).unwrap_err().to_string(),
            "double constant must be finite, got NaN"
        );
        assert_eq!(
            Constant::double(f64::INFINITY).unwrap_err().to_string(),
            "double constant must be finite, got Infinity"
        );
        assert_eq!(
            Constant::double(f64::NEG_INFINITY).unwrap_err().to_string(),
            "double constant must be finite, got -Infinity"
        );
    }

    // --- Constant: Display ---

    #[test]
    fn constant_display_renders_reference_notation() {
        assert_eq!(Constant::str("oak3").unwrap().to_string(), "oak3");
        assert_eq!(Constant::from(42_i64).to_string(), "42");
        assert_eq!(Constant::double(4.5).unwrap().to_string(), "4.5");
        assert_eq!(Constant::from(true).to_string(), "true");
        assert_eq!(Constant::from(false).to_string(), "false");
    }

    // --- Variable ---

    #[test]
    fn public_constructor_always_produces_generation_zero() {
        let variable = Variable::new("tree").unwrap();
        assert_eq!(variable.generation(), 0);
        assert_eq!(variable.name(), "tree");
    }

    #[test]
    fn same_name_and_generation_equal_with_same_hash() {
        let a = Variable::new("tree").unwrap();
        let b = Variable::new("tree").unwrap();
        assert_eq!(a, b);
        assert_eq!(hash_of(&a), hash_of(&b));
    }

    #[test]
    fn different_name_not_equal() {
        assert_ne!(
            Variable::new("tree").unwrap(),
            Variable::new("who").unwrap()
        );
    }

    #[test]
    fn different_generation_same_name_not_equal() {
        let base = Variable::new("tree").unwrap();
        let renamed = Variable::with_generation(Symbol::new("tree").unwrap(), 17);
        assert_ne!(base, renamed);
    }

    #[test]
    fn empty_name_rejected() {
        let err = Variable::new("").unwrap_err();
        assert!(err.to_string().to_lowercase().contains("empty"));
    }

    #[test]
    fn whitespace_name_rejected() {
        let err = Variable::new("   ").unwrap_err();
        assert!(err.to_string().to_lowercase().contains("empty"));
    }

    #[test]
    fn variable_display_renders_reference_notation() {
        assert_eq!(Variable::new("tree").unwrap().to_string(), "?tree");
    }

    #[test]
    fn renamed_variable_display_includes_generation_suffix() {
        let renamed = Variable::with_generation(Symbol::new("tree").unwrap(), 17);
        assert_eq!(renamed.to_string(), "?tree#17");
    }

    // --- Term ---

    #[test]
    fn term_structural_equality_across_variants() {
        let a: Term = Constant::from(42_i64).into();
        let b: Term = Constant::from(42_i64).into();
        let c: Term = Variable::new("tree").unwrap().into();
        assert_eq!(a, b);
        assert_ne!(a, c);
    }

    #[test]
    fn term_display_delegates_to_payload() {
        let constant: Term = Constant::str("oak3").unwrap().into();
        let variable: Term = Variable::new("tree").unwrap().into();
        assert_eq!(constant.to_string(), "oak3");
        assert_eq!(variable.to_string(), "?tree");
    }
}

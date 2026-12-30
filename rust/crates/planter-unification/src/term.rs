//! The term model: symbols, constants, variables, and the flat `Term` union.
//!
//! Facts (a later task) are built from `Term` values but are themselves not `Term`s — flatness
//! is structural, so nested compounds are unrepresentable and no occurs check is ever needed.

use std::fmt;
use std::hash::{Hash, Hasher};
use std::sync::Arc;

/// The 25 code points with the Unicode `White_Space` property, as `docs/designs/planner.md`
/// ("Symbols") lists them. The list is fixed here, not read from the toolchain's Unicode table, so
/// the blank rule is the same in every implementation and every toolchain version.
const BLANK_CODE_POINTS: [char; 25] = [
    '\u{0009}', '\u{000A}', '\u{000B}', '\u{000C}', '\u{000D}', '\u{0020}', '\u{0085}', '\u{00A0}',
    '\u{1680}', '\u{2000}', '\u{2001}', '\u{2002}', '\u{2003}', '\u{2004}', '\u{2005}', '\u{2006}',
    '\u{2007}', '\u{2008}', '\u{2009}', '\u{200A}', '\u{2028}', '\u{2029}', '\u{202F}', '\u{205F}',
    '\u{3000}',
];

/// Whether `value` is blank: empty, or made only of code points on [`BLANK_CODE_POINTS`].
fn is_blank(value: &str) -> bool {
    value.chars().all(|c| BLANK_CODE_POINTS.contains(&c))
}

/// A validated, non-blank name, shared cheaply via `Arc<str>`.
///
/// `Symbol` backs functor names, string constants, and variable names. Construction is the only
/// place the blank rule (empty, or only Unicode `White_Space` code points) is checked; every
/// holder of a `Symbol` has a proof that rule held, so no consumer re-validates.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct Symbol(Arc<str>);

impl Symbol {
    /// Builds a `Symbol` from `value`.
    ///
    /// # Errors
    ///
    /// Returns [`TermError::EmptySymbol`] if `value` is empty or consists only of whitespace.
    pub fn new(value: &str) -> Result<Self, TermError> {
        if is_blank(value) {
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
/// would misclassify values on either side of a power of ten. Exact decimal ties — where the
/// value's exact expansion has one digit more than the shortest round-trip form and that digit is
/// 5 — are rounded to even to match .NET, rather than up as Rust's `{}` and `{:e}` do.
///
/// # Examples
///
/// ```
/// use std::fmt;
/// use planter_unification::fmt_double;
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
    let abs = value.abs();
    // Shortest round-trip digits and decimal exponent, e.g. "1.5e20" or "9.99e-5". `LowerExp`
    // always emits `<mantissa>e<integer>` for a finite non-zero f64 with no leading or trailing
    // zeros; the fallback below is unreachable and exists only so this function has no panic path.
    let Some((digits, exponent)) = shortest_digits(abs) else {
        return write!(f, "{value}");
    };
    let (digits, exponent) = round_tie_to_even(abs, digits, exponent);
    if value < 0.0 {
        write!(f, "-")?;
    }
    let (head, tail) = digits.split_at(1);
    if exponent >= 17 || exponent <= -5 {
        let sign = if exponent < 0 { '-' } else { '+' };
        let point = if tail.is_empty() { "" } else { "." };
        return write!(f, "{head}{point}{tail}E{sign}{:02}", exponent.abs());
    }
    // Plain decimal: place the point after `exponent + 1` digits, padding with zeros as needed.
    // This reproduces `{}` byte for byte for every non-tie value.
    if exponent < 0 {
        let zeros = usize::try_from(-exponent - 1).unwrap_or(0);
        write!(f, "0.{}{digits}", "0".repeat(zeros))
    } else {
        let point = usize::try_from(exponent).unwrap_or(0) + 1;
        if point < digits.len() {
            let (int, frac) = digits.split_at(point);
            write!(f, "{int}.{frac}")
        } else {
            write!(f, "{digits}{}", "0".repeat(point - digits.len()))
        }
    }
}

/// Rust's shortest round-trip digit string (no `.`, no leading or trailing zeros) and decimal
/// exponent for a finite, non-zero, non-negative `abs`, read from `LowerExp` output.
fn shortest_digits(abs: f64) -> Option<(String, i32)> {
    let sci = format!("{abs:e}");
    let (mantissa, exponent) = sci.split_once('e')?;
    let digits: String = mantissa.chars().filter(|c| *c != '.').collect();
    if digits.is_empty() || !digits.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    Some((digits, exponent.parse().ok()?))
}

/// Corrects Rust's round-half-up shortest digits to .NET's round-half-even on exact decimal
/// ties. A tie is when `abs` is exactly `(D * 10 ± 5) * 10^(exponent - n)` for the `n`-digit
/// `D` Rust produced; .NET then picks the even one of `D` and `D ∓ 1`. Non-ties (and anything
/// the exact integer arithmetic cannot settle) pass through unchanged.
fn round_tie_to_even(abs: f64, digits: String, exponent: i32) -> (String, i32) {
    let Some((even, exponent)) = even_tie_neighbour(abs, &digits, exponent) else {
        return (digits, exponent);
    };
    let mut corrected = even.to_string();
    let trimmed = corrected.trim_end_matches('0').len().max(1);
    corrected.truncate(trimmed);
    (corrected, exponent)
}

/// Returns the even `n`-digit neighbour (and the possibly carried exponent) when `abs` is an
/// exact tie that Rust resolved to the odd neighbour; `None` when there is nothing to correct.
fn even_tie_neighbour(abs: f64, digits: &str, exponent: i32) -> Option<(u128, i32)> {
    let n = digits.len();
    let d: u128 = digits.parse().ok()?;
    if d % 2 == 0 {
        // Rust's choice is already the even neighbour, tie or not.
        return None;
    }
    // Decompose `abs` into `m * 2^e` with `m` odd.
    let bits = abs.to_bits();
    let fraction = bits & ((1_u64 << 52) - 1);
    let biased = i32::try_from((bits >> 52) & 0x7ff).ok()?;
    let (mantissa, e) = if biased == 0 {
        (fraction, -1074)
    } else {
        (fraction | (1_u64 << 52), biased - 1075)
    };
    if mantissa == 0 {
        return None;
    }
    let shift = i32::try_from(mantissa.trailing_zeros()).ok()?;
    let mantissa = u128::from(mantissa >> shift);
    let e = e + shift;
    if e >= 0 {
        // An integer: no fractional 5 to tie on.
        return None;
    }
    // `abs = mantissa / 2^k` exactly, with exactly `k` decimal fraction digits. A midpoint
    // `mid * 10^(exponent - n)` has `n - exponent` fraction digits; the counts must agree.
    let k = -e;
    if k > 40 || i32::try_from(n).ok()? - exponent != k {
        return None;
    }
    let scaled = mantissa.checked_mul(5_u128.checked_pow(u32::try_from(k).ok()?)?)?;
    let ten_d = d.checked_mul(10)?;
    let (even, exponent) = if scaled == ten_d.checked_sub(5)? {
        // Rust rounded up from the midpoint; the even neighbour is one below.
        let even = d.checked_sub(1)?;
        if even < 10_u128.checked_pow(u32::try_from(n).ok()? - 1)? {
            return None;
        }
        (even, exponent)
    } else if scaled == ten_d.checked_add(5)? {
        // Rust rounded down from the midpoint; the even neighbour is one above.
        let even = d.checked_add(1)?;
        if even == 10_u128.checked_pow(u32::try_from(n).ok()?)? {
            (1, exponent.checked_add(1)?)
        } else {
            (even, exponent)
        }
    } else {
        return None;
    };
    // The midpoint test is necessary but not sufficient: at a binade boundary the ULP below is
    // half the ULP above, so the decimal midpoint can sit exactly on `abs` while the even
    // neighbour parses to the double just below. Only a candidate that round-trips is a real
    // tie for .NET to break; Rust's own digits always round-trip.
    let even_digits = even.to_string();
    let scale = exponent.checked_sub(i32::try_from(even_digits.len()).ok()? - 1)?;
    let parsed: f64 = format!("{even_digits}e{scale}").parse().ok()?;
    (parsed.to_bits() == abs.to_bits()).then_some((even, exponent))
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
    /// use planter_unification::term::{Constant, FiniteDouble};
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
    /// Returns [`TermError::EmptySymbol`] if `name` is empty or whitespace-only, and
    /// [`TermError::LeadingVariableMarker`] if its first code point is `?` (the `?` is notation
    /// added when a variable is rendered, never part of its name; a `?` later in the name is
    /// allowed).
    pub fn new(name: &str) -> Result<Self, TermError> {
        if name.starts_with('?') {
            return Err(TermError::LeadingVariableMarker {
                name: name.to_string(),
            });
        }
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
    /// A variable name began with `?`. The `?` is notation added when a variable is rendered, so
    /// it is never part of a name.
    LeadingVariableMarker {
        /// The rejected name, verbatim.
        name: String,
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
            Self::LeadingVariableMarker { name } => write!(
                f,
                "variable name must not begin with '?' (the marker is added when a variable is rendered), got {name:?}"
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

    /// The 25 `White_Space` code points, written out independently of `BLANK_CODE_POINTS`.
    const PLANNER_MD_LIST: [u32; 25] = [
        0x0009, 0x000A, 0x000B, 0x000C, 0x000D, 0x0020, 0x0085, 0x00A0, 0x1680, 0x2000, 0x2001,
        0x2002, 0x2003, 0x2004, 0x2005, 0x2006, 0x2007, 0x2008, 0x2009, 0x200A, 0x2028, 0x2029,
        0x202F, 0x205F, 0x3000,
    ];

    #[test]
    fn blank_test_agrees_with_the_fixed_list_of_25_code_points() {
        for code in 0..=0x10_FFFF_u32 {
            let Some(c) = char::from_u32(code) else {
                continue;
            };
            let expected_blank = PLANNER_MD_LIST.contains(&code);
            assert_eq!(
                is_blank(&c.to_string()),
                expected_blank,
                "U+{code:04X} disagrees with the list"
            );
            assert_eq!(
                Symbol::new(&c.to_string()).is_err(),
                expected_blank,
                "Symbol::new on U+{code:04X} disagrees with the list"
            );
        }
        assert_eq!(BLANK_CODE_POINTS.len(), PLANNER_MD_LIST.len());
    }

    #[test]
    fn blank_test_accepts_control_character_without_white_space_property() {
        assert!(Symbol::new("\u{001C}").is_ok());
        assert!(Constant::str("\u{001C}").is_ok());
    }

    #[test]
    fn blank_test_rejects_mixed_whitespace_only_values() {
        assert!(is_blank(""));
        assert!(is_blank(" \t\r\n\u{00A0}\u{3000}"));
        assert!(!is_blank(" a "));
    }

    #[test]
    fn string_constant_rejects_empty_whitespace_only_and_no_break_space() {
        for value in ["", "   ", "\t", "\n", "\r\n", " \t\n ", "\u{00A0}"] {
            assert!(
                matches!(
                    Constant::str(value),
                    Err(TermError::EmptySymbol { value: ref v }) if v == value
                ),
                "{value:?} should be rejected"
            );
        }
    }

    #[test]
    fn string_constant_keeps_value_with_text_exactly_as_given() {
        for value in ["Old Tom", "  Old Tom  ", " x"] {
            let constant = Constant::str(value).unwrap();
            assert_eq!(constant.to_string(), value);
        }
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
    // The tie rows are written as their exact decimal expansions (which is what makes them
    // ties); clippy would rather see the shortest round-trip form, which hides the point.
    #[allow(clippy::excessive_precision)]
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
            // Exact decimal ties: the shortest round-trip form drops one digit from the exact
            // expansion and that digit is 5. .NET rounds to even; Rust's `{}` rounds up.
            (1_750_923_475_895.156_25, "1750923475895.1562"),
            (-1_750_923_475_895.156_25, "-1750923475895.1562"),
            (209_501_324_577_037.125, "209501324577037.12"),
            (34_621_547_989_664.562_5, "34621547989664.562"),
            // A tie whose even neighbour is the rounded-up one (…16.875 -> …16.88).
            (239_151_396_479_516.875, "239151396479516.88"),
            // A binade boundary: the decimal midpoint test alone would call this a tie, but the
            // "even" neighbour does not round-trip (the ULP below is half the ULP above), so
            // Rust's digits stand.
            (2_f64.powi(-24), "5.960464477539063E-08"),
            (-(2_f64.powi(-24)), "-5.960464477539063E-08"),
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
    fn name_with_leading_marker_rejected_with_its_own_error() {
        let err = Variable::new("?tree").unwrap_err();
        assert_eq!(
            err,
            TermError::LeadingVariableMarker {
                name: "?tree".to_string()
            }
        );
        assert_ne!(err, Variable::new("").unwrap_err());
        assert!(err.to_string().contains('?'));
    }

    #[test]
    fn name_with_marker_after_first_code_point_accepted() {
        let variable = Variable::new("is?done").unwrap();
        assert_eq!(variable.name(), "is?done");
        assert_eq!(variable.to_string(), "?is?done");
    }

    #[test]
    fn name_without_marker_accepted_and_renders_with_one() {
        let variable = Variable::new("tree").unwrap();
        assert_eq!(variable.name(), "tree");
        assert_eq!(variable.to_string(), "?tree");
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

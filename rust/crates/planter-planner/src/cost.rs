//! Validated action costs: finite and non-negative by construction.
//!
//! An invalid cost cannot exist as a value — [`Cost::new`] is the only constructor, and it
//! applies the same rule everywhere a `Cost` is minted, so a bad static cost fails at schema
//! definition and a host cost function that computes a negative amount fails at the earliest
//! detectable point (see [`crate::schema::ActionCost`]).

use std::fmt;

use planter_unification::fmt_double;

/// A validated cost amount: always finite and non-negative.
///
/// `Cost` is `Copy` — it is a single validated `f64`, cheap to pass by value everywhere the A*
/// search threads costs through. Ordering and hashing are defined via [`f64::total_cmp`] /
/// `to_bits`, which is sound *because* construction has already ruled out `NaN`: `total_cmp`'s
/// total order over the full `f64` bit pattern coincides with the numeric order on the finite,
/// non-negative values `Cost` can actually hold. Construction also normalizes `-0.0` to `0.0` —
/// `total_cmp`/`to_bits` distinguish the two zero bit patterns even though `-0.0 >= 0.0` and
/// `-0.0 == 0.0` numerically, so without normalization a cost computed as, say, `x - x` could
/// mint a value that never compares equal to [`Cost::ZERO`]. Normalizing at construction is what
/// keeps every held `Cost` bit-identical whenever it's numerically zero.
#[derive(Clone, Copy, Debug)]
pub struct Cost(f64);

impl Cost {
    /// The zero cost.
    pub const ZERO: Self = Self(0.0);

    /// Constructs a validated cost.
    ///
    /// # Errors
    ///
    /// Returns [`CostError::Invalid`] if `value` is `NaN`, infinite, or negative.
    pub fn new(value: f64) -> Result<Self, CostError> {
        if value.is_finite() && value >= 0.0 {
            // Normalize `-0.0` to `0.0`: both compare and format as zero numerically, but
            // `total_cmp`/`to_bits` (which `Ord`/`Hash` are built on) distinguish the two zero
            // bit patterns — see the type documentation.
            let normalized = if value == 0.0 { 0.0 } else { value };
            Ok(Self(normalized))
        } else {
            Err(CostError::Invalid { value })
        }
    }

    /// The cost amount. Always finite and non-negative.
    #[must_use]
    pub fn value(self) -> f64 {
        self.0
    }
}

impl PartialEq for Cost {
    fn eq(&self, other: &Self) -> bool {
        self.0.total_cmp(&other.0) == std::cmp::Ordering::Equal
    }
}

impl Eq for Cost {}

impl PartialOrd for Cost {
    fn partial_cmp(&self, other: &Self) -> Option<std::cmp::Ordering> {
        Some(self.cmp(other))
    }
}

impl Ord for Cost {
    fn cmp(&self, other: &Self) -> std::cmp::Ordering {
        self.0.total_cmp(&other.0)
    }
}

impl std::hash::Hash for Cost {
    fn hash<H: std::hash::Hasher>(&self, state: &mut H) {
        self.0.to_bits().hash(state);
    }
}

impl fmt::Display for Cost {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        fmt_double(self.0, f)
    }
}

/// Adds two costs.
///
/// Two valid `Cost` values are always finite and non-negative, so their sum can only fail to be
/// a valid cost in one way: overflowing to positive infinity (this can only happen with inputs
/// near `f64::MAX`, which no realistic action or plan cost approaches). C#'s planner sums raw
/// `double`s and re-validates the total through `Cost`'s constructor at the end (see
/// `dotnet/src/Planter/Planning/Planner.cs`), which throws on that overflow; `Add` mirrors that by
/// panicking rather than silently producing an out-of-invariant `Cost` or complicating every call
/// site with a `Result`.
///
/// # Panics
///
/// Panics if `self.value() + rhs.value()` overflows to infinity.
impl std::ops::Add for Cost {
    type Output = Self;

    fn add(self, rhs: Self) -> Self::Output {
        Self::new(self.0 + rhs.0).expect("summing two valid costs overflowed to infinity")
    }
}

/// Construction-contract violation for [`Cost`].
#[derive(Clone, Copy, Debug, PartialEq)]
#[non_exhaustive]
pub enum CostError {
    /// The value was `NaN`, infinite, or negative.
    Invalid {
        /// The rejected value.
        value: f64,
    },
}

impl fmt::Display for CostError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Invalid { value } => {
                write!(f, "cost value must be finite and non-negative; got '")?;
                fmt_double(*value, f)?;
                write!(f, "'")
            }
        }
    }
}

impl std::error::Error for CostError {}

#[cfg(test)]
#[allow(clippy::float_cmp)] // exact round-tripping of the constructed value is the point here.
mod tests {
    use super::*;

    // --- validation ---

    #[test]
    fn new_rejects_negative() {
        let err = Cost::new(-1.0).unwrap_err();
        assert_eq!(err, CostError::Invalid { value: -1.0 });
        let message = err.to_string();
        assert!(message.contains("finite"));
        assert!(message.contains("non-negative"));
        assert!(message.contains("-1"));
    }

    #[test]
    fn new_rejects_small_negative() {
        assert!(Cost::new(-0.0001).is_err());
    }

    #[test]
    fn new_rejects_negative_infinity() {
        assert!(Cost::new(f64::NEG_INFINITY).is_err());
    }

    #[test]
    fn new_rejects_positive_infinity() {
        assert!(Cost::new(f64::INFINITY).is_err());
    }

    #[test]
    fn new_rejects_nan() {
        assert!(Cost::new(f64::NAN).is_err());
    }

    #[test]
    fn new_accepts_zero() {
        assert_eq!(Cost::new(0.0).unwrap().value(), 0.0);
    }

    #[test]
    fn new_accepts_positive_values() {
        for value in [0.0, 1.0, 4.5, 1000.0] {
            assert_eq!(Cost::new(value).unwrap().value(), value);
        }
    }

    // --- ZERO ---

    #[test]
    fn zero_constant_is_zero_valued() {
        assert_eq!(Cost::ZERO.value(), 0.0);
        assert_eq!(Cost::ZERO, Cost::new(0.0).unwrap());
    }

    // --- ordering ---

    #[test]
    fn ordering_follows_numeric_order() {
        let low = Cost::new(1.0).unwrap();
        let high = Cost::new(4.5).unwrap();

        assert!(low < high);
        assert_eq!(low.cmp(&high), std::cmp::Ordering::Less);
    }

    #[test]
    fn ordering_is_total_across_a_sorted_list() {
        let mut costs = vec![
            Cost::new(4.5).unwrap(),
            Cost::new(0.0).unwrap(),
            Cost::new(1000.0).unwrap(),
            Cost::new(1.0).unwrap(),
        ];
        costs.sort();

        assert_eq!(
            costs,
            vec![
                Cost::new(0.0).unwrap(),
                Cost::new(1.0).unwrap(),
                Cost::new(4.5).unwrap(),
                Cost::new(1000.0).unwrap(),
            ]
        );
    }

    // --- Add ---

    #[test]
    fn add_sums_two_costs() {
        let a = Cost::new(4.0).unwrap();
        let b = Cost::new(3.0).unwrap();

        assert_eq!(a + b, Cost::new(7.0).unwrap());
    }

    #[test]
    fn add_zero_is_identity() {
        let a = Cost::new(4.0).unwrap();

        assert_eq!(a + Cost::ZERO, a);
    }

    #[test]
    #[should_panic(expected = "overflowed to infinity")]
    fn add_overflow_to_infinity_panics() {
        let huge = Cost::new(f64::MAX).unwrap();
        let _ = huge + huge;
    }

    // --- negative-zero normalization ---

    #[test]
    fn new_normalizes_negative_zero() {
        use std::collections::hash_map::DefaultHasher;
        use std::hash::{Hash, Hasher};

        let negative_zero = Cost::new(-0.0).unwrap();

        assert_eq!(negative_zero, Cost::ZERO);
        assert_eq!(negative_zero.cmp(&Cost::ZERO), std::cmp::Ordering::Equal);

        let mut hasher_a = DefaultHasher::new();
        negative_zero.hash(&mut hasher_a);
        let mut hasher_b = DefaultHasher::new();
        Cost::ZERO.hash(&mut hasher_b);
        assert_eq!(hasher_a.finish(), hasher_b.finish());

        assert_eq!(negative_zero.to_string(), "0");
    }

    // --- Eq / Hash consistency ---

    #[test]
    fn same_value_are_equal_with_same_hash() {
        use std::collections::hash_map::DefaultHasher;
        use std::hash::{Hash, Hasher};

        let a = Cost::new(4.5).unwrap();
        let b = Cost::new(4.5).unwrap();

        assert_eq!(a, b);

        let mut hasher_a = DefaultHasher::new();
        a.hash(&mut hasher_a);
        let mut hasher_b = DefaultHasher::new();
        b.hash(&mut hasher_b);
        assert_eq!(hasher_a.finish(), hasher_b.finish());
    }

    #[test]
    fn display_renders_the_value() {
        assert_eq!(Cost::new(4.5).unwrap().to_string(), "4.5");
    }

    // --- rendering parity with .NET (routes through `fmt_double`) ---

    #[test]
    fn display_renders_values_in_dotnet_form() {
        for (value, expected) in [(7.0, "7"), (1e17, "1E+17")] {
            assert_eq!(Cost::new(value).unwrap().to_string(), expected);
        }
    }

    #[test]
    fn invalid_error_message_renders_rejected_value_in_dotnet_form() {
        for (value, expected) in [(-1.0, "-1"), (f64::NAN, "NaN"), (f64::INFINITY, "Infinity")] {
            assert_eq!(
                Cost::new(value).unwrap_err().to_string(),
                format!("cost value must be finite and non-negative; got '{expected}'")
            );
        }
    }
}

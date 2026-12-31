//! The `nodesExpanded` invariance check (`corpus/FORMAT.md`, "The `nodesExpanded` expectation" /
//! "Optional node-count pin"): the eleven candidate orderings a pinned scenario's node count must
//! agree under, and the comparison-and-message logic used to check them.
//!
//! Two pieces here have no production equivalent this test code can reuse, by design-doc
//! instruction (`openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/design.md`, "The `nodesExpanded` expectation"):
//!
//! - the canonical fact order (`docs/designs/planner.md`, "The Canonical Condition Order") is
//!   `src`-private (`compare_conditions` in `rust/crates/planter-planner/src/planner.rs`), so
//!   [`compare_canonical`] below is a from-scratch, ground-fact-only port — no `Variable` arm is
//!   needed because a [`GroundFact`]'s arguments are always [`Constant`]s;
//! - the seeded-shuffle derivation is defined only in `corpus/FORMAT.md` prose, ported here
//!   constant-by-constant and mirrored identically in
//!   `dotnet/tests/Planter.ScenarioTests/OrderingInvariance.cs`.

use std::cmp::Ordering;
use std::collections::HashMap;

use planter_fact_store::{CandidateOrdering, State};
use planter_unification::{Constant, GroundFact};

// ============================================================================
// The canonical fact order (docs/designs/planner.md, "The Canonical Condition Order")
// ============================================================================

/// Orders two ground facts: functor by Unicode scalar value, then arity ascending, then arguments
/// left to right by kind-then-value (string, long, double, boolean — the term model's own variant
/// order), with `-0.0` comparing equal to `0.0`. Two facts that compare equal under this order are
/// structurally identical (`GroundFact`'s own `Eq`).
#[must_use]
pub fn compare_canonical(a: &GroundFact, b: &GroundFact) -> Ordering {
    compare_code_point(a.functor(), b.functor())
        .then_with(|| a.arity().cmp(&b.arity()))
        .then_with(|| {
            a.args()
                .iter()
                .zip(b.args())
                .map(|(x, y)| compare_constants(x, y))
                .find(|ordering| *ordering != Ordering::Equal)
                .unwrap_or(Ordering::Equal)
        })
}

fn compare_constants(a: &Constant, b: &Constant) -> Ordering {
    variant_rank(a)
        .cmp(&variant_rank(b))
        .then_with(|| match (a, b) {
            (Constant::Str(x), Constant::Str(y)) => compare_code_point(x, y),
            (Constant::Long(x), Constant::Long(y)) => x.cmp(y),
            (Constant::Double(x), Constant::Double(y)) => {
                normalize_zero(x.get()).total_cmp(&normalize_zero(y.get()))
            }
            (Constant::Bool(x), Constant::Bool(y)) => x.cmp(y),
            _ => unreachable!("variant_rank agreed above, so the mismatched arms above are dead"),
        })
}

fn variant_rank(constant: &Constant) -> u8 {
    match constant {
        Constant::Str(_) => 0,
        Constant::Long(_) => 1,
        Constant::Double(_) => 2,
        Constant::Bool(_) => 3,
    }
}

// -0.0 and 0.0 must compare equal (docs/designs/planner.md, "The Canonical Condition Order").
// `FiniteDouble` already normalizes -0.0 to 0.0 at construction, so this is redundant defense
// mirroring the .NET port (whose `DoubleConstant` does not normalize) rather than a real gap here.
fn normalize_zero(value: f64) -> f64 {
    if value == 0.0 { 0.0 } else { value }
}

/// Compares two strings by Unicode scalar value, not byte order — for any `&str` this coincides
/// with byte-wise (UTF-8) comparison, since UTF-8's byte order agrees with scalar-value order by
/// construction; spelled explicitly via `chars()` to mirror the .NET port's `EnumerateRunes`
/// call site rather than relying on that coincidence silently.
fn compare_code_point(a: &str, b: &str) -> Ordering {
    a.chars().cmp(b.chars())
}

// ============================================================================
// The seeded-shuffle derivation (corpus/FORMAT.md, "The eight shuffles are part of the shared
// contract")
// ============================================================================

const FNV_OFFSET_BASIS: u64 = 0xCBF2_9CE4_8422_2325;
const FNV_PRIME: u64 = 0x0000_0100_0000_01B3;
const GOLDEN_GAMMA: u64 = 0x9E37_79B9_7F4A_7C15;
const XORSHIFT_MULTIPLIER: u64 = 0x2545_F491_4F6C_DD1D;

/// FNV-1a-64 over `bytes`.
#[must_use]
pub fn fnv1a64(bytes: &[u8]) -> u64 {
    bytes.iter().fold(FNV_OFFSET_BASIS, |hash, &byte| {
        (hash ^ u64::from(byte)).wrapping_mul(FNV_PRIME)
    })
}

/// The seed for shuffle `shuffle_index` (`0..8`) of a scenario named `name`.
#[must_use]
pub fn shuffle_seed(name: &str, shuffle_index: u64) -> u64 {
    let s0 = fnv1a64(name.as_bytes());
    let seed = s0 ^ (shuffle_index + 1).wrapping_mul(GOLDEN_GAMMA);
    replace_zero_seed(seed)
}

/// xorshift64\* has `0` as a fixed point; the golden-ratio constant is an arbitrary nonzero
/// replacement, per `corpus/FORMAT.md`. Factored out from [`shuffle_seed`] so the replacement
/// rule is directly testable against a raw seed of `0`, independent of any `(name, index)` pair
/// that happens to hash to zero.
#[must_use]
pub fn replace_zero_seed(seed: u64) -> u64 {
    if seed == 0 { GOLDEN_GAMMA } else { seed }
}

/// One xorshift64* step: advances `state` in place and returns that step's output.
fn xorshift64star_next(state: &mut u64) -> u64 {
    let mut x = *state;
    x ^= x >> 12;
    x ^= x << 25;
    x ^= x >> 27;
    *state = x;
    x.wrapping_mul(XORSHIFT_MULTIPLIER)
}

/// A Fisher–Yates walk from the end over `len` elements, seeded by `seed`: `result[j]` is the
/// original index now sitting at position `j`.
#[must_use]
pub fn fisher_yates_permutation(seed: u64, len: usize) -> Vec<usize> {
    let mut permutation: Vec<usize> = (0..len).collect();
    let mut state = seed;
    for j in (1..len).rev() {
        let draw = xorshift64star_next(&mut state) % (u64::try_from(j).unwrap_or(u64::MAX) + 1);
        permutation.swap(j, usize::try_from(draw).unwrap_or(0));
    }
    permutation
}

// ============================================================================
// The eleven orderings, and the invariance check
// ============================================================================

/// One of the eleven orderings a `nodesExpanded` pin is checked under.
pub struct OrderingCase {
    /// A human-readable label naming the ordering, used in failure messages
    /// (`corpus/FORMAT.md`, "Ordering-sensitive pin rejected").
    pub label: String,
    /// `None` for "default" (the state's own enumeration order); `Some` otherwise.
    pub ordering: Option<CandidateOrdering>,
    /// The permuted fact list, present only for a shuffle case, so a failure message can print it
    /// (`corpus/FORMAT.md`, "A failing shuffle is reproducible in both languages").
    pub permutation: Option<Vec<GroundFact>>,
}

/// Builds the eleven `OrderingCase`s a `nodesExpanded` pin on a scenario named `scenario_name`,
/// over `initial_state`, is checked under: the default, the canonical order ascending, that order
/// reversed, and eight seeded shuffles.
#[must_use]
pub fn ordering_cases(initial_state: &State, scenario_name: &str) -> Vec<OrderingCase> {
    let mut canonical: Vec<GroundFact> = initial_state.facts().cloned().collect();
    canonical.sort_by(compare_canonical);

    let mut cases = Vec::with_capacity(11);

    cases.push(OrderingCase {
        label: "default".to_string(),
        ordering: None,
        permutation: None,
    });

    cases.push(OrderingCase {
        label: "canonical order ascending".to_string(),
        ordering: Some(CandidateOrdering::new(compare_canonical)),
        permutation: None,
    });

    cases.push(OrderingCase {
        label: "canonical order reversed".to_string(),
        ordering: Some(CandidateOrdering::new(|a, b| {
            compare_canonical(a, b).reverse()
        })),
        permutation: None,
    });

    for shuffle_index in 0..8u64 {
        let seed = shuffle_seed(scenario_name, shuffle_index);
        let permutation_indices = fisher_yates_permutation(seed, canonical.len());
        let shuffled: Vec<GroundFact> = permutation_indices
            .iter()
            .map(|&index| canonical[index].clone())
            .collect();

        let position: HashMap<GroundFact, usize> = shuffled
            .iter()
            .cloned()
            .enumerate()
            .map(|(position, fact)| (fact, position))
            .collect();

        cases.push(OrderingCase {
            label: format!("shuffle {shuffle_index}"),
            ordering: Some(CandidateOrdering::new(
                move |a: &GroundFact, b: &GroundFact| {
                    position
                        .get(a)
                        .copied()
                        .unwrap_or(usize::MAX)
                        .cmp(&position.get(b).copied().unwrap_or(usize::MAX))
                },
            )),
            permutation: Some(shuffled),
        });
    }

    cases
}

/// Builds the failure message for a `nodesExpanded` pin that disagreed under `case_label`: names
/// the ordering, and for a shuffle (`permutation` present) prints the permutation
/// (`corpus/FORMAT.md`, "Ordering-sensitive pin rejected" / "A failing shuffle is reproducible in
/// both languages").
#[must_use]
pub fn nodes_expanded_mismatch_message(
    scenario_label: &str,
    expected: u64,
    case_label: &str,
    actual: u64,
    permutation: Option<&[GroundFact]>,
) -> String {
    let base = format!(
        "scenario '{scenario_label}': expected nodesExpanded {expected} under every ordering, \
         but ordering '{case_label}' reported {actual}."
    );
    match permutation {
        Some(facts) => format!(
            "{base} permutation: [{}]",
            facts
                .iter()
                .map(ToString::to_string)
                .collect::<Vec<_>>()
                .join(", ")
        ),
        None => base,
    }
}

/// Checks `expected` against every case in `cases`, measuring each via `measure`. Returns the
/// first mismatch as an `Err`, or `Ok(())` if every case agrees. Factored out from the real
/// planner-driving loop in `corpus_runner.rs` so the comparison-and-message logic is unit
/// testable against fabricated per-ordering counts, without a real planner call.
///
/// # Errors
///
/// Returns [`nodes_expanded_mismatch_message`]'s output for the first ordering whose measured
/// count disagrees with `expected`.
pub fn check_all_orderings<F>(
    scenario_label: &str,
    expected: u64,
    cases: &[OrderingCase],
    mut measure: F,
) -> Result<(), String>
where
    F: FnMut(&OrderingCase) -> u64,
{
    for case in cases {
        let actual = measure(case);
        if actual != expected {
            return Err(nodes_expanded_mismatch_message(
                scenario_label,
                expected,
                &case.label,
                actual,
                case.permutation.as_deref(),
            ));
        }
    }
    Ok(())
}

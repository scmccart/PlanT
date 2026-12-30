//! Task 16, Task 2: unit tests for the `nodesExpanded` invariance-checking machinery
//! (`rust/crates/planter-planner/tests/corpus/ordering.rs`), independent of the real corpus and the
//! real planner:
//!
//! - the shared shuffle derivation produces a fixed, hard-coded permutation — the same literal
//!   vector `dotnet/tests/Planter.ScenarioTests/OrderingInvarianceTests.cs` asserts, so the shared
//!   derivation is checked, not assumed (`corpus/FORMAT.md`, "The eight shuffles are part of the
//!   shared contract");
//! - a count differing under one ordering fails [`corpus::ordering::check_all_orderings`], naming
//!   that ordering in the message (`corpus/FORMAT.md`, "Ordering-sensitive pin rejected"), and for
//!   a shuffle, the message also names the index and prints the permutation
//!   (`corpus/FORMAT.md`, "A failing shuffle is reproducible in both languages").

#[path = "corpus/mod.rs"]
mod corpus;

use corpus::ordering::{
    check_all_orderings, fisher_yates_permutation, ordering_cases, replace_zero_seed, shuffle_seed,
};
use planter_fact_store::State;
use planter_unification::GroundFact;

/// The shared cross-language test vector: shuffle index 0 for a scenario named
/// `"firewood-basic"` over 3 facts. Computed once from the constant-by-constant derivation in
/// `corpus/FORMAT.md` and hard-coded here and in the .NET mirror — a change to either language's
/// implementation that silently diverges from the shared derivation fails one of the two tests.
///
/// A 3-element permutation alone does not pin the xorshift64* output multiplier: at `n = 3` the
/// draw is reduced mod 3, and several wrong multipliers (including a one-bit-flipped
/// `0x2545F4914F6CDD1E`, and even the golden-ratio constant itself) alias to the same `[2, 0, 1]`
/// by coincidence. The seed and the 16-element permutation below do pin it — verified by deriving
/// both independently in Python from `corpus/FORMAT.md`'s prose before writing this assertion.
#[test]
fn shuffle_derivation_matches_hard_coded_vector_for_firewood_basic_shuffle_0() {
    let seed = shuffle_seed("firewood-basic", 0);
    let permutation = fisher_yates_permutation(seed, 3);

    assert_eq!(
        permutation,
        vec![2, 0, 1],
        "the shuffle derivation must reproduce the shared hard-coded vector; got {permutation:?}"
    );
}

/// The exact `u64` seed for `shuffle_seed("firewood-basic", 0)`, plus a 16-element permutation
/// from that seed — long enough that the xorshift64* output multiplier is actually pinned, unlike
/// the 3-element case above.
#[test]
fn shuffle_derivation_matches_hard_coded_seed_and_16_element_permutation_for_firewood_basic_shuffle_0()
 {
    let seed = shuffle_seed("firewood-basic", 0);
    assert_eq!(
        seed, 0x7e71_5caf_e127_5e26,
        "the shuffle seed for ('firewood-basic', 0) must match the shared hard-coded value"
    );

    let permutation = fisher_yates_permutation(seed, 16);
    assert_eq!(
        permutation,
        vec![4, 9, 8, 7, 15, 11, 14, 6, 13, 3, 1, 5, 0, 2, 12, 10],
        "the 16-element permutation for this seed must reproduce the shared hard-coded vector; \
         got {permutation:?}"
    );
}

/// The zero-seed replacement rule (`corpus/FORMAT.md`: xorshift64* has `0` as a fixed point):
/// a raw seed of `0` is replaced by the golden-ratio constant `0x9E3779B97F4A7C15`, and the
/// resulting 16-element permutation is the identical literal vector asserted in the .NET mirror.
#[test]
fn replace_zero_seed_replaces_a_raw_zero_seed_and_produces_hard_coded_permutation() {
    let seed = replace_zero_seed(0);
    assert_eq!(
        seed, 0x9E37_79B9_7F4A_7C15,
        "a raw zero seed must be replaced by the golden-ratio constant"
    );

    let permutation = fisher_yates_permutation(seed, 16);
    assert_eq!(
        permutation,
        vec![3, 8, 14, 6, 1, 15, 12, 4, 9, 11, 7, 5, 13, 0, 2, 10],
        "the 16-element permutation for the replaced seed must reproduce the shared hard-coded \
         vector; got {permutation:?}"
    );
}

fn fact(functor: &str) -> GroundFact {
    GroundFact::new(functor, []).unwrap()
}

#[test]
fn a_count_differing_under_a_fixed_ordering_fails_naming_that_ordering() {
    let state = State::from_facts(vec![fact("a"), fact("b"), fact("c")]);
    let cases = ordering_cases(&state, "count-differs-under-reversed");

    // Every case reports the expected count except "canonical order reversed", which reports one
    // more — the kind of genuine ordering-sensitivity `corpus/FORMAT.md`'s invariance check exists
    // to catch.
    let result = check_all_orderings("my-scenario", 5, &cases, |case| {
        if case.label == "canonical order reversed" {
            6
        } else {
            5
        }
    });

    let message = result.expect_err("expected the invariance check to fail");
    assert!(
        message.contains("canonical order reversed"),
        "expected the failure message to name the disagreeing ordering, got: {message}"
    );
    assert!(
        message.contains('5') && message.contains('6'),
        "expected the failure message to report both the expected and actual counts, got: {message}"
    );
}

#[test]
fn a_count_differing_under_a_shuffle_names_the_index_and_prints_the_permutation() {
    let state = State::from_facts(vec![fact("a"), fact("b"), fact("c")]);
    let cases = ordering_cases(&state, "count-differs-under-shuffle-3");

    let result = check_all_orderings("my-scenario", 5, &cases, |case| {
        if case.label == "shuffle 3" { 9 } else { 5 }
    });

    let message = result.expect_err("expected the invariance check to fail");
    assert!(
        message.contains("shuffle 3"),
        "expected the failure message to name the shuffle index, got: {message}"
    );
    assert!(
        message.contains("permutation:"),
        "expected the failure message to print the permutation for a shuffle mismatch, got: {message}"
    );
}

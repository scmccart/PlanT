//! Convention test: every public type of `planter-unification` is `Send + Sync`. Per the design's
//! cross-cutting conventions ("Everything is `Send + Sync`; a static assertion test pins it."),
//! this is the Rust analog of the C# reference's thread-safety expectations for immutable value
//! types.
//!
//! The assertion is purely at compile time — `assert_send_sync::<T>()` never runs, it just forces
//! the compiler to check `T: Send + Sync` for every listed type. A regression (e.g. a future
//! field that is `Rc<_>` instead of `Arc<_>`) fails the build, not a runtime assertion.

use planter_unification::{
    Constant, Fact, GroundFact, Renaming, Substitution, Symbol, Term, TermError, Variable,
};

fn assert_send_sync<T: Send + Sync>() {}

#[test]
fn every_public_type_is_send_and_sync() {
    assert_send_sync::<Symbol>();
    assert_send_sync::<Constant>();
    assert_send_sync::<Variable>();
    assert_send_sync::<Term>();
    assert_send_sync::<TermError>();
    assert_send_sync::<Fact>();
    assert_send_sync::<GroundFact>();
    assert_send_sync::<Substitution>();
    assert_send_sync::<Renaming>();
}

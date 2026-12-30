//! The result of a single state query.

use planter_unification::{GroundFact, Substitution};

/// One match yielded by [`State::matches`](crate::State::matches): the ground fact that matched
/// the query pattern, together with the substitution extended with whatever bindings the match
/// produced.
///
/// The substitution passed into `matches` is never mutated; each yielded `QueryMatch` carries
/// its own independently extended `bindings`, which is what lets a caller thread one query's
/// result into the next as a conjunctive condition.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QueryMatch {
    /// The fact from the state that matched the pattern.
    pub fact: GroundFact,
    /// The substitution, extended with the bindings this match produced.
    pub bindings: Substitution,
}

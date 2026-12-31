//! Lowering: a syntax tree with no syntax error becomes the values the semantic phase consumes.

use planter_planner::{Goal, Limit, OperatorSchema, UnboundNumericVariable};
use planter_unification::{GroundFact, Symbol};

use super::tree::{Clause, GoalValue, SyntaxTree};
use crate::error::{LoadError, Position};

/// A limit clause's limit and the position of its word `limit`, where registration errors point.
pub(crate) struct LoweredLimit {
    pub(crate) limit: Limit,
    pub(crate) position: Position,
}

/// An operator clause's schema and the position of its name, where registration errors point.
pub(crate) struct LoweredOperator {
    pub(crate) schema: OperatorSchema,
    pub(crate) name_position: Position,
}

/// A goal clause and the position of its name, or of its `?-` when it is anonymous.
pub(crate) struct LoweredGoal {
    pub(crate) name: Option<Symbol>,
    pub(crate) goal: Result<Goal, UnboundNumericVariable>,
    pub(crate) position: Position,
}

/// Everything a syntactically valid text holds, each kind in clause order.
#[derive(Default)]
pub(crate) struct ParsedText {
    pub(crate) facts: Vec<GroundFact>,
    pub(crate) limits: Vec<LoweredLimit>,
    pub(crate) operators: Vec<LoweredOperator>,
    pub(crate) goals: Vec<LoweredGoal>,
}

/// The values of `tree`, or the first error any of its clauses records.
///
/// A clause without an error already holds its values, built in the order the grammar checks
/// them, so lowering only collects them: the one way it fails is the tree's first syntax error.
pub(crate) fn lower(tree: SyntaxTree) -> Result<ParsedText, LoadError> {
    let mut parsed = ParsedText::default();
    for clause in tree.clauses {
        match clause {
            Clause::Fact(clause) => parsed.facts.push(clause.value?),
            Clause::Limit(clause) => parsed.limits.push(LoweredLimit {
                limit: clause.value?,
                position: clause.keyword.start(),
            }),
            Clause::Operator(clause) => {
                let schema = clause.value?;
                let name_position = clause
                    .name
                    .map_or(clause.keyword.start(), |name| name.span.start());
                parsed.operators.push(LoweredOperator {
                    schema,
                    name_position,
                });
            }
            Clause::Goal(clause) => {
                let GoalValue { name, goal } = clause.value?;
                let position = clause
                    .name
                    .map_or(clause.query.start(), |name| name.span.start());
                parsed.goals.push(LoweredGoal {
                    name,
                    goal,
                    position,
                });
            }
            Clause::Unparsed(clause) => return Err(clause.error),
        }
    }
    Ok(parsed)
}

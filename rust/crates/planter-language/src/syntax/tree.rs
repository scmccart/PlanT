//! The syntax tree: every clause of a text in source order, with spans on every node.

use std::ops::Range;

use planter_planner::{
    Comparison as ComparisonValue, Cost, EffectArgument, Goal, Limit, Operand as OperandValue,
    OperatorSchema, UnboundNumericVariable,
};
use planter_unification::{GroundFact, Symbol, Term as Value, Variable};

use super::lexer::{Span, Token, Trivia};
use crate::error::LoadError;

/// A parsed text: its clauses in source order and every token, losslessly.
///
/// Built by [`parse`](super::parse) from any text. Each clause records at most one error, the
/// first syntax error in it; a clause without one is syntactically valid. The tokens, each with
/// its leading trivia, reproduce the text exactly ([`text`](Self::text)).
#[derive(Clone, Debug, PartialEq)]
pub struct SyntaxTree {
    pub(crate) clauses: Vec<Clause>,
    pub(crate) tokens: Vec<Token>,
}

impl SyntaxTree {
    /// The clauses, in source order.
    #[must_use]
    pub fn clauses(&self) -> &[Clause] {
        &self.clauses
    }

    /// Every token in source order. The last is always the [`End`](super::TokenKind::End) token,
    /// whose leading trivia is the text's [trailing trivia](Self::trailing_trivia). Each clause's
    /// [`tokens`](Clause::tokens) range indexes this slice; the clauses' ranges are contiguous and
    /// together cover every token but the last.
    #[must_use]
    pub fn tokens(&self) -> &[Token] {
        &self.tokens
    }

    /// The whitespace and comments after the last token of the text.
    #[must_use]
    pub fn trailing_trivia(&self) -> &[Trivia] {
        self.tokens.last().map_or(&[], Token::leading_trivia)
    }

    /// The text, rebuilt from every token's leading trivia and text. It equals the parsed text
    /// byte for byte.
    #[must_use]
    pub fn text(&self) -> String {
        let mut text = String::new();
        for token in &self.tokens {
            for trivia in token.leading_trivia() {
                text.push_str(trivia.text());
            }
            text.push_str(token.text());
        }
        text
    }

    /// Each clause's error, in source order: at most one per clause.
    pub fn errors(&self) -> impl Iterator<Item = &LoadError> {
        self.clauses.iter().filter_map(Clause::error)
    }

    /// The first clause's error: exactly the syntax error [`load`](crate::load) reports for this
    /// text, or `None` when the text is syntactically valid.
    #[must_use]
    pub fn first_error(&self) -> Option<&LoadError> {
        self.errors().next()
    }
}

/// One clause: a fact, a limit, an operator, a goal, or a run of tokens that does not begin any of
/// them.
#[derive(Clone, Debug, PartialEq)]
pub enum Clause {
    /// A fact: a functor and optional arguments.
    Fact(FactClause),
    /// A limit: `limit`, a count, optional key variables, and patterns.
    Limit(LimitClause),
    /// An operator: `operator`, a name, optional parameters, and sections.
    Operator(OperatorClause),
    /// A goal: an optional name, `?-`, and conditions.
    Goal(GoalClause),
    /// Tokens the parser could not classify as any clause, up to recovery.
    Unparsed(UnparsedClause),
}

impl Clause {
    /// The clause's span: from its first token through the last token it holds, including any
    /// tokens skipped to recover from its error.
    #[must_use]
    pub fn span(&self) -> Span {
        self.common().span
    }

    /// The indices into [`SyntaxTree::tokens`] of the clause's tokens, including any skipped to
    /// recover from its error.
    #[must_use]
    pub fn tokens(&self) -> Range<usize> {
        self.common().tokens.clone()
    }

    /// The first syntax error in the clause, or `None` when the clause is valid.
    #[must_use]
    pub fn error(&self) -> Option<&LoadError> {
        match self {
            Self::Fact(clause) => clause.value.as_ref().err(),
            Self::Limit(clause) => clause.value.as_ref().err(),
            Self::Operator(clause) => clause.value.as_ref().err(),
            Self::Goal(clause) => clause.value.as_ref().err(),
            Self::Unparsed(clause) => Some(&clause.error),
        }
    }

    /// Every variable occurrence in the clause, in source order: parameters or key variables, then
    /// arguments and the operands of sums and comparisons.
    #[must_use]
    pub fn variable_occurrences(&self) -> Vec<(&Variable, Span)> {
        let mut occurrences = Vec::new();
        match self {
            Self::Fact(clause) => {
                if let Some(arguments) = &clause.arguments {
                    arguments.push_variables(&mut occurrences);
                }
            }
            Self::Limit(clause) => {
                occurrences.extend(
                    clause
                        .key
                        .iter()
                        .map(|variable| (&variable.variable, variable.span)),
                );
                for term in &clause.patterns {
                    term.push_variables(&mut occurrences);
                }
            }
            Self::Operator(clause) => {
                if let Some(parameters) = &clause.parameters {
                    occurrences.extend(
                        parameters
                            .parameters
                            .iter()
                            .map(|parameter| (&parameter.variable, parameter.span)),
                    );
                }
                for section in &clause.sections {
                    push_items(section.terms(), &section.comparisons, &mut occurrences);
                }
            }
            Self::Goal(clause) => {
                push_items(&clause.conditions, &clause.comparisons, &mut occurrences);
            }
            Self::Unparsed(_) => {}
        }
        occurrences
    }

    fn common(&self) -> &Extent {
        match self {
            Self::Fact(clause) => &clause.extent,
            Self::Limit(clause) => &clause.extent,
            Self::Operator(clause) => &clause.extent,
            Self::Goal(clause) => &clause.extent,
            Self::Unparsed(clause) => &clause.extent,
        }
    }
}

/// A clause's span and token range.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) struct Extent {
    pub(crate) span: Span,
    pub(crate) tokens: Range<usize>,
}

/// A name as written: a functor, an operator name, or a goal name.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct Name {
    pub(crate) text: String,
    pub(crate) span: Span,
}

impl Name {
    /// The name.
    #[must_use]
    pub fn text(&self) -> &str {
        &self.text
    }

    /// Where it is written.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }
}

/// One operand of a sum or a comparison: a variable or a number, and where it is written.
#[derive(Clone, Debug, PartialEq)]
pub struct Operand {
    pub(crate) value: OperandValue,
    pub(crate) span: Span,
}

impl Operand {
    /// The operand's value: a variable or a number.
    #[must_use]
    pub fn value(&self) -> &OperandValue {
        &self.value
    }

    /// The variable, when the operand is one.
    #[must_use]
    pub fn variable(&self) -> Option<&Variable> {
        match &self.value {
            OperandValue::Variable(variable) => Some(variable),
            OperandValue::Number(_) => None,
        }
    }

    /// Where it is written.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }
}

fn push_operands<'a>(operands: &'a [Operand], occurrences: &mut Vec<(&'a Variable, Span)>) {
    occurrences.extend(
        operands
            .iter()
            .filter_map(|operand| operand.variable().map(|v| (v, operand.span))),
    );
}

/// One argument, and where it is written: a variable, a constant, or in `adds` a sum.
#[derive(Clone, Debug, PartialEq)]
pub struct Argument {
    pub(crate) value: EffectArgument,
    pub(crate) operands: Vec<Operand>,
    pub(crate) span: Span,
}

impl Argument {
    /// The argument's value.
    #[must_use]
    pub fn value(&self) -> &EffectArgument {
        &self.value
    }

    /// The variable, when the argument is one. A sum is not, whatever it holds.
    #[must_use]
    pub fn variable(&self) -> Option<&Variable> {
        match &self.value {
            EffectArgument::Term(Value::Variable(variable)) => Some(variable),
            _ => None,
        }
    }

    /// A sum's operands, in order; empty for a variable or a constant.
    #[must_use]
    pub fn operands(&self) -> &[Operand] {
        &self.operands
    }

    /// Where it is written: for a sum, from its first operand through its last.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }

    fn push_variables<'a>(&'a self, occurrences: &mut Vec<(&'a Variable, Span)>) {
        // A sum with an error in it still has the value of its first operand.
        if self.operands.is_empty() {
            occurrences.extend(self.variable().map(|variable| (variable, self.span)));
        }
        push_operands(&self.operands, occurrences);
    }
}

/// A comparison in `needs` or in a goal: two sides with `<`, `<=`, `>` or `>=` between them.
#[derive(Clone, Debug, PartialEq)]
pub struct Comparison {
    pub(crate) operands: Vec<Operand>,
    pub(crate) relation: Option<Span>,
    pub(crate) value: Option<ComparisonValue>,
    pub(crate) span: Span,
}

impl Comparison {
    /// The operands read on both sides, in order.
    #[must_use]
    pub fn operands(&self) -> &[Operand] {
        &self.operands
    }

    /// The comparison sign, or `None` when the clause has an error before it.
    #[must_use]
    pub fn relation(&self) -> Option<Span> {
        self.relation
    }

    /// The comparison, or `None` when the clause has an error in it.
    #[must_use]
    pub fn value(&self) -> Option<&ComparisonValue> {
        self.value.as_ref()
    }

    /// From its first token through the last one read in it.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }
}

/// Every variable of a section or a goal, in source order. Comparisons may stand between terms.
fn push_items<'a>(
    terms: &'a [Term],
    comparisons: &'a [Comparison],
    occurrences: &mut Vec<(&'a Variable, Span)>,
) {
    let first = occurrences.len();
    for term in terms {
        term.push_variables(occurrences);
    }
    for comparison in comparisons {
        push_operands(&comparison.operands, occurrences);
    }
    if !comparisons.is_empty() {
        occurrences[first..].sort_by_key(|(_, span)| span.bytes().start);
    }
}

/// A parenthesized argument list: `(`, the arguments, and `)`.
#[derive(Clone, Debug, PartialEq)]
pub struct ArgumentList {
    pub(crate) open: Span,
    pub(crate) arguments: Vec<Argument>,
    pub(crate) close: Option<Span>,
    pub(crate) span: Span,
}

impl ArgumentList {
    /// The `(`.
    #[must_use]
    pub fn open(&self) -> Span {
        self.open
    }

    /// The arguments read, in order.
    #[must_use]
    pub fn arguments(&self) -> &[Argument] {
        &self.arguments
    }

    /// The `)`, or `None` when the list's clause has an error before it.
    #[must_use]
    pub fn close(&self) -> Option<Span> {
        self.close
    }

    /// From the `(` through the last token read in the list.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }

    fn push_variables<'a>(&'a self, occurrences: &mut Vec<(&'a Variable, Span)>) {
        for argument in &self.arguments {
            argument.push_variables(occurrences);
        }
    }
}

/// A term in a section or a goal: a functor and its optional arguments.
#[derive(Clone, Debug, PartialEq)]
pub struct Term {
    pub(crate) functor: Name,
    pub(crate) arguments: Option<ArgumentList>,
    pub(crate) span: Span,
}

impl Term {
    /// The functor.
    #[must_use]
    pub fn functor(&self) -> &Name {
        &self.functor
    }

    /// The argument list, or `None` when the term is a bare functor.
    #[must_use]
    pub fn argument_list(&self) -> Option<&ArgumentList> {
        self.arguments.as_ref()
    }

    /// The arguments read, in order (empty for a bare functor).
    #[must_use]
    pub fn arguments(&self) -> &[Argument] {
        self.arguments
            .as_ref()
            .map_or(&[], |list| list.arguments.as_slice())
    }

    /// From the functor through its closing parenthesis, or through the last token read in it.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }

    fn push_variables<'a>(&'a self, occurrences: &mut Vec<(&'a Variable, Span)>) {
        if let Some(arguments) = &self.arguments {
            arguments.push_variables(occurrences);
        }
    }
}

/// A fact clause.
#[derive(Clone, Debug, PartialEq)]
pub struct FactClause {
    pub(crate) functor: Name,
    pub(crate) arguments: Option<ArgumentList>,
    pub(crate) period: Option<Span>,
    pub(crate) extent: Extent,
    pub(crate) value: Result<GroundFact, LoadError>,
}

impl FactClause {
    /// The functor.
    #[must_use]
    pub fn functor(&self) -> &Name {
        &self.functor
    }

    /// The argument list, or `None` when none was read.
    #[must_use]
    pub fn argument_list(&self) -> Option<&ArgumentList> {
        self.arguments.as_ref()
    }

    /// The arguments read, in order.
    #[must_use]
    pub fn arguments(&self) -> &[Argument] {
        self.arguments
            .as_ref()
            .map_or(&[], |list| list.arguments.as_slice())
    }

    /// The `.` ending the fact, when it was read.
    #[must_use]
    pub fn period(&self) -> Option<Span> {
        self.period
    }

    /// The ground fact, when the clause is valid.
    #[must_use]
    pub fn fact(&self) -> Option<&GroundFact> {
        self.value.as_ref().ok()
    }

    /// The clause's first syntax error.
    #[must_use]
    pub fn error(&self) -> Option<&LoadError> {
        self.value.as_ref().err()
    }

    /// The clause's span (see [`Clause::span`]).
    #[must_use]
    pub fn span(&self) -> Span {
        self.extent.span
    }
}

/// A limit clause.
#[derive(Clone, Debug, PartialEq)]
pub struct LimitClause {
    pub(crate) keyword: Span,
    pub(crate) count: Option<Span>,
    pub(crate) per: Option<Span>,
    pub(crate) key: Vec<Parameter>,
    pub(crate) patterns: Vec<Term>,
    pub(crate) period: Option<Span>,
    pub(crate) extent: Extent,
    pub(crate) value: Result<Limit, LoadError>,
}

impl LimitClause {
    /// The word `limit`.
    #[must_use]
    pub fn keyword(&self) -> Span {
        self.keyword
    }

    /// The count, when a valid one was read.
    #[must_use]
    pub fn count(&self) -> Option<Span> {
        self.count
    }

    /// The word `per`, when it was read.
    #[must_use]
    pub fn per(&self) -> Option<Span> {
        self.per
    }

    /// The key variables read, in source order, repeats included.
    #[must_use]
    pub fn key(&self) -> &[Parameter] {
        &self.key
    }

    /// The patterns read, in order.
    #[must_use]
    pub fn patterns(&self) -> &[Term] {
        &self.patterns
    }

    /// The `.` ending the limit, when it was read.
    #[must_use]
    pub fn period(&self) -> Option<Span> {
        self.period
    }

    /// The limit, when the clause is valid. Semantic checks (registration) have not run on it.
    #[must_use]
    pub fn limit(&self) -> Option<&Limit> {
        self.value.as_ref().ok()
    }

    /// The clause's first syntax error.
    #[must_use]
    pub fn error(&self) -> Option<&LoadError> {
        self.value.as_ref().err()
    }

    /// The clause's span (see [`Clause::span`]).
    #[must_use]
    pub fn span(&self) -> Span {
        self.extent.span
    }
}

/// An operator parameter or a limit's key variable: a variable and where it is written.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct Parameter {
    pub(crate) variable: Variable,
    pub(crate) span: Span,
}

impl Parameter {
    /// The variable.
    #[must_use]
    pub fn variable(&self) -> &Variable {
        &self.variable
    }

    /// Where it is written.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }
}

/// An operator's parenthesized parameter list.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ParameterList {
    pub(crate) open: Span,
    pub(crate) parameters: Vec<Parameter>,
    pub(crate) close: Option<Span>,
    pub(crate) span: Span,
}

impl ParameterList {
    /// The `(`.
    #[must_use]
    pub fn open(&self) -> Span {
        self.open
    }

    /// The parameters read, in order.
    #[must_use]
    pub fn parameters(&self) -> &[Parameter] {
        &self.parameters
    }

    /// The `)`, or `None` when the clause has an error before it.
    #[must_use]
    pub fn close(&self) -> Option<Span> {
        self.close
    }

    /// From the `(` through the last token read in the list.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }
}

/// The cost written in a `cost` section.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct CostValue {
    pub(crate) cost: Cost,
    pub(crate) span: Span,
}

impl CostValue {
    /// The cost.
    #[must_use]
    pub fn cost(&self) -> Cost {
        self.cost
    }

    /// Where the number is written.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }
}

/// What an operator section holds.
#[derive(Clone, Debug, PartialEq)]
pub enum SectionBody {
    /// `cost`: its number, or `None` when the clause has an error before a valid one.
    Cost(Option<CostValue>),
    /// `needs`: the preconditions read. [`Section::comparisons`] holds the comparisons.
    Needs(Vec<Term>),
    /// `adds`: the add effects read.
    Adds(Vec<Term>),
    /// `drops`: the delete effects read.
    Drops(Vec<Term>),
}

/// One operator section: its keyword and its body.
#[derive(Clone, Debug, PartialEq)]
pub struct Section {
    pub(crate) keyword: Span,
    pub(crate) body: SectionBody,
    pub(crate) comparisons: Vec<Comparison>,
    pub(crate) span: Span,
}

impl Section {
    /// The section's keyword token.
    #[must_use]
    pub fn keyword(&self) -> Span {
        self.keyword
    }

    /// What the section holds.
    #[must_use]
    pub fn body(&self) -> &SectionBody {
        &self.body
    }

    /// The terms of a `needs`, `adds`, or `drops` section; empty for `cost`.
    #[must_use]
    pub fn terms(&self) -> &[Term] {
        match &self.body {
            SectionBody::Cost(_) => &[],
            SectionBody::Needs(terms) | SectionBody::Adds(terms) | SectionBody::Drops(terms) => {
                terms
            }
        }
    }

    /// The comparisons of a `needs` section, in order; empty for the others. They may stand between
    /// the terms, so compare spans to find the written order of both.
    #[must_use]
    pub fn comparisons(&self) -> &[Comparison] {
        &self.comparisons
    }

    /// From the keyword through the last token read in the section.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }
}

/// An operator clause.
#[derive(Clone, Debug, PartialEq)]
pub struct OperatorClause {
    pub(crate) keyword: Span,
    pub(crate) name: Option<Name>,
    pub(crate) parameters: Option<ParameterList>,
    pub(crate) sections: Vec<Section>,
    pub(crate) period: Option<Span>,
    pub(crate) extent: Extent,
    pub(crate) value: Result<OperatorSchema, LoadError>,
}

impl OperatorClause {
    /// The word `operator`.
    #[must_use]
    pub fn keyword(&self) -> Span {
        self.keyword
    }

    /// The operator's name, when it was read.
    #[must_use]
    pub fn name(&self) -> Option<&Name> {
        self.name.as_ref()
    }

    /// The parameter list, or `None` when none was read.
    #[must_use]
    pub fn parameter_list(&self) -> Option<&ParameterList> {
        self.parameters.as_ref()
    }

    /// The parameters read, in order.
    #[must_use]
    pub fn parameters(&self) -> &[Parameter] {
        self.parameters
            .as_ref()
            .map_or(&[], |list| list.parameters.as_slice())
    }

    /// The sections read, in source order (a duplicated section's keyword is included).
    #[must_use]
    pub fn sections(&self) -> &[Section] {
        &self.sections
    }

    /// The `.` ending the operator, when it was read.
    #[must_use]
    pub fn period(&self) -> Option<Span> {
        self.period
    }

    /// The schema, when the clause is valid. Semantic checks (registration) have not run on it.
    #[must_use]
    pub fn schema(&self) -> Option<&OperatorSchema> {
        self.value.as_ref().ok()
    }

    /// The clause's first syntax error.
    #[must_use]
    pub fn error(&self) -> Option<&LoadError> {
        self.value.as_ref().err()
    }

    /// The clause's span (see [`Clause::span`]).
    #[must_use]
    pub fn span(&self) -> Span {
        self.extent.span
    }
}

/// A valid goal clause's values: its name, and its goal or the semantic error that it cannot be
/// built.
#[derive(Clone, Debug, PartialEq)]
pub(crate) struct GoalValue {
    pub(crate) name: Option<Symbol>,
    pub(crate) goal: Result<Goal, UnboundNumericVariable>,
}

/// A goal clause.
#[derive(Clone, Debug, PartialEq)]
pub struct GoalClause {
    pub(crate) name: Option<Name>,
    pub(crate) query: Span,
    pub(crate) conditions: Vec<Term>,
    pub(crate) comparisons: Vec<Comparison>,
    pub(crate) period: Option<Span>,
    pub(crate) extent: Extent,
    pub(crate) value: Result<GoalValue, LoadError>,
}

impl GoalClause {
    /// The goal's name, or `None` for an anonymous goal.
    #[must_use]
    pub fn name(&self) -> Option<&Name> {
        self.name.as_ref()
    }

    /// The `?-`.
    #[must_use]
    pub fn query(&self) -> Span {
        self.query
    }

    /// The conditions read, in order.
    #[must_use]
    pub fn conditions(&self) -> &[Term] {
        &self.conditions
    }

    /// The comparisons read, in order. As in [`Section::comparisons`], they may stand between the
    /// conditions.
    #[must_use]
    pub fn comparisons(&self) -> &[Comparison] {
        &self.comparisons
    }

    /// The `.` ending the goal, when it was read.
    #[must_use]
    pub fn period(&self) -> Option<Span> {
        self.period
    }

    /// The goal, when the clause is valid and each variable of its comparisons occurs in one of its
    /// conditions.
    #[must_use]
    pub fn goal(&self) -> Option<&Goal> {
        self.value.as_ref().ok()?.goal.as_ref().ok()
    }

    /// The clause's first syntax error.
    #[must_use]
    pub fn error(&self) -> Option<&LoadError> {
        self.value.as_ref().err()
    }

    /// The clause's span (see [`Clause::span`]).
    #[must_use]
    pub fn span(&self) -> Span {
        self.extent.span
    }
}

/// A run of tokens that does not begin a fact, a limit, an operator, or a goal, through recovery.
#[derive(Clone, Debug, PartialEq)]
pub struct UnparsedClause {
    pub(crate) extent: Extent,
    pub(crate) error: LoadError,
}

impl UnparsedClause {
    /// The error at its first token (or at the token after it).
    #[must_use]
    pub fn error(&self) -> &LoadError {
        &self.error
    }

    /// The clause's span (see [`Clause::span`]).
    #[must_use]
    pub fn span(&self) -> Span {
        self.extent.span
    }
}

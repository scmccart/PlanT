//! The syntax phase: a recursive-descent parser with one token of lookahead.
//!
//! The first error ends the parse with that single error; there is no recovery. Each rule is
//! the table in `docs/designs/language.md`, "The syntax phase stops at the first error". The
//! parser asks the lexer for each token only when it needs it.

use plant_planner::{ActionCost, Cost, Goal, OperatorSchema};
use plant_unification::{Constant, Fact, GroundFact, Symbol, Term, Variable};

use crate::error::{LoadError, LoadErrorKind, Position};
use crate::lexer::{Keyword, Lexer, Token, TokenKind};

/// An operator clause's schema and the position of its name, where registration errors point.
pub(crate) struct OperatorClause {
    pub(crate) schema: OperatorSchema,
    pub(crate) name_position: Position,
}

/// A goal clause and the position of its name, or of its `?-` when it is anonymous.
pub(crate) struct GoalClause {
    pub(crate) name: Option<Symbol>,
    pub(crate) goal: Goal,
    pub(crate) position: Position,
}

/// Everything a syntactically valid text holds, in clause order.
#[derive(Default)]
pub(crate) struct ParsedText {
    pub(crate) facts: Vec<GroundFact>,
    pub(crate) operators: Vec<OperatorClause>,
    pub(crate) goals: Vec<GoalClause>,
}

/// Parses `text`, or returns the first syntax error in it.
pub(crate) fn parse(text: &str) -> Result<ParsedText, LoadError> {
    Parser {
        lexer: Lexer::new(text),
        lookahead: None,
    }
    .text()
}

/// An argument and where it was written, so a fact can point at its first variable.
type Argument = (Term, Position);

struct Parser {
    lexer: Lexer,
    lookahead: Option<Token>,
}

impl Parser {
    /// The next token, lexing it only if it has not been looked at yet.
    fn peek(&mut self) -> Result<&Token, LoadError> {
        let token = match self.lookahead.take() {
            Some(token) => token,
            None => self.lexer.next_token()?,
        };
        Ok(self.lookahead.insert(token))
    }

    fn peek_is(&mut self, matches: impl Fn(&TokenKind) -> bool) -> Result<bool, LoadError> {
        Ok(matches(&self.peek()?.kind))
    }

    /// Takes the next token.
    fn next(&mut self) -> Result<Token, LoadError> {
        match self.lookahead.take() {
            Some(token) => Ok(token),
            None => self.lexer.next_token(),
        }
    }

    fn text(mut self) -> Result<ParsedText, LoadError> {
        let mut parsed = ParsedText::default();
        loop {
            let token = self.next()?;
            match token.kind {
                TokenKind::End => return Ok(parsed),
                TokenKind::Keyword(Keyword::Operator) => {
                    parsed.operators.push(self.operator()?);
                }
                TokenKind::Query => parsed.goals.push(self.goal(None, token.position)?),
                TokenKind::Identifier(name) => {
                    if self.peek_is(|kind| matches!(kind, TokenKind::Query))? {
                        self.next()?;
                        let name = symbol(&name, token.position)?;
                        parsed.goals.push(self.goal(Some(name), token.position)?);
                    } else {
                        parsed.facts.push(self.fact(&name, token.position)?);
                    }
                }
                TokenKind::Keyword(keyword) => {
                    return Err(reserved_word(keyword, token.position, "start a clause"));
                }
                _ => return Err(unexpected(&token, "a fact, an operator, or a goal")),
            }
        }
    }

    // --- Facts and terms ----------------------------------------------------------------------

    /// A fact clause after its functor: the arguments, then the period. A fact is known to be a
    /// fact only once its period is read, so groundness is checked last.
    fn fact(&mut self, functor: &str, position: Position) -> Result<GroundFact, LoadError> {
        let arguments = self.arguments()?;
        let token = self.next()?;
        if !matches!(token.kind, TokenKind::Period) {
            return Err(unexpected(&token, "'.' to end the fact"));
        }
        let mut constants = Vec::with_capacity(arguments.len());
        for (term, argument_position) in arguments {
            match term {
                Term::Constant(constant) => constants.push(constant),
                Term::Variable(variable) => {
                    return Err(LoadError::new(
                        LoadErrorKind::NonGroundFact,
                        argument_position,
                        format!("a fact must be ground, but it holds the variable '{variable}'"),
                    ));
                }
            }
        }
        GroundFact::new(functor, constants).map_err(|error| constructor_error(&error, position))
    }

    /// One term in a section or a goal: a functor, then its optional argument list.
    fn term(&mut self) -> Result<Fact, LoadError> {
        let token = self.next()?;
        let functor = match token.kind {
            TokenKind::Identifier(name) => name,
            TokenKind::Keyword(keyword) => {
                return Err(reserved_word(keyword, token.position, "be a functor"));
            }
            _ => return Err(unexpected(&token, "a term")),
        };
        let arguments = self.arguments()?.into_iter().map(|(term, _)| term);
        Fact::new(&functor, arguments).map_err(|error| constructor_error(&error, token.position))
    }

    /// `term { "," term }`: a section's or a goal's terms. The token after the last term is left
    /// for the caller.
    fn terms(&mut self) -> Result<Vec<Fact>, LoadError> {
        let mut terms = vec![self.term()?];
        while self.peek_is(|kind| matches!(kind, TokenKind::Comma))? {
            self.next()?;
            terms.push(self.term()?);
        }
        Ok(terms)
    }

    /// The parenthesized argument list after a functor, or no arguments when no `(` follows.
    fn arguments(&mut self) -> Result<Vec<Argument>, LoadError> {
        if !self.peek_is(|kind| matches!(kind, TokenKind::LeftParen))? {
            return Ok(Vec::new());
        }
        self.next()?;
        self.reject_empty_parentheses("a term with no arguments is written as a bare functor")?;
        let mut arguments = Vec::new();
        loop {
            let token = self.next()?;
            let term = match token.kind {
                TokenKind::Variable(ref name) => Term::Variable(variable(name, token.position)?),
                TokenKind::Identifier(ref name) => {
                    Term::Constant(Constant::Str(symbol(name, token.position)?))
                }
                TokenKind::Integer(value) => Term::Constant(Constant::Long(value)),
                TokenKind::Double(value) => Term::Constant(Constant::Double(value)),
                TokenKind::Str(ref value) => Term::Constant(Constant::Str(value.clone())),
                TokenKind::Keyword(Keyword::True) => Term::Constant(Constant::Bool(true)),
                TokenKind::Keyword(Keyword::False) => Term::Constant(Constant::Bool(false)),
                TokenKind::Keyword(keyword) => {
                    return Err(reserved_word(
                        keyword,
                        token.position,
                        "be an argument (quote it to make it a string)",
                    ));
                }
                _ => return Err(unexpected(&token, "an argument")),
            };
            arguments.push((term, token.position));
            let token = self.next()?;
            match token.kind {
                TokenKind::Comma => {}
                TokenKind::RightParen => return Ok(arguments),
                TokenKind::LeftParen => {
                    return Err(LoadError::new(
                        LoadErrorKind::NestedTerm,
                        token.position,
                        "terms are flat: an argument is a variable or a constant, never a term",
                    ));
                }
                _ => return Err(unexpected(&token, "',' or ')'")),
            }
        }
    }

    /// After a `(`: a `)` straight away is `emptyArguments` at the `)`.
    fn reject_empty_parentheses(&mut self, advice: &str) -> Result<(), LoadError> {
        if self.peek_is(|kind| matches!(kind, TokenKind::RightParen))? {
            let token = self.next()?;
            return Err(LoadError::new(
                LoadErrorKind::EmptyArguments,
                token.position,
                format!("'()' is not allowed: {advice}"),
            ));
        }
        Ok(())
    }

    // --- Operators ----------------------------------------------------------------------------

    /// An operator clause after the word `operator`.
    fn operator(&mut self) -> Result<OperatorClause, LoadError> {
        let token = self.next()?;
        let name = match token.kind {
            TokenKind::Identifier(name) => name,
            TokenKind::Keyword(keyword) => {
                return Err(reserved_word(keyword, token.position, "name an operator"));
            }
            _ => return Err(unexpected(&token, "an operator name")),
        };
        let name_position = token.position;

        let parameters = if self.peek_is(|kind| matches!(kind, TokenKind::LeftParen))? {
            self.next()?;
            self.parameters()?
        } else {
            Vec::new()
        };

        let mut cost: Option<Cost> = None;
        let mut needs: Option<Vec<Fact>> = None;
        let mut adds: Option<Vec<Fact>> = None;
        let mut drops: Option<Vec<Fact>> = None;
        loop {
            let token = self.next()?;
            let keyword = match token.kind {
                TokenKind::Period => break,
                TokenKind::Keyword(
                    keyword @ (Keyword::Cost | Keyword::Needs | Keyword::Adds | Keyword::Drops),
                ) => keyword,
                _ => return Err(unexpected(&token, "a section word or '.'")),
            };
            let used = match keyword {
                Keyword::Cost => cost.is_some(),
                Keyword::Needs => needs.is_some(),
                Keyword::Adds => adds.is_some(),
                _ => drops.is_some(),
            };
            if used {
                return Err(LoadError::new(
                    LoadErrorKind::DuplicateSection,
                    token.position,
                    format!(
                        "the '{}' section appears twice in one operator",
                        keyword.word()
                    ),
                ));
            }
            match keyword {
                Keyword::Cost => cost = Some(self.cost()?),
                Keyword::Needs => needs = Some(self.terms()?),
                Keyword::Adds => adds = Some(self.terms()?),
                _ => drops = Some(self.terms()?),
            }
        }

        let schema = OperatorSchema::new(
            &name,
            parameters,
            needs.unwrap_or_default(),
            adds.unwrap_or_default(),
            drops.unwrap_or_default(),
        )
        .map_err(|error| {
            LoadError::new(
                LoadErrorKind::UnexpectedToken,
                name_position,
                error.to_string(),
            )
        })?;
        let schema = match cost {
            Some(cost) => schema.with_cost(ActionCost::Static(cost)),
            None => schema,
        };
        Ok(OperatorClause {
            schema,
            name_position,
        })
    }

    /// An operator's parameter list after its `(`, through its `)`.
    fn parameters(&mut self) -> Result<Vec<Variable>, LoadError> {
        self.reject_empty_parentheses("an operator with no parameters has no parameter list")?;
        let mut parameters = Vec::new();
        loop {
            let token = self.next()?;
            match token.kind {
                TokenKind::Variable(ref name) => parameters.push(variable(name, token.position)?),
                TokenKind::Identifier(_)
                | TokenKind::Keyword(_)
                | TokenKind::Integer(_)
                | TokenKind::Double(_)
                | TokenKind::Str(_) => {
                    return Err(LoadError::new(
                        LoadErrorKind::ParameterNotVariable,
                        token.position,
                        format!(
                            "an operator's parameters are variables, but this is {}",
                            token.kind.describe()
                        ),
                    ));
                }
                _ => return Err(unexpected(&token, "a parameter variable")),
            }
            let token = self.next()?;
            match token.kind {
                TokenKind::Comma => {}
                TokenKind::RightParen => return Ok(parameters),
                _ => return Err(unexpected(&token, "',' or ')'")),
            }
        }
    }

    /// The number after `cost`: finite by construction, and here checked not negative.
    fn cost(&mut self) -> Result<Cost, LoadError> {
        let token = self.next()?;
        let value = match token.kind {
            // An integer cost becomes the double of the same value (the nearest one, beyond 2^53).
            #[allow(clippy::cast_precision_loss)]
            TokenKind::Integer(value) => value as f64,
            TokenKind::Double(value) => value.get(),
            _ => return Err(unexpected(&token, "a cost")),
        };
        // `-0` and `-0.0` are not negative: both are a cost of 0.
        Cost::new(value).map_err(|_| {
            LoadError::new(
                LoadErrorKind::InvalidCost,
                token.position,
                "a cost must not be negative",
            )
        })
    }

    // --- Goals --------------------------------------------------------------------------------

    /// A goal clause after its `?-`: `.` for the empty goal, or terms and then `.`.
    fn goal(&mut self, name: Option<Symbol>, position: Position) -> Result<GoalClause, LoadError> {
        let mut conditions = Vec::new();
        if self.peek_is(|kind| matches!(kind, TokenKind::Period))? {
            self.next()?;
        } else {
            conditions.push(self.term()?);
            loop {
                let token = self.next()?;
                match token.kind {
                    TokenKind::Comma => conditions.push(self.term()?),
                    TokenKind::Period => break,
                    _ => return Err(unexpected(&token, "',' or '.'")),
                }
            }
        }
        Ok(GoalClause {
            name,
            goal: Goal::of(conditions),
            position,
        })
    }
}

/// The error for a token the grammar does not accept at this place: `unexpectedEndOfText` at the
/// end of the text, otherwise `unexpectedToken` at the token.
fn unexpected(token: &Token, expected: &str) -> LoadError {
    if matches!(token.kind, TokenKind::End) {
        LoadError::new(
            LoadErrorKind::UnexpectedEndOfText,
            token.position,
            format!("the text ends where {expected} is required"),
        )
    } else {
        LoadError::new(
            LoadErrorKind::UnexpectedToken,
            token.position,
            format!("expected {expected}, found {}", token.kind.describe()),
        )
    }
}

fn reserved_word(keyword: Keyword, position: Position, role: &str) -> LoadError {
    LoadError::new(
        LoadErrorKind::ReservedWord,
        position,
        format!("'{}' is a reserved word and cannot {role}", keyword.word()),
    )
}

// The lexer only produces non-blank identifiers, so the term constructors below always accept
// them. Their errors are still mapped to values, never unwrapped, so loading cannot panic.

fn symbol(name: &str, position: Position) -> Result<Symbol, LoadError> {
    Symbol::new(name).map_err(|error| constructor_error(&error, position))
}

fn variable(name: &str, position: Position) -> Result<Variable, LoadError> {
    Variable::new(name).map_err(|error| constructor_error(&error, position))
}

fn constructor_error(error: &impl std::fmt::Display, position: Position) -> LoadError {
    LoadError::new(LoadErrorKind::UnexpectedToken, position, error.to_string())
}

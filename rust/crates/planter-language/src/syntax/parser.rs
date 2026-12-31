//! The syntax phase: a recursive-descent parser with one token of lookahead that builds a
//! [`SyntaxTree`] and recovers per clause.
//!
//! Each rule is the table in `docs/designs/language.md`, "The syntax phase stops at the first
//! error", and keeps that table's order of checks token by token: the same reads, the same
//! peeks, and the same point at which each check fires. So the first error a clause records is
//! exactly the one a fail-fast parser would report for it. On an error the rule returns early
//! through `?`, the nodes read so far stay in the clause, and the parser skips to the token after
//! the next period before starting the next clause. The parser asks the lexer for each token only
//! when it needs it.

use planter_planner::{
    ActionCost, Comparison as ComparisonValue, Cost, Effect, EffectArgument, Expression, Goal,
    Limit, Number, Operand as OperandValue, OperatorSchema,
};
use planter_unification::{Constant, Fact, GroundFact, Symbol, Term as Value, Variable};

use super::lexer::{Keyword, Lexer, Span, Token, TokenKind};
use super::tree::{
    Argument, ArgumentList, Clause, Comparison, CostValue, Extent, FactClause, GoalClause,
    GoalValue, LimitClause, Name, Operand, OperatorClause, Parameter, ParameterList, Section,
    SectionBody, SyntaxTree, Term, UnparsedClause,
};
use crate::error::{LoadError, LoadErrorKind, Position};

/// Parses `text` into its syntax tree. Never fails and never panics.
pub(crate) fn parse(text: &str) -> SyntaxTree {
    Parser {
        lexer: Lexer::new(text),
        lookahead: None,
        tokens: Vec::new(),
    }
    .tree()
}

/// A token as a rule reads it: its kind and its span.
struct Read {
    kind: TokenKind,
    span: Span,
}

impl Read {
    fn position(&self) -> Position {
        self.span.start()
    }
}

/// What a limit rule has read so far.
#[derive(Default)]
struct LimitDraft {
    count: Option<Span>,
    per: Option<Span>,
    key: Vec<Parameter>,
    patterns: Vec<Term>,
    period: Option<Span>,
}

/// What an operator rule has read so far.
#[derive(Default)]
struct OperatorDraft {
    name: Option<Name>,
    parameters: Option<ParameterList>,
    sections: Vec<Section>,
    period: Option<Span>,
}

/// The values of the sections an operator rule has read so far: `Some` once a section is used.
#[derive(Default)]
struct SectionValues {
    cost: Option<Cost>,
    needs: Option<Conditions>,
    adds: Option<Vec<Effect>>,
    drops: Option<Vec<Fact>>,
}

/// The nodes that a section or a goal has read so far.
#[derive(Default)]
struct Items {
    terms: Vec<Term>,
    comparisons: Vec<Comparison>,
}

/// The values of a `needs` section or a goal: its terms, and its comparisons.
#[derive(Default)]
struct Conditions {
    facts: Vec<Fact>,
    comparisons: Vec<ComparisonValue>,
}

struct Parser<'a> {
    lexer: Lexer<'a>,
    lookahead: Option<Token>,
    /// Every token taken so far, in order.
    tokens: Vec<Token>,
}

impl Parser<'_> {
    /// The next token's kind, lexing it only if it has not been looked at yet. An error token is
    /// its lexical error, raised at the point it is looked at, as a fail-fast lexer would.
    fn peek(&mut self) -> Result<&TokenKind, LoadError> {
        let lexer = &mut self.lexer;
        let token = self.lookahead.get_or_insert_with(|| lexer.next_token());
        match token.kind() {
            TokenKind::Error(error) => Err(error.clone()),
            kind => Ok(kind),
        }
    }

    fn peek_is(&mut self, matches: impl Fn(&TokenKind) -> bool) -> Result<bool, LoadError> {
        Ok(matches(self.peek()?))
    }

    fn take(&mut self) -> Token {
        match self.lookahead.take() {
            Some(token) => token,
            None => self.lexer.next_token(),
        }
    }

    /// Takes the next token. The end of the text is never taken: it stays next, so every rule
    /// that reads past the end sees it, and the clause loop ends on it.
    fn next(&mut self) -> Result<Read, LoadError> {
        let token = self.take();
        let read = Read {
            kind: token.kind().clone(),
            span: token.span(),
        };
        if matches!(read.kind, TokenKind::End) {
            self.lookahead = Some(token);
            return Ok(read);
        }
        self.tokens.push(token);
        match read.kind {
            TokenKind::Error(error) => Err(error),
            _ => Ok(read),
        }
    }

    /// From `start` through the last token taken.
    fn cover(&self, start: Span) -> Span {
        match self.tokens.last() {
            Some(last) if last.span().bytes().end >= start.bytes().end => start.to(last.span()),
            _ => start,
        }
    }

    /// After a clause's error: skips to the token after the next period, unless the last token
    /// the clause took is that period. Stops at the end of the text.
    fn recover(&mut self, first: usize) {
        if self.tokens.len() > first
            && self
                .tokens
                .last()
                .is_some_and(|token| matches!(token.kind(), TokenKind::Period))
        {
            return;
        }
        loop {
            let token = self.take();
            match token.kind() {
                TokenKind::End => {
                    self.lookahead = Some(token);
                    return;
                }
                TokenKind::Period => {
                    self.tokens.push(token);
                    return;
                }
                _ => self.tokens.push(token),
            }
        }
    }

    /// The span and token range of the clause whose first token is at `first`.
    fn extent(&mut self, first: usize) -> Extent {
        let tokens = first..self.tokens.len();
        let span = if let (Some(start), Some(last)) = (self.tokens.get(first), self.tokens.last()) {
            start.span().to(last.span())
        } else {
            // A clause always takes its first token, so this is never reached; it still yields
            // a value rather than a panic.
            let lexer = &mut self.lexer;
            self.lookahead
                .get_or_insert_with(|| lexer.next_token())
                .span()
        };
        Extent { span, tokens }
    }

    fn unparsed(&mut self, first: usize, error: LoadError) -> Clause {
        self.recover(first);
        Clause::Unparsed(UnparsedClause {
            extent: self.extent(first),
            error,
        })
    }

    fn tree(mut self) -> SyntaxTree {
        let mut clauses = Vec::new();
        loop {
            let first = self.tokens.len();
            let token = match self.next() {
                Ok(token) => token,
                Err(error) => {
                    let clause = self.unparsed(first, error);
                    clauses.push(clause);
                    continue;
                }
            };
            let position = token.position();
            let clause = match token.kind {
                TokenKind::End => break,
                TokenKind::Keyword(Keyword::Operator) => self.operator_clause(first, token.span),
                TokenKind::Keyword(Keyword::Limit) => self.limit_clause(first, token.span),
                TokenKind::Query => self.goal_clause(first, None, token.span),
                TokenKind::Identifier(name) => {
                    let name = Name {
                        text: name,
                        span: token.span,
                    };
                    match self.peek_is(|kind| matches!(kind, TokenKind::Query)) {
                        Err(error) => self.unparsed(first, error),
                        Ok(true) => match self.next() {
                            Ok(query) => self.goal_clause(first, Some(name), query.span),
                            Err(error) => self.unparsed(first, error),
                        },
                        Ok(false) => self.fact_clause(first, name),
                    }
                }
                TokenKind::Keyword(keyword) => {
                    self.unparsed(first, reserved_word(keyword, position, "start a clause"))
                }
                kind => {
                    let token = Read {
                        kind,
                        span: token.span,
                    };
                    self.unparsed(
                        first,
                        unexpected(&token, "a fact, a limit, an operator, or a goal"),
                    )
                }
            };
            clauses.push(clause);
        }
        let end = self.take();
        self.tokens.push(end);
        SyntaxTree {
            clauses,
            tokens: self.tokens,
        }
    }

    // --- Facts and terms ----------------------------------------------------------------------

    fn fact_clause(&mut self, first: usize, functor: Name) -> Clause {
        let mut arguments = None;
        let mut period = None;
        let value = self.fact(&functor, &mut arguments, &mut period);
        if value.is_err() {
            self.recover(first);
        }
        Clause::Fact(FactClause {
            functor,
            arguments,
            period,
            extent: self.extent(first),
            value,
        })
    }

    /// A fact clause after its functor: the arguments, then the period. A fact is known to be a
    /// fact only once its period is read, so groundness is checked last.
    fn fact(
        &mut self,
        functor: &Name,
        arguments: &mut Option<ArgumentList>,
        period: &mut Option<Span>,
    ) -> Result<GroundFact, LoadError> {
        self.arguments(arguments, false)?;
        let token = self.next()?;
        if !matches!(token.kind, TokenKind::Period) {
            return Err(unexpected(&token, "'.' to end the fact"));
        }
        *period = Some(token.span);
        let read = arguments.as_ref().map_or(&[][..], |list| &list.arguments);
        let mut constants = Vec::with_capacity(read.len());
        for argument in read {
            match &argument.value {
                EffectArgument::Term(Value::Constant(constant)) => constants.push(constant.clone()),
                EffectArgument::Term(Value::Variable(variable)) => {
                    return Err(LoadError::new(
                        LoadErrorKind::NonGroundFact,
                        argument.span.start(),
                        format!("a fact must be ground, but it holds the variable '{variable}'"),
                    ));
                }
                // The argument list was read without sums, so none reaches this place.
                EffectArgument::Sum(_) => return Err(sum_not_allowed(argument.span.start())),
            }
        }
        GroundFact::new(&functor.text, constants)
            .map_err(|error| constructor_error(&error, functor.span.start()))
    }

    /// One term in a section, a goal or a limit: a functor, then its optional argument list, in
    /// which `sums` says whether an argument may be a sum. The term is added to `terms` as soon as
    /// its functor is read.
    fn effect(&mut self, terms: &mut Vec<Term>, sums: bool) -> Result<Effect, LoadError> {
        let token = self.next()?;
        let functor = match token.kind {
            TokenKind::Identifier(name) => name,
            TokenKind::Keyword(keyword) => {
                return Err(reserved_word(keyword, token.position(), "be a functor"));
            }
            _ => return Err(unexpected(&token, "a term")),
        };
        let mut term = Term {
            functor: Name {
                text: functor,
                span: token.span,
            },
            arguments: None,
            span: token.span,
        };
        let result = self.arguments(&mut term.arguments, sums);
        term.span = self.cover(token.span);
        let value = result.and_then(|()| {
            let arguments = term
                .arguments()
                .iter()
                .map(|argument| argument.value.clone());
            Effect::new(&term.functor.text, arguments)
                .map_err(|error| constructor_error(&error, token.span.start()))
        });
        terms.push(term);
        value
    }

    /// One term in which no argument may be a sum.
    fn term(&mut self, terms: &mut Vec<Term>) -> Result<Fact, LoadError> {
        match self.effect(terms, false)? {
            Effect::Fact(fact) => Ok(fact),
            // As in a fact clause, no sum reaches this place.
            Effect::Computed(_) => Err(sum_not_allowed(
                terms
                    .last()
                    .map_or(Position::START, |term| term.span.start()),
            )),
        }
    }

    /// `item { "," item }`: the items of a section or a limit, each read by `item`. The token after
    /// the last item is left for the caller.
    fn list(
        &mut self,
        mut item: impl FnMut(&mut Self) -> Result<(), LoadError>,
    ) -> Result<(), LoadError> {
        item(self)?;
        while self.peek_is(|kind| matches!(kind, TokenKind::Comma))? {
            self.next()?;
            item(self)?;
        }
        Ok(())
    }

    /// `term { "," term }`, without sums.
    fn terms(&mut self, terms: &mut Vec<Term>) -> Result<Vec<Fact>, LoadError> {
        let mut facts = Vec::new();
        self.list(|parser| {
            facts.push(parser.term(terms)?);
            Ok(())
        })?;
        Ok(facts)
    }

    /// One item of `needs` or of a goal: a comparison when it starts with a variable or a number,
    /// otherwise a term.
    fn condition(&mut self, items: &mut Items, values: &mut Conditions) -> Result<(), LoadError> {
        if self.peek_is(is_operand)? {
            values
                .comparisons
                .push(self.comparison(&mut items.comparisons)?);
        } else {
            values.facts.push(self.term(&mut items.terms)?);
        }
        Ok(())
    }

    /// One comparison. It is added to `comparisons` whatever is wrong with it.
    fn comparison(
        &mut self,
        comparisons: &mut Vec<Comparison>,
    ) -> Result<ComparisonValue, LoadError> {
        let first = self.next()?;
        let mut comparison = Comparison {
            operands: Vec::new(),
            relation: None,
            value: None,
            span: first.span,
        };
        let result = self.comparison_after(&first, &mut comparison);
        comparison.span = self.cover(first.span);
        comparison.value = result.as_ref().ok().cloned();
        comparisons.push(comparison);
        result
    }

    fn comparison_after(
        &mut self,
        first: &Read,
        comparison: &mut Comparison,
    ) -> Result<ComparisonValue, LoadError> {
        let left = self.expression(first, &mut comparison.operands)?;
        let token = self.next()?;
        let TokenKind::Relation(relation) = token.kind else {
            return Err(unexpected(
                &token,
                "a sign: '+', '-', '<', '<=', '>' or '>='",
            ));
        };
        comparison.relation = Some(token.span);
        let first = self.next()?;
        let right = self.expression(&first, &mut comparison.operands)?;
        Ok(ComparisonValue::new(left, relation, right))
    }

    /// An expression whose first token, already taken, is `first`: operands with signs between
    /// them. The token after it is left for the caller.
    fn expression(
        &mut self,
        first: &Read,
        operands: &mut Vec<Operand>,
    ) -> Result<Expression, LoadError> {
        let expression = Expression::of(operand(first, operands)?);
        self.lexer.read_operand();
        self.signs(expression, operands)
    }

    /// The signs and operands after `expression`, whose last operand the lexer already knows of.
    fn signs(
        &mut self,
        mut expression: Expression,
        operands: &mut Vec<Operand>,
    ) -> Result<Expression, LoadError> {
        while let TokenKind::Sign(sign) = *self.peek()? {
            self.next()?;
            let token = self.next()?;
            expression = expression.then(sign, operand(&token, operands)?);
            self.lexer.read_operand();
        }
        Ok(expression)
    }

    /// The parenthesized argument list after a functor, or no arguments when no `(` follows.
    fn arguments(&mut self, slot: &mut Option<ArgumentList>, sums: bool) -> Result<(), LoadError> {
        if !self.peek_is(|kind| matches!(kind, TokenKind::LeftParen))? {
            return Ok(());
        }
        let open = self.next()?;
        let list = slot.insert(ArgumentList {
            open: open.span,
            arguments: Vec::new(),
            close: None,
            span: open.span,
        });
        let result = self.argument_items(list, sums);
        list.span = self.cover(open.span);
        result
    }

    /// The arguments after a `(`, through the `)`.
    fn argument_items(&mut self, list: &mut ArgumentList, sums: bool) -> Result<(), LoadError> {
        self.reject_empty_parentheses("a term with no arguments is written as a bare functor")?;
        loop {
            let token = self.next()?;
            let position = token.position();
            let value = match token.kind {
                TokenKind::Variable(ref name) => Value::Variable(variable(name, position)?),
                TokenKind::Identifier(ref name) => {
                    Value::Constant(Constant::Str(symbol(name, position)?))
                }
                TokenKind::Integer(value) => Value::Constant(Constant::Long(value)),
                TokenKind::Double(value) => Value::Constant(Constant::Double(value)),
                TokenKind::Str(ref value) => Value::Constant(Constant::Str(value.clone())),
                TokenKind::Keyword(Keyword::True) => Value::Constant(Constant::Bool(true)),
                TokenKind::Keyword(Keyword::False) => Value::Constant(Constant::Bool(false)),
                TokenKind::Keyword(keyword) => {
                    return Err(reserved_word(
                        keyword,
                        position,
                        "be an argument (quote it to make it a string)",
                    ));
                }
                _ => return Err(unexpected(&token, "an argument")),
            };
            let first = token;
            list.arguments.push(Argument {
                value: value.into(),
                operands: Vec::new(),
                span: first.span,
            });
            if is_operand(&first.kind) {
                self.lexer.read_operand();
                // Only what follows an operand can be a sign.
                if self.peek_is(|kind| matches!(kind, TokenKind::Sign(_)))? {
                    if !sums {
                        return Err(sum_not_allowed(self.next()?.position()));
                    }
                    let mut operands = Vec::new();
                    let result = operand(&first, &mut operands)
                        .and_then(|value| self.signs(Expression::of(value), &mut operands));
                    if let Some(argument) = list.arguments.last_mut() {
                        argument.span = self.cover(first.span);
                        argument.operands = operands;
                        if let Ok(sum) = &result {
                            argument.value = sum.clone().into();
                        }
                    }
                    result?;
                }
            }
            let token = self.next()?;
            match token.kind {
                TokenKind::Comma => {}
                TokenKind::RightParen => {
                    list.close = Some(token.span);
                    return Ok(());
                }
                TokenKind::LeftParen => {
                    return Err(LoadError::new(
                        LoadErrorKind::NestedTerm,
                        token.position(),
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
                token.position(),
                format!("'()' is not allowed: {advice}"),
            ));
        }
        Ok(())
    }

    // --- Limits -------------------------------------------------------------------------------

    fn limit_clause(&mut self, first: usize, keyword: Span) -> Clause {
        let mut draft = LimitDraft::default();
        let value = self.limit(&mut draft);
        if value.is_err() {
            self.recover(first);
        }
        Clause::Limit(LimitClause {
            keyword,
            count: draft.count,
            per: draft.per,
            key: draft.key,
            patterns: draft.patterns,
            period: draft.period,
            extent: self.extent(first),
            value,
        })
    }

    /// A limit clause after the word `limit`: the count, `per` and the key variables if there is a
    /// key, then the patterns.
    fn limit(&mut self, draft: &mut LimitDraft) -> Result<Limit, LoadError> {
        let token = self.next()?;
        let count = match token.kind {
            TokenKind::Integer(value) => u32::try_from(value)
                .ok()
                .filter(|count| (1..=Limit::MAX_COUNT).contains(count)),
            TokenKind::Double(_) => None,
            _ => return Err(unexpected(&token, "a limit's count")),
        };
        let count = count.ok_or_else(|| {
            LoadError::new(
                LoadErrorKind::InvalidLimit,
                token.position(),
                format!(
                    "a limit's count is a whole number from 1 to {}",
                    Limit::MAX_COUNT
                ),
            )
        })?;
        draft.count = Some(token.span);

        if self.peek_is(|kind| matches!(kind, TokenKind::Keyword(Keyword::Per)))? {
            draft.per = Some(self.next()?.span);
            loop {
                let token = self.next()?;
                let TokenKind::Variable(name) = &token.kind else {
                    return Err(unexpected(&token, "a key variable"));
                };
                draft.key.push(Parameter {
                    variable: variable(name, token.position())?,
                    span: token.span,
                });
                if !self.peek_is(|kind| matches!(kind, TokenKind::Comma))? {
                    break;
                }
                self.next()?;
            }
        }

        let patterns = self.terms(&mut draft.patterns)?;
        let token = self.next()?;
        if !matches!(token.kind, TokenKind::Period) {
            return Err(unexpected(&token, "',' or '.'"));
        }
        draft.period = Some(token.span);
        let key = draft.key.iter().map(|variable| variable.variable.clone());
        Ok(Limit::new(count, key, patterns))
    }

    // --- Operators ----------------------------------------------------------------------------

    fn operator_clause(&mut self, first: usize, keyword: Span) -> Clause {
        let mut draft = OperatorDraft::default();
        let value = self.operator(&mut draft);
        if value.is_err() {
            self.recover(first);
        }
        Clause::Operator(OperatorClause {
            keyword,
            name: draft.name,
            parameters: draft.parameters,
            sections: draft.sections,
            period: draft.period,
            extent: self.extent(first),
            value,
        })
    }

    /// An operator clause after the word `operator`.
    fn operator(&mut self, draft: &mut OperatorDraft) -> Result<OperatorSchema, LoadError> {
        let token = self.next()?;
        let name = match token.kind {
            TokenKind::Identifier(name) => name,
            TokenKind::Keyword(keyword) => {
                return Err(reserved_word(keyword, token.position(), "name an operator"));
            }
            _ => return Err(unexpected(&token, "an operator name")),
        };
        let name_position = token.span.start();
        draft.name = Some(Name {
            text: name.clone(),
            span: token.span,
        });

        let parameters = if self.peek_is(|kind| matches!(kind, TokenKind::LeftParen))? {
            let open = self.next()?;
            let list = draft.parameters.insert(ParameterList {
                open: open.span,
                parameters: Vec::new(),
                close: None,
                span: open.span,
            });
            let result = self.parameters(list);
            list.span = self.cover(open.span);
            result?;
            list.parameters
                .iter()
                .map(|parameter| parameter.variable.clone())
                .collect()
        } else {
            Vec::new()
        };

        let mut values = SectionValues::default();
        loop {
            let token = self.next()?;
            let keyword = match token.kind {
                TokenKind::Period => {
                    draft.period = Some(token.span);
                    break;
                }
                TokenKind::Keyword(
                    keyword @ (Keyword::Cost | Keyword::Needs | Keyword::Adds | Keyword::Drops),
                ) => keyword,
                _ => return Err(unexpected(&token, "a section word or '.'")),
            };
            let (section, result) = self.section(keyword, token.span, &mut values);
            draft.sections.push(section);
            result?;
        }

        let SectionValues {
            cost,
            needs,
            adds,
            drops,
        } = values;
        let Conditions { facts, comparisons } = needs.unwrap_or_default();
        let schema = OperatorSchema::new(&name, parameters, facts, [], drops.unwrap_or_default())
            .map_err(|error| constructor_error(&error, name_position))?
            .with_comparisons(comparisons)
            .with_add_list(adds.unwrap_or_default());
        Ok(match cost {
            Some(cost) => schema.with_cost(ActionCost::Static(cost)),
            None => schema,
        })
    }

    /// One section after its keyword: `duplicateSection` at the keyword if the operator already
    /// has it, else its body. The section node is returned even when its body has an error.
    fn section(
        &mut self,
        keyword: Keyword,
        keyword_span: Span,
        values: &mut SectionValues,
    ) -> (Section, Result<(), LoadError>) {
        let used = match keyword {
            Keyword::Cost => values.cost.is_some(),
            Keyword::Needs => values.needs.is_some(),
            Keyword::Adds => values.adds.is_some(),
            _ => values.drops.is_some(),
        };
        let mut section = Section {
            keyword: keyword_span,
            body: match keyword {
                Keyword::Cost => SectionBody::Cost(None),
                Keyword::Needs => SectionBody::Needs(Vec::new()),
                Keyword::Adds => SectionBody::Adds(Vec::new()),
                _ => SectionBody::Drops(Vec::new()),
            },
            comparisons: Vec::new(),
            span: keyword_span,
        };
        let result = if used {
            Err(LoadError::new(
                LoadErrorKind::DuplicateSection,
                keyword_span.start(),
                format!(
                    "the '{}' section appears twice in one operator",
                    keyword.word()
                ),
            ))
        } else if keyword == Keyword::Cost {
            self.cost().map(|value| {
                values.cost = Some(value.cost);
                section.body = SectionBody::Cost(Some(value));
            })
        } else {
            let mut items = Items::default();
            let result = self.section_items(keyword, &mut items, values);
            section.comparisons = items.comparisons;
            section.body = match keyword {
                Keyword::Needs => SectionBody::Needs(items.terms),
                Keyword::Adds => SectionBody::Adds(items.terms),
                _ => SectionBody::Drops(items.terms),
            };
            result
        };
        section.span = self.cover(keyword_span);
        (section, result)
    }

    /// The items of a `needs`, `adds` or `drops` section, after its keyword.
    fn section_items(
        &mut self,
        keyword: Keyword,
        items: &mut Items,
        values: &mut SectionValues,
    ) -> Result<(), LoadError> {
        match keyword {
            Keyword::Needs => {
                let mut needs = Conditions::default();
                self.list(|parser| parser.condition(items, &mut needs))?;
                values.needs = Some(needs);
            }
            Keyword::Adds => {
                let mut adds = Vec::new();
                self.list(|parser| {
                    adds.push(parser.effect(&mut items.terms, true)?);
                    Ok(())
                })?;
                values.adds = Some(adds);
            }
            _ => values.drops = Some(self.terms(&mut items.terms)?),
        }
        Ok(())
    }

    /// An operator's parameter list after its `(`, through its `)`.
    fn parameters(&mut self, list: &mut ParameterList) -> Result<(), LoadError> {
        self.reject_empty_parentheses("an operator with no parameters has no parameter list")?;
        loop {
            let token = self.next()?;
            match token.kind {
                TokenKind::Variable(ref name) => list.parameters.push(Parameter {
                    variable: variable(name, token.position())?,
                    span: token.span,
                }),
                TokenKind::Identifier(_)
                | TokenKind::Keyword(_)
                | TokenKind::Integer(_)
                | TokenKind::Double(_)
                | TokenKind::Str(_) => {
                    return Err(LoadError::new(
                        LoadErrorKind::ParameterNotVariable,
                        token.position(),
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
                TokenKind::RightParen => {
                    list.close = Some(token.span);
                    return Ok(());
                }
                _ => return Err(unexpected(&token, "',' or ')'")),
            }
        }
    }

    /// The number after `cost`: finite by construction, and here checked not negative.
    fn cost(&mut self) -> Result<CostValue, LoadError> {
        let token = self.next()?;
        let value = match token.kind {
            // An integer cost becomes the double of the same value (the nearest one, beyond 2^53).
            #[allow(clippy::cast_precision_loss)]
            TokenKind::Integer(value) => value as f64,
            TokenKind::Double(value) => value.get(),
            _ => return Err(unexpected(&token, "a cost")),
        };
        // `-0` and `-0.0` are not negative: both are a cost of 0.
        let cost = Cost::new(value).map_err(|_| {
            LoadError::new(
                LoadErrorKind::InvalidCost,
                token.position(),
                "a cost must not be negative",
            )
        })?;
        Ok(CostValue {
            cost,
            span: token.span,
        })
    }

    // --- Goals --------------------------------------------------------------------------------

    fn goal_clause(&mut self, first: usize, name: Option<Name>, query: Span) -> Clause {
        let mut items = Items::default();
        let mut period = None;
        let value = self.goal(name.as_ref(), &mut items, &mut period);
        if value.is_err() {
            self.recover(first);
        }
        Clause::Goal(GoalClause {
            name,
            query,
            conditions: items.terms,
            comparisons: items.comparisons,
            period,
            extent: self.extent(first),
            value,
        })
    }

    /// A goal clause after its `?-`: `.` for the empty goal, or conditions and then `.`.
    fn goal(
        &mut self,
        name: Option<&Name>,
        items: &mut Items,
        period: &mut Option<Span>,
    ) -> Result<GoalValue, LoadError> {
        let name = name
            .map(|name| symbol(&name.text, name.span.start()))
            .transpose()?;
        let mut conditions = Conditions::default();
        if !self.peek_is(|kind| matches!(kind, TokenKind::Period))? {
            self.list(|parser| parser.condition(items, &mut conditions))?;
        }
        let token = self.next()?;
        if !matches!(token.kind, TokenKind::Period) {
            return Err(unexpected(&token, "',' or '.'"));
        }
        *period = Some(token.span);
        Ok(GoalValue {
            name,
            goal: Goal::with_comparisons(conditions.facts, conditions.comparisons),
        })
    }
}

/// Whether a token can be an operand: a variable or a number.
fn is_operand(kind: &TokenKind) -> bool {
    matches!(
        kind,
        TokenKind::Variable(_) | TokenKind::Integer(_) | TokenKind::Double(_)
    )
}

/// The operand that `token` is, which is also added to `operands`.
fn operand(token: &Read, operands: &mut Vec<Operand>) -> Result<OperandValue, LoadError> {
    let number = match &token.kind {
        TokenKind::Variable(name) => {
            let value = OperandValue::Variable(variable(name, token.position())?);
            operands.push(Operand {
                value: value.clone(),
                span: token.span,
            });
            return Ok(value);
        }
        TokenKind::Integer(value) => Number::from_constant(&Constant::Long(*value)),
        TokenKind::Double(value) => Number::from_constant(&Constant::Double(*value)),
        _ => None,
    };
    let value =
        OperandValue::Number(number.ok_or_else(|| unexpected(token, "a variable or a number"))?);
    operands.push(Operand {
        value: value.clone(),
        span: token.span,
    });
    Ok(value)
}

fn sum_not_allowed(position: Position) -> LoadError {
    LoadError::new(
        LoadErrorKind::ExpressionNotAllowed,
        position,
        "a sum may stand only in 'adds' and in a comparison",
    )
}

/// The error for a token the grammar does not accept at this place: `unexpectedEndOfText` at the
/// end of the text, otherwise `unexpectedToken` at the token.
fn unexpected(token: &Read, expected: &str) -> LoadError {
    if matches!(token.kind, TokenKind::End) {
        LoadError::new(
            LoadErrorKind::UnexpectedEndOfText,
            token.position(),
            format!("the text ends where {expected} is required"),
        )
    } else {
        LoadError::new(
            LoadErrorKind::UnexpectedToken,
            token.position(),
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
// them. Their errors are still mapped to values, never unwrapped, so parsing cannot panic.

fn symbol(name: &str, position: Position) -> Result<Symbol, LoadError> {
    Symbol::new(name).map_err(|error| constructor_error(&error, position))
}

fn variable(name: &str, position: Position) -> Result<Variable, LoadError> {
    Variable::new(name).map_err(|error| constructor_error(&error, position))
}

fn constructor_error(error: &impl std::fmt::Display, position: Position) -> LoadError {
    LoadError::new(LoadErrorKind::UnexpectedToken, position, error.to_string())
}

//! The functional core: everything the server tells a client about one document, computed from
//! its text alone.
//!
//! [`Analysis::new`] parses the text once with the language layer's recovering parser
//! ([`planter_language::syntax`]) and, when the text has no syntax error, loads it with
//! [`planter_language::load`] for its semantic errors. Every query is then a pure function of that
//! analysis (and, for diagnostics, a [`LintConfig`]). Positions here are the language's: 1-based
//! lines and code-point columns ([`Position`]). The shell converts them to the protocol's
//! encoding.
//!
//! Lints are defined by predicate roles. A predicate is a functor with an arity; an occurrence
//! **supplies** it (an initial fact or an `adds` term), **reads** it (a `needs` term or a goal
//! condition), or **drops** it (a `drops` term). An occurrence in a limit does none of these.

use std::collections::{BTreeMap, HashMap, HashSet};
use std::fmt::Write as _;

use planter_language::syntax::{
    Clause, Comparison, Keyword, LimitClause, OperatorClause, SectionBody, Span, SyntaxTree, Term,
    TokenKind, parse,
};
use planter_language::{LoadError, Position, load};
use planter_planner::Cost;

use crate::config::{Lint, LintConfig, Severity};

/// A range of text: from `start` to `end` (exclusive), in the language's positions.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct TextRange {
    /// The position of the first code point.
    pub start: Position,
    /// The position just after the last code point.
    pub end: Position,
}

impl TextRange {
    fn between(start: Span, end: Span) -> Self {
        Self {
            start: start.start(),
            end: end.end(),
        }
    }

    fn contains(self, at: Position) -> bool {
        self.start <= at && at <= self.end
    }
}

impl From<Span> for TextRange {
    fn from(span: Span) -> Self {
        Self {
            start: span.start(),
            end: span.end(),
        }
    }
}

/// What a diagnostic's code is.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum DiagnosticCode {
    /// A load error, coded by its kind's name (`nonGroundFact`, ...).
    Load(planter_language::LoadErrorKind),
    /// A lint finding, coded by its ID.
    Lint(Lint),
}

impl DiagnosticCode {
    /// The code as reported: the load error kind's name or the lint's ID.
    #[must_use]
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Load(kind) => kind.name(),
            Self::Lint(lint) => lint.id(),
        }
    }
}

/// One diagnostic: a load error or a lint finding.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Diagnostic {
    /// Where it applies. A load error's range starts at the load error's position.
    pub range: TextRange,
    /// How it is shown. Load errors are always [`Severity::Error`].
    pub severity: Severity,
    /// The load error kind or the lint.
    pub code: DiagnosticCode,
    /// A human-readable message.
    pub message: String,
}

/// What a document symbol is.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum SymbolKind {
    /// An initial fact.
    Fact,
    /// A limit.
    Limit,
    /// An operator.
    Operator,
    /// An operator's section (a child of its operator).
    Section,
    /// A goal.
    Goal,
}

/// One entry of the document's outline.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Symbol {
    /// The name shown.
    pub name: String,
    /// More detail shown next to it.
    pub detail: Option<String>,
    /// What it is.
    pub kind: SymbolKind,
    /// The whole clause (or section).
    pub range: TextRange,
    /// The part to select: the name, functor, or keyword. Inside [`range`](Self::range).
    pub selection: TextRange,
    /// The sections of an operator; empty otherwise.
    pub children: Vec<Symbol>,
}

/// Hover content for the symbol under the cursor.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Hover {
    /// The content, as Markdown.
    pub markdown: String,
    /// The symbol hovered.
    pub range: TextRange,
}

/// What a completion item is.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum CompletionKind {
    /// A reserved word or `?-`.
    Keyword,
    /// A predicate the document uses.
    Predicate,
    /// A variable of the clause, without its `?`.
    Variable,
}

/// One completion item.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Completion {
    /// The text inserted.
    pub label: String,
    /// What it is.
    pub kind: CompletionKind,
    /// For a predicate, `name/arity`.
    pub detail: Option<String>,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
enum Role {
    Fact,
    Needs,
    Adds,
    Drops,
    Goal,
    /// A limit's pattern: it neither supplies nor reads the predicate.
    Limit,
}

impl Role {
    const fn supplies(self) -> bool {
        matches!(self, Self::Fact | Self::Adds)
    }

    const fn reads(self) -> bool {
        matches!(self, Self::Needs | Self::Goal)
    }
}

/// One predicate occurrence.
#[derive(Clone, Debug)]
struct Occurrence {
    name: String,
    arity: usize,
    role: Role,
    /// The functor alone.
    functor: TextRange,
    /// From the functor through its closing parenthesis.
    term: TextRange,
    clause: usize,
}

impl Occurrence {
    fn key(&self) -> (&str, usize) {
        (self.name.as_str(), self.arity)
    }
}

/// What the cursor is on.
#[derive(Clone, Copy, Debug)]
enum Target<'a> {
    Operator(usize),
    /// The word `limit` of the limit clause with this index.
    Limit(usize),
    Predicate(&'a str, usize),
    Variable(usize, &'a str),
}

/// One document's text, syntax tree, and loader verdict.
#[derive(Clone, Debug)]
pub struct Analysis {
    text: String,
    tree: SyntaxTree,
    semantic_errors: Vec<LoadError>,
    occurrences: Vec<Occurrence>,
}

impl Analysis {
    /// Analyzes `text`. Never fails: a broken text still has a tree.
    #[must_use]
    pub fn new(text: &str) -> Self {
        let tree = parse(text);
        let semantic_errors = if tree.first_error().is_none() {
            load(text)
                .err()
                .map(|errors| errors.to_vec())
                .unwrap_or_default()
        } else {
            Vec::new()
        };
        let occurrences = occurrences(&tree);
        Self {
            text: text.to_owned(),
            tree,
            semantic_errors,
            occurrences,
        }
    }

    /// The syntax tree.
    #[must_use]
    pub fn tree(&self) -> &SyntaxTree {
        &self.tree
    }

    fn source(&self, span: Span) -> &str {
        &self.text[span.bytes()]
    }

    /// The text from the start of `first` through the end of `last`.
    fn source_between(&self, first: Span, last: Span) -> &str {
        &self.text[first.bytes().start..last.bytes().end]
    }

    // ----- diagnostics -----

    /// Every diagnostic, in this order: each clause's syntax error in source order; when there is
    /// none, the loader's semantic errors in its order; then, when there is no syntax error, the
    /// lint findings `config` enables, by position.
    #[must_use]
    pub fn diagnostics(&self, config: &LintConfig) -> Vec<Diagnostic> {
        let mut diagnostics: Vec<Diagnostic> = self
            .tree
            .errors()
            .chain(&self.semantic_errors)
            .map(|error| self.load_diagnostic(error))
            .collect();
        if self.tree.first_error().is_none() {
            diagnostics.extend(self.lints(config));
        }
        diagnostics
    }

    fn load_diagnostic(&self, error: &LoadError) -> Diagnostic {
        let start = error.position();
        let end = self
            .tree
            .tokens()
            .iter()
            .map(planter_language::syntax::Token::span)
            .find(|span| span.start() == start)
            .map_or(start, Span::end);
        Diagnostic {
            range: TextRange { start, end },
            severity: Severity::Error,
            code: DiagnosticCode::Load(error.kind()),
            message: error.message().to_owned(),
        }
    }

    /// The lint findings `config` enables, ordered by position then ID. Empty when the text has a
    /// syntax error.
    #[must_use]
    pub fn lints(&self, config: &LintConfig) -> Vec<Diagnostic> {
        if self.tree.first_error().is_some() {
            return Vec::new();
        }
        let mut diagnostics: Vec<Diagnostic> = self
            .findings()
            .into_iter()
            .filter_map(|(lint, occurrence, message)| {
                let setting = config.setting(lint);
                let severity = setting.severity()?;
                if setting.excludes(&occurrence.name, occurrence.arity) {
                    return None;
                }
                Some(Diagnostic {
                    range: occurrence.term,
                    severity,
                    code: DiagnosticCode::Lint(lint),
                    message,
                })
            })
            .collect();
        diagnostics.sort_by_key(|diagnostic| {
            (
                diagnostic.range.start,
                match diagnostic.code {
                    DiagnosticCode::Lint(lint) => Some(lint),
                    DiagnosticCode::Load(_) => None,
                },
            )
        });
        diagnostics
    }

    /// Every lint finding, before configuration: the lint, the occurrence, and a message.
    fn findings(&self) -> Vec<(Lint, &Occurrence, String)> {
        let supplied: HashSet<(&str, usize)> = self
            .occurrences
            .iter()
            .filter(|o| o.role.supplies())
            .map(Occurrence::key)
            .collect();
        let read: HashSet<(&str, usize)> = self
            .occurrences
            .iter()
            .filter(|o| o.role.reads())
            .map(Occurrence::key)
            .collect();
        let majority = majority_arities(&self.occurrences);

        let mut findings = Vec::new();
        for occurrence in &self.occurrences {
            let key = occurrence.key();
            let predicate = format!("`{}/{}`", key.0, key.1);
            if occurrence.role.reads() && !supplied.contains(&key) {
                let verb = if occurrence.role == Role::Goal {
                    "queried"
                } else {
                    "needed"
                };
                findings.push((
                    Lint::UnsuppliedPredicate,
                    occurrence,
                    format!(
                        "{predicate} is {verb} here, but no initial fact holds it and no operator adds it"
                    ),
                ));
            }
            if occurrence.role == Role::Adds && !read.contains(&key) {
                findings.push((
                    Lint::UnreadEffect,
                    occurrence,
                    format!(
                        "{predicate} is added here, but no operator needs it and no goal queries it"
                    ),
                ));
            }
            if occurrence.role == Role::Drops && !supplied.contains(&key) {
                findings.push((
                    Lint::PointlessDrop,
                    occurrence,
                    format!(
                        "{predicate} is dropped here, but no initial fact holds it and no operator adds it, so the drop has no effect"
                    ),
                ));
            }
            if let Some(&usual) = majority.get(key.0).filter(|&&usual| usual != key.1) {
                findings.push((
                    Lint::ArityMismatch,
                    occurrence,
                    format!(
                        "`{}` has {} argument{} here, but {} most often",
                        key.0,
                        key.1,
                        if key.1 == 1 { "" } else { "s" },
                        usual
                    ),
                ));
            }
            if occurrence.role == Role::Fact && !read.contains(&key) {
                findings.push((
                    Lint::UnreadFact,
                    occurrence,
                    format!(
                        "the initial fact {predicate} is never read: no operator needs it and no goal queries it"
                    ),
                ));
            }
            if occurrence.role == Role::Limit && !supplied.contains(&key) {
                findings.push((
                    Lint::PointlessLimit,
                    occurrence,
                    format!(
                        "{predicate} is limited here, but no initial fact holds it and no operator adds it, so the limit has no effect on it"
                    ),
                ));
            }
        }
        findings
    }

    // ----- symbols -----

    /// The outline: one symbol per fact, limit, operator, and goal clause, in source order. A clause the
    /// parser could not classify has none.
    #[must_use]
    pub fn symbols(&self) -> Vec<Symbol> {
        self.tree
            .clauses()
            .iter()
            .filter_map(|clause| self.symbol(clause))
            .collect()
    }

    fn symbol(&self, clause: &Clause) -> Option<Symbol> {
        let range = TextRange::from(clause.span());
        match clause {
            Clause::Fact(fact) => {
                let functor = fact.functor();
                let last = fact
                    .argument_list()
                    .map_or(functor.span(), planter_language::syntax::ArgumentList::span);
                Some(Symbol {
                    name: self.source_between(functor.span(), last).to_owned(),
                    detail: None,
                    kind: SymbolKind::Fact,
                    range,
                    selection: functor.span().into(),
                    children: Vec::new(),
                })
            }
            Clause::Limit(limit) => Some(Symbol {
                name: self.limit_text(limit),
                detail: None,
                kind: SymbolKind::Limit,
                range,
                selection: limit.keyword().into(),
                children: Vec::new(),
            }),
            Clause::Operator(operator) => {
                let (name, selection) = operator.name().map_or_else(
                    || ("operator".to_owned(), operator.keyword().into()),
                    |name| (name.text().to_owned(), name.span().into()),
                );
                let children = operator
                    .sections()
                    .iter()
                    .map(|section| {
                        let detail = match section.body() {
                            SectionBody::Cost(value) => value.map(|v| format_cost(v.cost())),
                            _ => Some(
                                self.items(section.terms(), section.comparisons())
                                    .join(", "),
                            ),
                        };
                        Symbol {
                            name: self.source(section.keyword()).to_owned(),
                            detail,
                            kind: SymbolKind::Section,
                            range: section.span().into(),
                            selection: section.keyword().into(),
                            children: Vec::new(),
                        }
                    })
                    .collect();
                Some(Symbol {
                    name,
                    detail: Some(self.signature(operator)),
                    kind: SymbolKind::Operator,
                    range,
                    selection,
                    children,
                })
            }
            Clause::Goal(goal) => {
                let (name, selection) = goal.name().map_or_else(
                    || ("(anonymous goal)".to_owned(), goal.query().into()),
                    |name| (name.text().to_owned(), name.span().into()),
                );
                Some(Symbol {
                    name,
                    detail: Some(self.items(goal.conditions(), goal.comparisons()).join(", ")),
                    kind: SymbolKind::Goal,
                    range,
                    selection,
                    children: Vec::new(),
                })
            }
            Clause::Unparsed(_) => None,
        }
    }

    /// The source of each term and comparison, in the order they are written.
    fn items(&self, terms: &[Term], comparisons: &[Comparison]) -> Vec<&str> {
        let mut spans: Vec<_> = terms
            .iter()
            .map(Term::span)
            .chain(comparisons.iter().map(Comparison::span))
            .collect();
        spans.sort_by_key(|span| span.bytes().start);
        spans.into_iter().map(|span| self.source(span)).collect()
    }

    /// A limit on one line, without its period: `limit 1 per ?item in(?item, ?room)`. A limit with
    /// a syntax error shows the parts that were read.
    fn limit_text(&self, limit: &LimitClause) -> String {
        let mut text = self.source(limit.keyword()).to_owned();
        if let Some(count) = limit.count() {
            let _ = write!(text, " {}", self.source(count));
        }
        if !limit.key().is_empty() {
            let key: Vec<_> = limit
                .key()
                .iter()
                .map(|variable| self.source(variable.span()))
                .collect();
            let _ = write!(text, " per {}", key.join(", "));
        }
        if !limit.patterns().is_empty() {
            let _ = write!(text, " {}", self.items(limit.patterns(), &[]).join(", "));
        }
        text
    }

    /// `Name(?a, ?b)`, or `Name` without parameters.
    fn signature(&self, operator: &OperatorClause) -> String {
        let mut signature = operator
            .name()
            .map_or_else(String::new, |name| name.text().to_owned());
        if !operator.parameters().is_empty() {
            let parameters: Vec<_> = operator
                .parameters()
                .iter()
                .map(|parameter| self.source(parameter.span()))
                .collect();
            let _ = write!(signature, "({})", parameters.join(", "));
        }
        signature
    }

    // ----- navigation -----

    fn target_at(&self, at: Position) -> Option<(Target<'_>, TextRange)> {
        for (index, clause) in self.tree.clauses().iter().enumerate() {
            if !TextRange::from(clause.span()).contains(at) {
                continue;
            }
            if let Some((variable, span)) = clause
                .variable_occurrences()
                .into_iter()
                .find(|&(_, span)| TextRange::from(span).contains(at))
            {
                return Some((Target::Variable(index, variable.name()), span.into()));
            }
            if let Clause::Limit(limit) = clause {
                let keyword = TextRange::from(limit.keyword());
                if keyword.contains(at) {
                    return Some((Target::Limit(index), keyword));
                }
            }
            let operator_name = match clause {
                Clause::Operator(operator) => operator.name(),
                _ => None,
            };
            if let Some(name) =
                operator_name.filter(|name| TextRange::from(name.span()).contains(at))
            {
                return Some((Target::Operator(index), name.span().into()));
            }
            if let Some(occurrence) = self
                .occurrences
                .iter()
                .find(|o| o.clause == index && o.functor.contains(at))
            {
                return Some((
                    Target::Predicate(&occurrence.name, occurrence.arity),
                    occurrence.functor,
                ));
            }
        }
        None
    }

    fn variable_ranges(&self, clause: usize, name: &str) -> Vec<TextRange> {
        self.tree.clauses()[clause]
            .variable_occurrences()
            .into_iter()
            .filter(|(variable, _)| variable.name() == name)
            .map(|(_, span)| span.into())
            .collect()
    }

    /// Where the symbol at `at` is defined: for a predicate, every occurrence that supplies it
    /// (initial facts and `adds` terms); for a variable, its first occurrence in its clause; for
    /// an operator name, the name itself. Empty when the cursor is on none of them.
    #[must_use]
    pub fn definition(&self, at: Position) -> Vec<TextRange> {
        match self.target_at(at) {
            Some((Target::Predicate(name, arity), _)) => self
                .occurrences
                .iter()
                .filter(|o| o.role.supplies() && o.key() == (name, arity))
                .map(|o| o.functor)
                .collect(),
            Some((Target::Variable(clause, name), _)) => self
                .variable_ranges(clause, name)
                .into_iter()
                .take(1)
                .collect(),
            Some((Target::Operator(_), range)) => vec![range],
            Some((Target::Limit(_), _)) | None => Vec::new(),
        }
    }

    /// Every occurrence of the symbol at `at`: for a predicate, every occurrence with its name
    /// and arity; for a variable, every occurrence of its name in its clause only; for an
    /// operator name, the name.
    #[must_use]
    pub fn references(&self, at: Position) -> Vec<TextRange> {
        match self.target_at(at) {
            Some((Target::Predicate(name, arity), _)) => self
                .occurrences
                .iter()
                .filter(|o| o.key() == (name, arity))
                .map(|o| o.functor)
                .collect(),
            Some((Target::Variable(clause, name), _)) => self.variable_ranges(clause, name),
            Some((Target::Operator(_), range)) => vec![range],
            Some((Target::Limit(_), _)) | None => Vec::new(),
        }
    }

    // ----- hover -----
    //
    // Names cannot hold a backtick, but a quoted string argument can, so source text goes
    // through `code_span`.

    /// Hover content for the symbol at `at`, as Markdown: an operator's signature, cost, and
    /// sections; a limit in a plain sentence, on the word `limit`; a predicate's name, arity, and
    /// supplier, reader, and dropper counts; a variable's clause and first occurrence.
    #[must_use]
    pub fn hover(&self, at: Position) -> Option<Hover> {
        let (target, range) = self.target_at(at)?;
        let markdown = match target {
            Target::Operator(index) => {
                let Clause::Operator(operator) = &self.tree.clauses()[index] else {
                    return None;
                };
                self.operator_hover(operator)
            }
            Target::Limit(index) => {
                let Clause::Limit(limit) = &self.tree.clauses()[index] else {
                    return None;
                };
                self.limit_hover(limit)?
            }
            Target::Predicate(name, arity) => self.predicate_hover(name, arity),
            Target::Variable(index, name) => {
                let first = self.variable_ranges(index, name).first().copied()?;
                format!(
                    "`?{name}`: a variable of {}, first at line {}, column {}",
                    Self::clause_description(&self.tree.clauses()[index]),
                    first.start.line(),
                    first.start.column()
                )
            }
        };
        Some(Hover { markdown, range })
    }

    fn operator_hover(&self, operator: &OperatorClause) -> String {
        let cost = operator
            .sections()
            .iter()
            .find_map(|section| match section.body() {
                SectionBody::Cost(value) => Some(value.map(|v| format_cost(v.cost()))),
                _ => None,
            });
        let cost = match cost {
            Some(Some(cost)) => cost,
            Some(None) => "unreadable".to_owned(),
            None => "1 (the default)".to_owned(),
        };
        let mut markdown = format!(
            "**operator** `{}`\n\ncost {cost}\n",
            self.signature(operator)
        );
        let mut sections = String::new();
        for (word, wanted) in [
            ("needs", Role::Needs),
            ("adds", Role::Adds),
            ("drops", Role::Drops),
        ] {
            let terms: Vec<_> = operator
                .sections()
                .iter()
                .filter(|section| section_role(section.body()) == Some(wanted))
                .flat_map(|section| self.items(section.terms(), section.comparisons()))
                .map(code_span)
                .collect();
            if !terms.is_empty() {
                let _ = writeln!(sections, "- {word} {}", terms.join(", "));
            }
        }
        if !sections.is_empty() {
            markdown.push('\n');
            markdown.push_str(&sections);
        }
        markdown
    }

    /// What a limit means, or `None` when the clause has a syntax error: a partly read limit
    /// would be explained wrongly.
    fn limit_hover(&self, clause: &LimitClause) -> Option<String> {
        let limit = clause.limit()?;
        let key: Vec<_> = limit
            .key()
            .iter()
            .map(|variable| format!("`?{}`", variable.name()))
            .collect();
        let scope = match key.as_slice() {
            [] => String::new(),
            [variable] => format!("for each {variable} "),
            _ => format!("for each combination of {} ", listed(&key, "and")),
        };
        let patterns: Vec<_> = clause
            .patterns()
            .iter()
            .map(|term| code_span(self.source(term.span())))
            .collect();
        let count = limit.count();
        let matches = if count == 1 {
            "fact matches"
        } else {
            "facts match"
        };
        Some(format!(
            "**limit**: {scope}at most {count} {matches} {}\n",
            listed(&patterns, "or")
        ))
    }

    fn predicate_hover(&self, name: &str, arity: usize) -> String {
        let matching = || {
            self.occurrences
                .iter()
                .filter(move |o| o.key() == (name, arity))
        };
        let count = |role: Role| matching().filter(|o| o.role == role).count();
        let facts = count(Role::Fact);
        let adds = count(Role::Adds);
        let needs = count(Role::Needs);
        let goals = count(Role::Goal);
        let drops = count(Role::Drops);
        format!(
            "**predicate** `{name}/{arity}`\n\n\
             - suppliers: {} ({facts} initial {}, {adds} `adds`)\n\
             - readers: {} ({needs} `needs`, {goals} {})\n\
             - droppers: {drops}\n",
            facts + adds,
            plural(facts, "fact", "facts"),
            needs + goals,
            plural(goals, "goal", "goals"),
        )
    }

    fn clause_description(clause: &Clause) -> String {
        match clause {
            Clause::Operator(operator) => operator.name().map_or_else(
                || "an operator".to_owned(),
                |name| format!("operator `{}`", name.text()),
            ),
            Clause::Goal(goal) => goal.name().map_or_else(
                || "the anonymous goal".to_owned(),
                |name| format!("goal `{}`", name.text()),
            ),
            Clause::Limit(limit) => format!("the limit on line {}", limit.span().start().line()),
            Clause::Fact(fact) => format!("the fact `{}`", fact.functor().text()),
            Clause::Unparsed(unparsed) => {
                format!("the clause at {}", unparsed.span().start())
            }
        }
    }

    // ----- completion -----

    /// What may come next at `at`, decided by the token before the cursor: at a clause start,
    /// `operator`, `?-`, `limit`, and the known predicates; after an operator's head or one of its
    /// sections, the section words the operator has not used; after a limit's count, `per` and the
    /// known predicates; after a section word, `?-`, a limit's key, or a comma between terms, the
    /// known predicates; and after `?`, the clause's variables. Works on a text with syntax
    /// errors.
    #[must_use]
    pub fn completions(&self, at: Position) -> Vec<Completion> {
        let tokens = self.tree.tokens();
        let mut previous = None;
        let mut typed = None;
        for (index, token) in tokens.iter().enumerate() {
            if matches!(token.kind(), TokenKind::End) {
                break;
            }
            let span = token.span();
            if span.end() <= at {
                previous = Some(index);
            } else {
                if span.start() < at {
                    typed = Some(index);
                }
                break;
            }
        }
        // A word that ends at the cursor is still being typed: its context is the token before.
        let word_at_cursor =
            previous.filter(|&index| tokens[index].span().end() == at && is_word(&tokens[index]));
        if let (None, Some(index)) = (typed, word_at_cursor) {
            typed = Some(index);
            previous = index.checked_sub(1);
        }

        if let Some(index) = typed.filter(|&index| {
            tokens[index].text().starts_with('?')
                && !matches!(tokens[index].kind(), TokenKind::Query)
        }) {
            return self.variable_completions(index);
        }

        let typed_span = typed.map(|index| TextRange::from(tokens[index].span()));
        let Some(previous) = previous else {
            return self.clause_start_completions(typed_span);
        };
        let Some(clause) = self
            .tree
            .clauses()
            .iter()
            .find(|clause| clause.tokens().contains(&previous))
        else {
            return self.clause_start_completions(typed_span);
        };
        let clause_tokens = &tokens[clause.tokens()];
        let before = &tokens[clause.tokens().start..=previous];
        if matches!(tokens[previous].kind(), TokenKind::Period) {
            return self.clause_start_completions(typed_span);
        }
        let depth = before
            .iter()
            .fold(0_i32, |depth, token| match token.kind() {
                TokenKind::LeftParen => depth + 1,
                TokenKind::RightParen => depth - 1,
                _ => depth,
            });
        if depth > 0 {
            return Vec::new();
        }
        let first = clause_tokens
            .first()
            .map(planter_language::syntax::Token::kind);
        if matches!(first, Some(TokenKind::Keyword(Keyword::Limit))) {
            return self.limit_completions(before, typed_span);
        }
        let is_operator = matches!(first, Some(TokenKind::Keyword(Keyword::Operator)));
        let is_goal = before
            .iter()
            .any(|token| matches!(token.kind(), TokenKind::Query));
        match tokens[previous].kind() {
            TokenKind::Keyword(Keyword::Needs | Keyword::Adds | Keyword::Drops)
            | TokenKind::Comma
                if is_operator =>
            {
                self.predicate_completions(typed_span)
            }
            TokenKind::Query | TokenKind::Comma if is_goal => {
                self.predicate_completions(typed_span)
            }
            _ if is_operator && may_end_section(before) => section_completions(clause_tokens),
            _ => Vec::new(),
        }
    }

    fn clause_start_completions(&self, typed: Option<TextRange>) -> Vec<Completion> {
        let mut items = vec![keyword("operator"), keyword("?-"), keyword("limit")];
        items.extend(self.predicate_completions(typed));
        items
    }

    /// What may follow `before`, a limit's tokens up to the cursor, outside any parentheses.
    fn limit_completions(
        &self,
        before: &[planter_language::syntax::Token],
        typed: Option<TextRange>,
    ) -> Vec<Completion> {
        let mut kinds = before
            .iter()
            .rev()
            .map(planter_language::syntax::Token::kind);
        match (kinds.next(), kinds.next()) {
            // The count.
            (Some(TokenKind::Integer(_)), _) => {
                let mut items = vec![keyword("per")];
                items.extend(self.predicate_completions(typed));
                items
            }
            // A comma after a key variable: another variable follows, which starts with `?`.
            (Some(TokenKind::Comma), Some(TokenKind::Variable(_))) => Vec::new(),
            (Some(TokenKind::Variable(_) | TokenKind::Comma), _) => {
                self.predicate_completions(typed)
            }
            _ => Vec::new(),
        }
    }

    fn predicate_completions(&self, typed: Option<TextRange>) -> Vec<Completion> {
        let mut seen = HashSet::new();
        self.occurrences
            .iter()
            .filter(|o| Some(o.functor) != typed)
            .filter(|o| seen.insert(o.key()))
            .map(|o| Completion {
                label: o.name.clone(),
                kind: CompletionKind::Predicate,
                detail: Some(format!("{}/{}", o.name, o.arity)),
            })
            .collect()
    }

    fn variable_completions(&self, typed: usize) -> Vec<Completion> {
        let Some(clause) = self
            .tree
            .clauses()
            .iter()
            .find(|clause| clause.tokens().contains(&typed))
        else {
            return Vec::new();
        };
        let mut seen = HashSet::new();
        clause
            .tokens()
            .filter(|&index| index != typed)
            .filter_map(|index| match self.tree.tokens()[index].kind() {
                TokenKind::Variable(name) => Some(name.as_str()),
                _ => None,
            })
            .filter(|name| seen.insert(*name))
            .map(|name| Completion {
                label: name.to_owned(),
                kind: CompletionKind::Variable,
                detail: Some(format!("?{name}")),
            })
            .collect()
    }
}

fn is_word(token: &planter_language::syntax::Token) -> bool {
    matches!(
        token.kind(),
        TokenKind::Identifier(_) | TokenKind::Keyword(_) | TokenKind::Variable(_)
    ) || (matches!(token.kind(), TokenKind::Error(_)) && token.text().starts_with('?'))
}

fn keyword(word: &str) -> Completion {
    Completion {
        label: word.to_owned(),
        kind: CompletionKind::Keyword,
        detail: None,
    }
}

/// Whether an operator's head or a section can end after `before`, the operator's tokens up to the
/// cursor, outside any parentheses.
fn may_end_section(before: &[planter_language::syntax::Token]) -> bool {
    let mut kinds = before
        .iter()
        .rev()
        .map(planter_language::syntax::Token::kind);
    match kinds.next() {
        Some(TokenKind::Identifier(_) | TokenKind::RightParen) => true,
        // A cost, or a comparison whose sign has been read.
        Some(TokenKind::Integer(_) | TokenKind::Double(_) | TokenKind::Variable(_)) => kinds
            .find_map(|kind| match kind {
                TokenKind::Relation(_) | TokenKind::Keyword(Keyword::Cost) => Some(true),
                TokenKind::Comma | TokenKind::Keyword(_) => Some(false),
                _ => None,
            })
            .unwrap_or(false),
        _ => false,
    }
}

/// The section words an operator clause has not used yet, in canonical order.
fn section_completions(clause_tokens: &[planter_language::syntax::Token]) -> Vec<Completion> {
    let mut depth = 0_i32;
    let mut used = HashSet::new();
    for token in clause_tokens {
        match token.kind() {
            TokenKind::LeftParen => depth += 1,
            TokenKind::RightParen => depth -= 1,
            TokenKind::Keyword(word) if depth == 0 => {
                used.insert(word.word());
            }
            _ => {}
        }
    }
    [Keyword::Cost, Keyword::Needs, Keyword::Adds, Keyword::Drops]
        .into_iter()
        .map(Keyword::word)
        .filter(|word| !used.contains(word))
        .map(keyword)
        .collect()
}

fn section_role(body: &SectionBody) -> Option<Role> {
    match body {
        SectionBody::Cost(_) => None,
        SectionBody::Needs(_) => Some(Role::Needs),
        SectionBody::Adds(_) => Some(Role::Adds),
        SectionBody::Drops(_) => Some(Role::Drops),
    }
}

fn format_cost(cost: Cost) -> String {
    cost.value().to_string()
}

/// A Markdown code span holding `text` verbatim: the fence is one backtick longer than the
/// longest run inside, and padded with spaces when `text` starts or ends with a backtick.
fn code_span(text: &str) -> String {
    let mut longest = 0;
    let mut run = 0;
    for c in text.chars() {
        run = if c == '`' { run + 1 } else { 0 };
        longest = longest.max(run);
    }
    let fence = "`".repeat(longest + 1);
    let pad = if text.starts_with('`') || text.ends_with('`') {
        " "
    } else {
        ""
    };
    format!("{fence}{pad}{text}{pad}{fence}")
}

/// `a`, `a or b`, or `a, b or c`, with `word` before the last item.
fn listed(items: &[String], word: &str) -> String {
    match items {
        [] => String::new(),
        [only] => only.clone(),
        [first @ .., last] => format!("{} {word} {last}", first.join(", ")),
    }
}

fn plural<'a>(count: usize, one: &'a str, many: &'a str) -> &'a str {
    if count == 1 { one } else { many }
}

/// Every predicate occurrence in the tree, in source order.
fn occurrences(tree: &SyntaxTree) -> Vec<Occurrence> {
    let mut occurrences = Vec::new();
    for (clause_index, clause) in tree.clauses().iter().enumerate() {
        let mut push = |name: &planter_language::syntax::Name,
                        arguments: Option<&planter_language::syntax::ArgumentList>,
                        role: Role| {
            let functor = TextRange::from(name.span());
            let term =
                arguments.map_or(functor, |list| TextRange::between(name.span(), list.span()));
            occurrences.push(Occurrence {
                name: name.text().to_owned(),
                arity: arguments.map_or(0, |list| list.arguments().len()),
                role,
                functor,
                term,
                clause: clause_index,
            });
        };
        match clause {
            Clause::Fact(fact) => push(fact.functor(), fact.argument_list(), Role::Fact),
            Clause::Limit(limit) => {
                for term in limit.patterns() {
                    push(term.functor(), term.argument_list(), Role::Limit);
                }
            }
            Clause::Operator(operator) => {
                for section in operator.sections() {
                    let Some(role) = section_role(section.body()) else {
                        continue;
                    };
                    for term in section.terms() {
                        push(term.functor(), term.argument_list(), role);
                    }
                }
            }
            Clause::Goal(goal) => {
                for term in goal.conditions() {
                    push(term.functor(), term.argument_list(), Role::Goal);
                }
            }
            Clause::Unparsed(_) => {}
        }
    }
    occurrences
}

/// For each functor used with two or more arities, its most frequent arity; ties go to the arity
/// seen first.
fn majority_arities(occurrences: &[Occurrence]) -> HashMap<&str, usize> {
    // name -> arity -> (count, first index)
    let mut counts: BTreeMap<&str, BTreeMap<usize, (usize, usize)>> = BTreeMap::new();
    for (index, occurrence) in occurrences.iter().enumerate() {
        let entry = counts
            .entry(occurrence.name.as_str())
            .or_default()
            .entry(occurrence.arity)
            .or_insert((0, index));
        entry.0 += 1;
    }
    counts
        .into_iter()
        .filter(|(_, arities)| arities.len() > 1)
        .filter_map(|(name, arities)| {
            arities
                .into_iter()
                .max_by(|(_, (count_a, first_a)), (_, (count_b, first_b))| {
                    count_a.cmp(count_b).then(first_b.cmp(first_a))
                })
                .map(|(arity, _)| (name, arity))
        })
        .collect()
}

#[cfg(test)]
mod tests {
    use super::code_span;

    #[test]
    fn code_span_fences_past_the_longest_backtick_run() {
        assert_eq!(code_span("felled(oak)"), "`felled(oak)`");
        assert_eq!(code_span(r#"say("a`b")"#), r#"``say("a`b")``"#);
        assert_eq!(code_span(r#"say("``")"#), r#"```say("``")```"#);
        assert_eq!(code_span("`x"), "`` `x ``");
    }
}

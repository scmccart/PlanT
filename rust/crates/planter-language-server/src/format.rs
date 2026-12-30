//! The formatter: clause-local canonical layout over the lossless syntax tree.
//!
//! Pure: a text (or its tree) in, the formatted text out, or `None` when the text has a syntax
//! error. The rules are `docs/designs/language-server.md`, "Formatting":
//!
//! - Each clause is laid out as the canonical writer lays out a clause of its kind
//!   (`docs/designs/language.md`, "Canonical layout"): the operator head on one line with its
//!   cost, then `needs`, `adds`, `drops`, each on its own line indented four spaces; list items
//!   separated by `, `; constants spelled as the writer spells them. A `cost 1` is omitted, as the
//!   writer omits it, unless a comment is attached to it.
//! - Clauses keep their source order, and so do the items of a list, so a comparison stays where it
//!   is written. Sections are the one reordering, and the comments attached to a section's tokens
//!   move with it.
//! - A comment on its own line keeps its own line, indented as the line of the token after it. A
//!   comment after a token on the same line stays at the end of that output line, after one
//!   space, and the next token starts a new line.
//! - Blank lines between clauses are kept, a run collapsed to one; blank lines inside a clause and
//!   at either end of the text are removed. The output uses line feeds only and ends with exactly
//!   one (the empty text stays empty). A leading byte order mark is kept.
//!
//! Comments belong to tokens, not to places in the text: the comments on their own lines before
//! a token are its leading comments, and a comment after a token on the same line is its trailing
//! comment. Every token is emitted exactly once, so every comment is too, in order except where a
//! section moves.

use std::collections::HashMap;

use planter_language::RESERVED_WORDS;
use planter_language::syntax::{
    Argument, Clause, Comparison, Keyword, OperatorClause, SectionBody, Span, SyntaxTree, Term,
    TokenKind, TriviaKind, parse,
};
use planter_planner::{EffectArgument, Operand};
use planter_unification::{Constant, Term as Value};

/// Formats `text`, or returns `None` when it has a syntax error.
///
/// # Examples
///
/// ```
/// use planter_language_server::format::format_text;
///
/// let text = "operator Chop( ?t )  adds log( ?t ) // keep\n needs tree(?t, \"oak\").";
/// assert_eq!(
///     format_text(text).unwrap(),
///     "operator Chop(?t)\n    needs tree(?t, oak)\n    adds log(?t) // keep\n    .\n",
/// );
/// assert_eq!(format_text("tree(oak"), None);
/// ```
#[must_use]
pub fn format_text(text: &str) -> Option<String> {
    format(&parse(text))
}

/// Formats the text `tree` was parsed from, or returns `None` when it has a syntax error.
#[must_use]
pub fn format(tree: &SyntaxTree) -> Option<String> {
    if tree.first_error().is_some() {
        return None;
    }
    let comments = Comments::new(tree);
    let mut emitter = Emitter::new(tree, &comments);
    for clause in tree.clauses() {
        emitter.rewrites.extend(rewrites(tree, clause));
        for (index, (token, layout)) in layout(tree, &comments, clause).into_iter().enumerate() {
            emitter.token(token, layout, index == 0);
        }
    }
    Some(emitter.finish())
}

/// Where a token goes relative to the one emitted before it.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Separator {
    /// Directly after it: `(`, `)`, `,`, `.`, and the first item of a list.
    Glue,
    /// After one space.
    Space,
    /// At the start of a new line, indented this many spaces.
    Line(usize),
}

/// A token's place in the output: its separator, and the indentation it takes when a comment
/// forces it onto a new line (which is also where its leading comments go).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
struct Layout {
    separator: Separator,
    indent: usize,
}

const CLAUSE: Layout = Layout {
    separator: Separator::Line(0),
    indent: 0,
};
const SECTION: Layout = Layout {
    separator: Separator::Line(4),
    indent: 4,
};
/// The cost goes on the head line; a comment before it puts it at a section's indentation.
const COST: Layout = Layout {
    separator: Separator::Space,
    indent: 4,
};
/// The indentation of a token a comment forced onto a new line inside a clause: a list
/// continuation.
const CONTINUATION: usize = 8;
/// The indentation of a clause's period that a comment forced onto a new line: it ends the
/// clause rather than continuing a list, so it sits at the section indentation.
const PERIOD: usize = 4;

/// What sits on its own line before a token.
#[derive(Clone, Debug, PartialEq, Eq)]
enum Leading {
    /// A blank line (a run of them, already collapsed).
    Blank,
    /// A comment on its own line, without its line ending.
    Comment(String),
}

/// Every token's comments, read once from the trivia.
struct Comments {
    leading: Vec<Vec<Leading>>,
    trailing: Vec<Option<String>>,
    byte_order_mark: bool,
}

impl Comments {
    fn new(tree: &SyntaxTree) -> Self {
        let tokens = tree.tokens();
        let mut leading = vec![Vec::new(); tokens.len()];
        let mut trailing = vec![None; tokens.len()];
        let mut byte_order_mark = false;
        for (index, token) in tokens.iter().enumerate() {
            // The first token has no token before it, so every comment before it is on its own
            // line.
            let mut own_line = index == 0;
            let mut line_feeds = 0;
            let items = &mut leading[index];
            for trivia in token.leading_trivia() {
                match trivia.kind() {
                    TriviaKind::ByteOrderMark => byte_order_mark = true,
                    TriviaKind::Whitespace => {
                        let count = trivia.text().matches('\n').count();
                        line_feeds += count;
                        own_line |= count > 0;
                    }
                    TriviaKind::Comment => {
                        let text = comment_text(trivia.text());
                        if own_line {
                            push_blank(items, line_feeds);
                            items.push(Leading::Comment(text));
                        } else {
                            trailing[index - 1] = Some(text);
                        }
                        // A comment runs to the end of its line, so the line feed after it is
                        // the first of the run that follows.
                        own_line = true;
                        line_feeds = 0;
                    }
                }
            }
            push_blank(items, line_feeds);
        }
        Self {
            leading,
            trailing,
            byte_order_mark,
        }
    }

    /// Whether a comment is attached to any of `tokens`.
    fn any(&self, tokens: &[usize]) -> bool {
        tokens.iter().any(|&token| {
            self.trailing[token].is_some()
                || self.leading[token]
                    .iter()
                    .any(|item| matches!(item, Leading::Comment(_)))
        })
    }
}

/// Two line feeds in one run of whitespace end a blank line.
fn push_blank(items: &mut Vec<Leading>, line_feeds: usize) {
    if line_feeds >= 2 && items.last() != Some(&Leading::Blank) {
        items.push(Leading::Blank);
    }
}

/// A comment's text without trailing whitespace: under CRLF line endings the comment's trivia
/// keeps the `\r`, and the output uses line feeds only.
fn comment_text(text: &str) -> String {
    text.trim_end().to_owned()
}

struct Emitter<'a> {
    tree: &'a SyntaxTree,
    comments: &'a Comments,
    rewrites: HashMap<usize, String>,
    out: String,
    /// The last thing on the current line is a comment, so the next token starts a new line.
    break_pending: bool,
    /// A blank line was read before the next clause's first token.
    blank_pending: bool,
}

impl<'a> Emitter<'a> {
    fn new(tree: &'a SyntaxTree, comments: &'a Comments) -> Self {
        Self {
            tree,
            comments,
            rewrites: HashMap::new(),
            out: String::new(),
            break_pending: false,
            blank_pending: false,
        }
    }

    fn token(&mut self, token: usize, layout: Layout, starts_clause: bool) {
        self.leading(token, layout.indent, starts_clause);
        let separator = if self.break_pending {
            Separator::Line(layout.indent)
        } else {
            layout.separator
        };
        match separator {
            Separator::Glue => {}
            Separator::Space => self.out.push(' '),
            Separator::Line(indent) => self.new_line(indent),
        }
        let text = self
            .rewrites
            .get(&token)
            .map_or_else(|| self.tree.tokens()[token].text(), String::as_str);
        self.out.push_str(text);
        self.break_pending = false;
        if let Some(comment) = &self.comments.trailing[token] {
            self.out.push(' ');
            self.out.push_str(comment);
            self.break_pending = true;
        }
    }

    /// The comments on their own lines before `token`, and the blank lines among them when the
    /// token starts a clause (or is the end of the text).
    fn leading(&mut self, token: usize, indent: usize, keep_blanks: bool) {
        for item in &self.comments.leading[token] {
            match item {
                Leading::Blank => self.blank_pending |= keep_blanks,
                Leading::Comment(comment) => {
                    self.new_line(indent);
                    self.out.push_str(comment);
                    self.break_pending = true;
                }
            }
        }
    }

    /// Ends the current line, writes a pending blank line unless nothing has been written yet,
    /// and indents.
    fn new_line(&mut self, indent: usize) {
        if !self.out.is_empty() {
            self.out.push('\n');
            if self.blank_pending {
                self.out.push('\n');
            }
        }
        self.blank_pending = false;
        self.out.extend(std::iter::repeat_n(' ', indent));
    }

    fn finish(mut self) -> String {
        // The end-of-text token carries the comments after the last clause; a blank line before
        // nothing is dropped.
        let end = self.tree.tokens().len() - 1;
        self.leading(end, 0, true);
        if !self.out.is_empty() {
            self.out.push('\n');
        }
        if self.comments.byte_order_mark {
            self.out.insert(0, '\u{FEFF}');
        }
        self.out
    }
}

/// The index in `tree.tokens()` of the token that starts at `span`.
fn token_at(tree: &SyntaxTree, span: Span) -> usize {
    let start = span.bytes().start;
    tree.tokens()
        .partition_point(|token| token.span().bytes().start < start)
}

/// The tokens of a valid `clause` in output order, each with its layout.
fn layout(tree: &SyntaxTree, comments: &Comments, clause: &Clause) -> Vec<(usize, Layout)> {
    let range = clause.tokens();
    let order: Vec<usize> = match clause {
        Clause::Operator(operator) => operator_order(tree, comments, operator, range.end),
        _ => range.collect(),
    };
    let tokens = tree.tokens();
    let mut laid_out = Vec::with_capacity(order.len());
    let mut previous: Option<&TokenKind> = None;
    for (index, &token) in order.iter().enumerate() {
        let kind = tokens[token].kind();
        let layout = match kind {
            _ if index == 0 => CLAUSE,
            TokenKind::Keyword(Keyword::Needs | Keyword::Adds | Keyword::Drops) => SECTION,
            TokenKind::Keyword(Keyword::Cost) => COST,
            TokenKind::Period => Layout {
                separator: separator(previous, kind),
                indent: PERIOD,
            },
            _ => Layout {
                separator: separator(previous, kind),
                indent: CONTINUATION,
            },
        };
        laid_out.push((token, layout));
        previous = Some(kind);
    }
    laid_out
}

fn separator(previous: Option<&TokenKind>, kind: &TokenKind) -> Separator {
    match (previous, kind) {
        // `?- .`, as the writer writes an empty goal.
        (Some(TokenKind::Query), TokenKind::Period) => Separator::Space,
        (
            _,
            TokenKind::LeftParen | TokenKind::RightParen | TokenKind::Comma | TokenKind::Period,
        )
        | (Some(TokenKind::LeftParen), _) => Separator::Glue,
        _ => Separator::Space,
    }
}

/// An operator's tokens in output order: the head, its cost, then `needs`, `adds` and `drops`,
/// then the period. A section's tokens stay together, so their comments move with it.
fn operator_order(
    tree: &SyntaxTree,
    comments: &Comments,
    operator: &OperatorClause,
    end: usize,
) -> Vec<usize> {
    let start = token_at(tree, operator.keyword());
    let keywords: Vec<usize> = operator
        .sections()
        .iter()
        .map(|section| token_at(tree, section.keyword()))
        .collect();
    let period = operator
        .period()
        .map_or(end, |period| token_at(tree, period));
    let head_end = keywords.first().copied().unwrap_or(period);
    let mut sections: Vec<(u8, Vec<usize>)> = Vec::new();
    for (index, section) in operator.sections().iter().enumerate() {
        let tokens: Vec<usize> =
            (keywords[index]..keywords.get(index + 1).copied().unwrap_or(period)).collect();
        let rank = match section.body() {
            SectionBody::Cost(cost) => {
                let default =
                    cost.is_some_and(|cost| cost.cost().value().to_bits() == 1.0_f64.to_bits());
                if default && !comments.any(&tokens) {
                    continue;
                }
                0
            }
            SectionBody::Needs(_) => 1,
            SectionBody::Adds(_) => 2,
            SectionBody::Drops(_) => 3,
        };
        sections.push((rank, tokens));
    }
    // A stable sort: each section appears at most once in a valid operator anyway.
    sections.sort_by_key(|(rank, _)| *rank);
    let mut order: Vec<usize> = (start..head_end).collect();
    for (_, tokens) in sections {
        order.extend(tokens);
    }
    order.extend(period..end);
    order
}

/// The constants of a valid `clause` respelled as the writer spells them, by token index.
fn rewrites(tree: &SyntaxTree, clause: &Clause) -> Vec<(usize, String)> {
    let mut lists: Vec<&[Argument]> = Vec::new();
    let mut comparisons: &[Comparison] = &[];
    let mut rewrites = Vec::new();
    match clause {
        Clause::Fact(fact) => lists.push(fact.arguments()),
        Clause::Goal(goal) => {
            lists.extend(goal.conditions().iter().map(Term::arguments));
            comparisons = goal.comparisons();
        }
        Clause::Limit(clause) => {
            if let (Some(count), Some(limit)) = (clause.count(), clause.limit()) {
                rewrites.push((token_at(tree, count), limit.count().to_string()));
            }
            lists.extend(clause.patterns().iter().map(Term::arguments));
        }
        Clause::Operator(operator) => {
            for section in operator.sections() {
                if let SectionBody::Cost(Some(cost)) = section.body() {
                    rewrites.push((token_at(tree, cost.span()), cost.cost().to_string()));
                }
                lists.extend(section.terms().iter().map(Term::arguments));
                // Only `needs` holds comparisons, and a valid operator has one at most.
                if !section.comparisons().is_empty() {
                    comparisons = section.comparisons();
                }
            }
        }
        Clause::Unparsed(_) => {}
    }
    let arguments = || lists.iter().copied().flatten();
    for argument in arguments() {
        if let EffectArgument::Term(Value::Constant(constant)) = argument.value() {
            rewrites.push((token_at(tree, argument.span()), spell(constant)));
        }
    }
    let operands = arguments()
        .flat_map(Argument::operands)
        .chain(comparisons.iter().flat_map(Comparison::operands));
    for operand in operands {
        if let Operand::Number(number) = operand.value() {
            rewrites.push((token_at(tree, operand.span()), spell(number.constant())));
        }
    }
    rewrites
}

/// A constant as the writer spells it (`docs/designs/language.md`, "Canonical layout").
fn spell(constant: &Constant) -> String {
    match constant {
        Constant::Str(value) => {
            if is_identifier(value) && !RESERVED_WORDS.contains(&&**value) {
                return value.to_string();
            }
            let mut text = String::from('"');
            for c in value.chars() {
                match c {
                    '"' | '\\' => {
                        text.push('\\');
                        text.push(c);
                    }
                    '\n' => text.push_str("\\n"),
                    _ => text.push(c),
                }
            }
            text.push('"');
            text
        }
        Constant::Long(value) => value.to_string(),
        Constant::Double(_) => {
            // The canonical double rendering, with `.0` when it would otherwise read back as an
            // integer.
            let mut text = constant.to_string();
            if !text.contains(['.', 'E']) {
                text.push_str(".0");
            }
            text
        }
        Constant::Bool(value) => value.to_string(),
    }
}

/// An ASCII letter followed by ASCII letters, ASCII digits, or `_`.
fn is_identifier(text: &str) -> bool {
    let mut chars = text.chars();
    chars.next().is_some_and(|c| c.is_ascii_alphabetic())
        && chars.all(|c| c.is_ascii_alphanumeric() || c == '_')
}

#[cfg(test)]
mod tests {
    use super::format_text;

    fn formats(text: &str, expected: &str) {
        assert_eq!(format_text(text).as_deref(), Some(expected), "{text:?}");
        assert_eq!(format_text(expected).as_deref(), Some(expected), "unstable");
    }

    #[test]
    fn spells_constants_as_the_writer_does() {
        formats(
            "at( \"oak\", 4.50, 007, 1e3, \"Old Tom\", \"true\", -0.0 ,true).",
            "at(oak, 4.5, 7, 1000.0, \"Old Tom\", \"true\", 0.0, true).\n",
        );
    }

    #[test]
    fn lays_out_an_operator_with_its_cost_on_the_head_line() {
        formats(
            "operator  Chop(?t,?u) drops a needs b(?t) , c cost 4.50 adds d.",
            "operator Chop(?t, ?u) cost 4.5\n    needs b(?t), c\n    adds d\n    drops a.\n",
        );
        formats("operator Wait cost 1.0 .", "operator Wait.\n");
        formats("operator Wait cost 0.", "operator Wait cost 0.\n");
    }

    #[test]
    fn spaces_comparisons_and_sums_and_keeps_their_order() {
        formats(
            "operator Shoot(?a) needs ?a>=1,ammo(?a) drops ammo(?a) adds ammo(?a -1).",
            "operator Shoot(?a)\n    needs ?a >= 1, ammo(?a)\n    adds ammo(?a - 1)\n    drops ammo(?a).\n",
        );
        formats(
            "?- ?h+007<2.50 , health(?h),-1<?h.",
            "?- ?h + 7 < 2.5, health(?h), -1 < ?h.\n",
        );
        formats(
            "operator A(?x) needs n(?x) adds n(?x--1+1e3).",
            "operator A(?x)\n    needs n(?x)\n    adds n(?x - -1 + 1000.0).\n",
        );
    }

    #[test]
    fn keeps_a_commented_default_cost() {
        formats(
            "operator Wait cost 1 // why\n.",
            "operator Wait cost 1 // why\n    .\n",
        );
    }

    #[test]
    fn empty_goals_and_empty_text() {
        formats("?-.\nwarm?- .", "?- .\nwarm ?- .\n");
        formats("", "");
        formats("\n\n  \r\n", "");
    }

    #[test]
    fn comments_force_line_breaks_inside_a_list() {
        formats("at(a, // first\n b).", "at(a, // first\n        b).\n");
        formats(
            "at(a,\n // own line\n b).",
            "at(a,\n        // own line\n        b).\n",
        );
    }

    #[test]
    fn lays_out_a_limit_on_one_line() {
        formats(
            "limit 007\n per ?a ,?b\n in( ?a,?b, \"oak\" ) , holding(?a,?b).",
            "limit 7 per ?a, ?b in(?a, ?b, oak), holding(?a, ?b).\n",
        );
        formats("limit 1  at(?x) .", "limit 1 at(?x).\n");
    }

    #[test]
    fn a_limits_comments_keep_their_place() {
        formats(
            "// one place each\nlimit 1 // tight\n per ?a\n // both ways\n in(?a, ?b), holding(?a).",
            "// one place each\nlimit 1 // tight\n        per ?a\n        // both ways\n        in(?a, ?b), holding(?a).\n",
        );
    }

    #[test]
    fn crlf_comments_lose_their_carriage_return() {
        formats(
            "// a\r\nfact. // b\r\n\r\n\r\n// c\r\n",
            "// a\nfact. // b\n\n// c\n",
        );
    }

    #[test]
    fn keeps_a_byte_order_mark() {
        formats("\u{FEFF}  fact.", "\u{FEFF}fact.\n");
    }

    #[test]
    fn clauses_on_one_line_split() {
        formats("a.b. ?-a,b.", "a.\nb.\n?- a, b.\n");
    }

    #[test]
    fn refuses_a_syntax_error() {
        assert_eq!(format_text("a.\nb(.\nc."), None);
    }
}

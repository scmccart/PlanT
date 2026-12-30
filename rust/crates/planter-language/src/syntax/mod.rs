//! The lossless, recovering syntax tree that [`load`](crate::load) is built on.
//!
//! **A Rust-only tooling API, outside the shared language contract (ADR-0012).** The `Planter`
//! language itself — its grammar, lexical rules, error kinds and positions — is
//! `docs/designs/language.md`, which every implementation shares. This module is how the Rust
//! implementation reads that language, exposed for tools such as an editor's language server.
//! No other port provides it and the language design does not describe it; its shape follows this
//! crate's semver like any public API.
//!
//! [`parse`] turns **any** text into a [`SyntaxTree`]. It never fails and never panics:
//!
//! - **Lossless.** Every [`Token`] keeps its source text, its [`Span`] (start and end
//!   [`Position`](crate::Position) and byte range), and the whitespace and comments before it as
//!   leading [`Trivia`]. [`SyntaxTree::text`] rebuilds the input byte for byte.
//! - **Every clause, in source order.** A [`Clause`] is a fact, a limit, an operator (its sections in
//!   source order), a goal, or an unparsed run of tokens. Every node has a span; every term its functor
//!   and arguments; every variable occurrence its span.
//! - **Recovering.** A clause records at most one error, the first syntax error in it — exactly
//!   the error [`load`](crate::load) reports when that clause is the first broken one. The nodes
//!   read before the error stay in the clause, and parsing resumes at the token after the next
//!   period (a period in a quoted string is never a token). A lexical error becomes a
//!   [`TokenKind::Error`] token, so lexing always reaches the end of the text.
//!
//! Only syntax is checked here. The semantic phase (goal naming, schema registration) runs in
//! [`load`](crate::load), on a tree with no errors.
//!
//! # Examples
//!
//! ```
//! use planter_language::syntax::{Clause, parse};
//!
//! let text = "mature(?x).\ntree(oak). // fine\noperator 3.\n";
//! let tree = parse(text);
//! assert_eq!(tree.text(), text);
//! assert_eq!(tree.clauses().len(), 3);
//!
//! let errors: Vec<_> = tree.clauses().iter().map(Clause::error).collect();
//! assert_eq!(errors[0].map(|error| error.kind().name()), Some("nonGroundFact"));
//! assert!(errors[1].is_none());
//! let third = errors[2].unwrap();
//! assert_eq!((third.kind().name(), third.line(), third.column()), ("unexpectedToken", 3, 10));
//!
//! // `load` reports the tree's first error.
//! let load_errors = planter_language::load(text).unwrap_err();
//! assert_eq!(Some(&load_errors.errors()[0]), tree.first_error());
//! ```

pub(crate) mod lexer;
pub(crate) mod lower;
mod parser;
mod tree;

pub use lexer::{Keyword, Span, Token, TokenKind, Trivia, TriviaKind};
pub use tree::{
    Argument, ArgumentList, Clause, Comparison, CostValue, FactClause, GoalClause, LimitClause,
    Name, Operand, OperatorClause, Parameter, ParameterList, Section, SectionBody, SyntaxTree,
    Term, UnparsedClause,
};

/// Parses `text` into its [`SyntaxTree`]: a pure computation with no IO that never fails and
/// never panics. See the [module documentation](self).
#[must_use]
pub fn parse(text: &str) -> SyntaxTree {
    parser::parse(text)
}

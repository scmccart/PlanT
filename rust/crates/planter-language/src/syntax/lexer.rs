//! The lexer: code points in, one token at a time out, on demand.
//!
//! Every rule here is pinned by `docs/designs/language.md`, "Lexical Rules". The lexer iterates
//! Unicode code points (Rust `char`s), never bytes or UTF-16 units, so columns agree across
//! implementations. It runs only when the parser asks for the next token, so a lexical error
//! later in the text can never preempt a syntax error earlier in it.
//!
//! The lexer is lossless. Each token keeps its source text, its [`Span`], and the whitespace and
//! comments before it as its leading [`Trivia`]. A lexical error does not stop it: the bad text
//! becomes an [`TokenKind::Error`] token covering at least one code point, and lexing resumes
//! after it, so every call makes progress and the text is always lexed to its end.

use std::ops::Range;

use planter_planner::{Relation, Sign};
use planter_unification::{FiniteDouble, Symbol};

use crate::error::{LoadError, LoadErrorKind, Position};

/// The reserved words, matched exactly and case-sensitively.
pub const RESERVED_WORDS: [&str; 9] = [
    "operator", "cost", "needs", "adds", "drops", "limit", "per", "true", "false",
];

/// One reserved word.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum Keyword {
    /// `operator`, which starts an operator clause.
    Operator,
    /// `cost`, an operator's cost section.
    Cost,
    /// `needs`, an operator's preconditions.
    Needs,
    /// `adds`, an operator's add effects.
    Adds,
    /// `drops`, an operator's delete effects.
    Drops,
    /// `limit`, which starts a limit clause.
    Limit,
    /// `per`, before a limit's key variables.
    Per,
    /// `true`, the boolean constant.
    True,
    /// `false`, the boolean constant.
    False,
}

impl Keyword {
    fn from_word(word: &str) -> Option<Self> {
        match word {
            "operator" => Some(Self::Operator),
            "cost" => Some(Self::Cost),
            "needs" => Some(Self::Needs),
            "adds" => Some(Self::Adds),
            "drops" => Some(Self::Drops),
            "limit" => Some(Self::Limit),
            "per" => Some(Self::Per),
            "true" => Some(Self::True),
            "false" => Some(Self::False),
            _ => None,
        }
    }

    /// The word as it is written.
    #[must_use]
    pub const fn word(self) -> &'static str {
        match self {
            Self::Operator => "operator",
            Self::Cost => "cost",
            Self::Needs => "needs",
            Self::Adds => "adds",
            Self::Drops => "drops",
            Self::Limit => "limit",
            Self::Per => "per",
            Self::True => "true",
            Self::False => "false",
        }
    }
}

/// Where a piece of text sits: its start and end [`Position`] and its byte range in the text.
///
/// The end is exclusive: it is the position of the code point just after the piece, so an empty
/// piece (the end-of-text token) starts and ends at the same place. Columns count code points, as
/// in every [`Position`]; the byte range indexes the `&str` that was parsed.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub struct Span {
    start: Position,
    end: Position,
    start_byte: usize,
    end_byte: usize,
}

impl Span {
    pub(crate) const fn new(start: Position, end: Position, bytes: Range<usize>) -> Self {
        Self {
            start,
            end,
            start_byte: bytes.start,
            end_byte: bytes.end,
        }
    }

    /// The span from the start of `self` to the end of `last`.
    pub(crate) const fn to(self, last: Self) -> Self {
        Self {
            start: self.start,
            end: last.end,
            start_byte: self.start_byte,
            end_byte: last.end_byte,
        }
    }

    /// The position of the first code point.
    #[must_use]
    pub const fn start(self) -> Position {
        self.start
    }

    /// The position just after the last code point (exclusive).
    #[must_use]
    pub const fn end(self) -> Position {
        self.end
    }

    /// The byte range in the parsed text.
    #[must_use]
    pub const fn bytes(self) -> Range<usize> {
        self.start_byte..self.end_byte
    }
}

/// What a token is, with the value it carries. Values are decoded: a string holds its value with
/// the escapes replaced, a number its parsed value. The token's [`Token::text`] keeps the source
/// spelling.
#[derive(Clone, Debug)]
pub enum TokenKind {
    /// An identifier that is not a reserved word.
    Identifier(String),
    /// A reserved word.
    Keyword(Keyword),
    /// `?name`, holding the name without the `?`.
    Variable(String),
    /// A number with neither a fraction nor an exponent.
    Integer(i64),
    /// Any other number: finite by construction.
    Double(FiniteDouble),
    /// A quoted string's value, non-blank by construction.
    Str(Symbol),
    /// `?-`.
    Query,
    /// `(`.
    LeftParen,
    /// `)`.
    RightParen,
    /// `,`.
    Comma,
    /// `.`.
    Period,
    /// `+` or `-` directly after an operand. Anywhere else, `-` can only begin a number.
    Sign(Sign),
    /// `<`, `<=`, `>` or `>=`.
    Relation(Relation),
    /// Text that is not a token: the lexical error it is, positioned as the loader reports it.
    /// It covers at least one code point.
    Error(LoadError),
    /// The end of the text: always the last token, with empty text. Its leading trivia is the
    /// text's trailing trivia.
    End,
}

impl TokenKind {
    /// How the token reads in an error message.
    pub(crate) fn describe(&self) -> String {
        match self {
            Self::Identifier(name) => format!("identifier '{name}'"),
            Self::Keyword(keyword) => format!("reserved word '{}'", keyword.word()),
            Self::Variable(name) => format!("variable '?{name}'"),
            Self::Integer(value) => format!("number '{value}'"),
            Self::Double(value) => format!("number '{}'", value.get()),
            Self::Str(value) => format!("string {:?}", &**value),
            Self::Query => "'?-'".to_string(),
            Self::LeftParen => "'('".to_string(),
            Self::RightParen => "')'".to_string(),
            Self::Comma => "','".to_string(),
            Self::Period => "'.'".to_string(),
            Self::Sign(sign) => format!("'{sign}'"),
            Self::Relation(relation) => format!("'{relation}'"),
            Self::Error(_) => "text that is not a token".to_string(),
            Self::End => "the end of the text".to_string(),
        }
    }
}

// `FiniteDouble` has no `PartialEq` of its own; a double token compares by bit pattern, which is
// sound because `FiniteDouble` is finite and has already normalized `-0.0`.
impl PartialEq for TokenKind {
    fn eq(&self, other: &Self) -> bool {
        match (self, other) {
            (Self::Identifier(a), Self::Identifier(b)) | (Self::Variable(a), Self::Variable(b)) => {
                a == b
            }
            (Self::Keyword(a), Self::Keyword(b)) => a == b,
            (Self::Integer(a), Self::Integer(b)) => a == b,
            (Self::Double(a), Self::Double(b)) => a.get().to_bits() == b.get().to_bits(),
            (Self::Str(a), Self::Str(b)) => a == b,
            (Self::Sign(a), Self::Sign(b)) => a == b,
            (Self::Relation(a), Self::Relation(b)) => a == b,
            (Self::Error(a), Self::Error(b)) => a == b,
            // Every variant carrying data is matched above, so what is left compares by variant.
            _ => std::mem::discriminant(self) == std::mem::discriminant(other),
        }
    }
}

/// What a piece of trivia is.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum TriviaKind {
    /// A run of spaces, tabs, carriage returns, and line feeds.
    Whitespace,
    /// A `//` comment, up to but not including the line feed that ends it.
    Comment,
    /// The single U+FEFF at the very start of the text, which occupies no column.
    ByteOrderMark,
}

/// Text between tokens that the grammar ignores: whitespace, a comment, or a leading byte order
/// mark.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct Trivia {
    kind: TriviaKind,
    text: String,
    span: Span,
}

impl Trivia {
    /// What the trivia is.
    #[must_use]
    pub fn kind(&self) -> TriviaKind {
        self.kind
    }

    /// Its source text.
    #[must_use]
    pub fn text(&self) -> &str {
        &self.text
    }

    /// Where it is.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }
}

/// One token: its kind, its source text, its span, and the trivia before it.
#[derive(Clone, Debug, PartialEq)]
pub struct Token {
    kind: TokenKind,
    text: String,
    span: Span,
    leading_trivia: Vec<Trivia>,
}

impl Token {
    /// What the token is.
    #[must_use]
    pub fn kind(&self) -> &TokenKind {
        &self.kind
    }

    /// Its source text, exactly as written (empty for [`TokenKind::End`]).
    #[must_use]
    pub fn text(&self) -> &str {
        &self.text
    }

    /// Where it is.
    #[must_use]
    pub fn span(&self) -> Span {
        self.span
    }

    /// The whitespace and comments between the previous token and this one, in order.
    #[must_use]
    pub fn leading_trivia(&self) -> &[Trivia] {
        &self.leading_trivia
    }
}

/// Where the lexer is: an index into the code points, the byte offset, and the position.
#[derive(Clone, Copy)]
struct Mark {
    index: usize,
    byte: usize,
    position: Position,
}

/// The on-demand lexer over one text.
pub(crate) struct Lexer<'a> {
    text: &'a str,
    chars: Vec<char>,
    index: usize,
    byte: usize,
    line: usize,
    column: usize,
    after_operand: bool,
}

impl<'a> Lexer<'a> {
    /// Starts lexing `text`. A single leading U+FEFF becomes trivia that occupies no column.
    pub(crate) fn new(text: &'a str) -> Self {
        Self {
            text,
            chars: text.chars().collect(),
            index: 0,
            byte: 0,
            line: 1,
            column: 1,
            after_operand: false,
        }
    }

    /// Says that the token just read is an operand: a variable or a number that stands as an
    /// argument or in a comparison. A `+` or `-` that begins the next token is then a sign. Only
    /// the parser knows this, because a parameter or a cost is written the same way.
    pub(crate) fn read_operand(&mut self) {
        self.after_operand = true;
    }

    fn peek(&self, offset: usize) -> Option<char> {
        self.chars.get(self.index + offset).copied()
    }

    fn position(&self) -> Position {
        Position::new(self.line, self.column)
    }

    fn mark(&self) -> Mark {
        Mark {
            index: self.index,
            byte: self.byte,
            position: self.position(),
        }
    }

    fn span_from(&self, mark: Mark) -> Span {
        Span::new(mark.position, self.position(), mark.byte..self.byte)
    }

    fn text_from(&self, mark: Mark) -> String {
        self.text
            .get(mark.byte..self.byte)
            .unwrap_or_default()
            .to_string()
    }

    fn bump(&mut self) -> Option<char> {
        let c = self.peek(0)?;
        self.index += 1;
        self.byte += c.len_utf8();
        if c == '\n' {
            self.line += 1;
            self.column = 1;
        } else {
            self.column += 1;
        }
        Some(c)
    }

    /// Lexes the next token. A lexical error becomes a [`TokenKind::Error`] token; at the end of
    /// the text every call returns a [`TokenKind::End`] token.
    pub(crate) fn next_token(&mut self) -> Token {
        let leading_trivia = self.trivia();
        let start = self.mark();
        let after_operand = std::mem::take(&mut self.after_operand);
        let kind = match self.peek(0) {
            None => TokenKind::End,
            Some('+') if after_operand => self.punctuation(TokenKind::Sign(Sign::Plus)),
            Some('-') if after_operand => self.punctuation(TokenKind::Sign(Sign::Minus)),
            Some(c) => match self.kind(c, start.position) {
                Ok(kind) => kind,
                Err(error) => {
                    // Guaranteed progress: an error token covers at least one code point.
                    if self.index == start.index {
                        self.bump();
                    }
                    TokenKind::Error(error)
                }
            },
        };
        Token {
            kind,
            text: self.text_from(start),
            span: self.span_from(start),
            leading_trivia,
        }
    }

    /// The kind of the token starting at `c`, consuming it, or the lexical error it is.
    fn kind(&mut self, c: char, position: Position) -> Result<TokenKind, LoadError> {
        Ok(match c {
            'a'..='z' | 'A'..='Z' => {
                let word = self.word();
                match Keyword::from_word(&word) {
                    Some(keyword) => TokenKind::Keyword(keyword),
                    None => TokenKind::Identifier(word),
                }
            }
            '0'..='9' => self.number(position)?,
            '-' if self.peek(1).is_some_and(|next| next.is_ascii_digit()) => {
                self.number(position)?
            }
            '?' => self.query_or_variable(position)?,
            '"' => self.string(position)?,
            ':' if self.peek(1) == Some('-') => {
                self.bump();
                self.bump();
                return Err(LoadError::new(
                    LoadErrorKind::RulesNotSupported,
                    position,
                    "':-' is reserved for a future rule form; rules are not supported",
                ));
            }
            '(' => self.punctuation(TokenKind::LeftParen),
            ')' => self.punctuation(TokenKind::RightParen),
            ',' => self.punctuation(TokenKind::Comma),
            '.' => self.punctuation(TokenKind::Period),
            '<' | '>' => {
                self.bump();
                let or_equal = self.peek(0) == Some('=');
                if or_equal {
                    self.bump();
                }
                TokenKind::Relation(match (c, or_equal) {
                    ('<', false) => Relation::Less,
                    ('<', true) => Relation::AtMost,
                    (_, false) => Relation::Greater,
                    (_, true) => Relation::AtLeast,
                })
            }
            other => return Err(unexpected_character(other, position)),
        })
    }

    /// The trivia before the next token: the leading byte order mark, whitespace runs, and
    /// comments.
    fn trivia(&mut self) -> Vec<Trivia> {
        let mut trivia = Vec::new();
        if self.index == 0 && self.peek(0) == Some('\u{FEFF}') {
            let start = self.mark();
            // Skipped without a column: the byte offset moves, the position does not.
            self.index += 1;
            self.byte += '\u{FEFF}'.len_utf8();
            trivia.push(self.trivia_from(TriviaKind::ByteOrderMark, start));
        }
        while let Some(c) = self.peek(0) {
            let start = self.mark();
            match c {
                ' ' | '\t' | '\r' | '\n' => {
                    while self
                        .peek(0)
                        .is_some_and(|c| matches!(c, ' ' | '\t' | '\r' | '\n'))
                    {
                        self.bump();
                    }
                    trivia.push(self.trivia_from(TriviaKind::Whitespace, start));
                }
                '/' if self.peek(1) == Some('/') => {
                    while self.peek(0).is_some_and(|c| c != '\n') {
                        self.bump();
                    }
                    trivia.push(self.trivia_from(TriviaKind::Comment, start));
                }
                _ => break,
            }
        }
        trivia
    }

    fn trivia_from(&self, kind: TriviaKind, start: Mark) -> Trivia {
        Trivia {
            kind,
            text: self.text_from(start),
            span: self.span_from(start),
        }
    }

    fn punctuation(&mut self, kind: TokenKind) -> TokenKind {
        self.bump();
        kind
    }

    /// The longest run of ASCII letters, ASCII digits, and `_` from here.
    fn word(&mut self) -> String {
        let mut word = String::new();
        while let Some(c) = self
            .peek(0)
            .filter(|c| c.is_ascii_alphanumeric() || *c == '_')
        {
            word.push(c);
            self.bump();
        }
        word
    }

    fn query_or_variable(&mut self, position: Position) -> Result<TokenKind, LoadError> {
        match self.peek(1) {
            Some('-') => {
                self.bump();
                self.bump();
                Ok(TokenKind::Query)
            }
            Some(c) if c.is_ascii_alphabetic() => {
                self.bump();
                let name = self.word();
                if Keyword::from_word(&name).is_some() {
                    return Err(LoadError::new(
                        LoadErrorKind::ReservedWord,
                        position,
                        format!("'{name}' is a reserved word and cannot name a variable"),
                    ));
                }
                Ok(TokenKind::Variable(name))
            }
            _ => Err(unexpected_character('?', position)),
        }
    }

    fn digits(&mut self, text: &mut String) {
        while let Some(c) = self.peek(0).filter(char::is_ascii_digit) {
            text.push(c);
            self.bump();
        }
    }

    /// A number, from its first code point (a digit, or a `-` the caller saw a digit after).
    fn number(&mut self, position: Position) -> Result<TokenKind, LoadError> {
        let mut text = String::new();
        if self.peek(0) == Some('-') {
            text.push('-');
            self.bump();
        }
        self.digits(&mut text);

        let mut is_double = false;
        // A fraction only when a digit follows the `.`; otherwise the `.` ends the clause.
        if self.peek(0) == Some('.') && self.peek(1).is_some_and(|c| c.is_ascii_digit()) {
            is_double = true;
            text.push('.');
            self.bump();
            self.digits(&mut text);
        }
        // An exponent only when complete: `E`/`e`, an optional sign, at least one digit.
        if matches!(self.peek(0), Some('E' | 'e')) {
            let sign = usize::from(matches!(self.peek(1), Some('+' | '-')));
            if self.peek(1 + sign).is_some_and(|c| c.is_ascii_digit()) {
                is_double = true;
                for _ in 0..=sign {
                    if let Some(c) = self.bump() {
                        text.push(c);
                    }
                }
                self.digits(&mut text);
            }
        }
        // No run-on into a name, checked before the value.
        if self
            .peek(0)
            .is_some_and(|c| c.is_ascii_alphabetic() || c == '_')
        {
            // The name it runs into belongs to the error token, so lexing resumes after it.
            self.word();
            return Err(LoadError::new(
                LoadErrorKind::MalformedNumber,
                position,
                format!("the number '{text}' runs directly into a name"),
            ));
        }

        if is_double {
            // Rust's `f64` parsing is correctly rounded (nearest, ties to even); an overflow
            // parses as an infinity and an underflow as zero.
            let value: f64 = text.parse().unwrap_or(f64::INFINITY);
            FiniteDouble::new(value)
                .map(TokenKind::Double)
                .map_err(|_| {
                    LoadError::new(
                        LoadErrorKind::NumberOutOfRange,
                        position,
                        format!("the number '{text}' is too large for a double"),
                    )
                })
        } else {
            text.parse::<i64>().map(TokenKind::Integer).map_err(|_| {
                LoadError::new(
                    LoadErrorKind::IntegerOutOfRange,
                    position,
                    format!("the integer '{text}' does not fit in 64 signed bits"),
                )
            })
        }
    }

    /// A quoted string: its extent, then its escapes, then its value. The extent ends at the
    /// closing quote; a line feed (even one right after a backslash) or the end of the text before
    /// it is an unterminated string, decided before any escape is read. The line feed that ends an
    /// unterminated string is left for the trivia after it.
    fn string(&mut self, open: Position) -> Result<TokenKind, LoadError> {
        self.bump();
        let mut value = String::new();
        let mut invalid_escape: Option<(Position, char)> = None;
        let unterminated = || {
            LoadError::new(
                LoadErrorKind::UnterminatedString,
                open,
                "this string has no closing quote on its line",
            )
        };
        loop {
            let position = self.position();
            match self.peek(0) {
                None | Some('\n') => return Err(unterminated()),
                Some('"') => {
                    self.bump();
                    break;
                }
                // A backslash takes the code point after it.
                Some('\\') => {
                    self.bump();
                    match self.peek(0) {
                        None | Some('\n') => return Err(unterminated()),
                        Some(escaped @ ('"' | '\\')) => {
                            self.bump();
                            value.push(escaped);
                        }
                        Some('n') => {
                            self.bump();
                            value.push('\n');
                        }
                        Some(other) => {
                            self.bump();
                            invalid_escape.get_or_insert((position, other));
                        }
                    }
                }
                Some(c) => {
                    self.bump();
                    value.push(c);
                }
            }
        }
        if let Some((position, escaped)) = invalid_escape {
            return Err(LoadError::new(
                LoadErrorKind::InvalidEscape,
                position,
                format!("'\\{escaped}' is not an escape; only '\\\"', '\\\\', and '\\n' are"),
            ));
        }
        let blank = || {
            LoadError::new(
                LoadErrorKind::BlankString,
                open,
                "a string must not be empty or whitespace only",
            )
        };
        if is_blank(&value) {
            return Err(blank());
        }
        // `Symbol::new` rejects exactly the blank list (Unicode `White_Space`), so a string the
        // check above passed always builds. Were a toolchain's table ever to differ, the string
        // would still fail as a value, never a panic.
        Symbol::new(&value).map(TokenKind::Str).map_err(|_| blank())
    }
}

/// The code points a blank string consists of: the 25 with the Unicode `White_Space` property, as
/// `docs/designs/language.md`, "Strings", lists them. The list is fixed here, not read from the
/// toolchain's Unicode table, so the rule is the same in every implementation and every version.
pub(crate) const BLANK_CODE_POINTS: [char; 25] = [
    '\u{0009}', '\u{000A}', '\u{000B}', '\u{000C}', '\u{000D}', '\u{0020}', '\u{0085}', '\u{00A0}',
    '\u{1680}', '\u{2000}', '\u{2001}', '\u{2002}', '\u{2003}', '\u{2004}', '\u{2005}', '\u{2006}',
    '\u{2007}', '\u{2008}', '\u{2009}', '\u{200A}', '\u{2028}', '\u{2029}', '\u{202F}', '\u{205F}',
    '\u{3000}',
];

/// Whether `text` is blank: empty, or only code points on [`BLANK_CODE_POINTS`]. A quoted string
/// that is blank fails to load (`blankString`).
pub(crate) fn is_blank(text: &str) -> bool {
    text.chars().all(|c| BLANK_CODE_POINTS.contains(&c))
}

fn unexpected_character(c: char, position: Position) -> LoadError {
    LoadError::new(
        LoadErrorKind::UnexpectedCharacter,
        position,
        format!("unexpected character {c:?} (U+{:04X})", u32::from(c)),
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    /// A token kind or error kind with its line and column.
    type Located<T> = (T, usize, usize);

    /// Every token of `text` up to and including `End`, or the first lexical error.
    fn lex(text: &str) -> Result<Vec<Located<TokenKind>>, Located<LoadErrorKind>> {
        let mut lexer = Lexer::new(text);
        let mut tokens = Vec::new();
        loop {
            let token = lexer.next_token();
            let position = token.span().start();
            match token.kind {
                TokenKind::Error(error) => {
                    return Err((error.kind(), error.line(), error.column()));
                }
                kind => {
                    let done = kind == TokenKind::End;
                    tokens.push((kind, position.line(), position.column()));
                    if done {
                        return Ok(tokens);
                    }
                }
            }
        }
    }

    fn kinds(text: &str) -> Vec<TokenKind> {
        lex(text)
            .unwrap_or_else(|error| panic!("{text:?} failed to lex: {error:?}"))
            .into_iter()
            .map(|(kind, _, _)| kind)
            .collect()
    }

    fn error(text: &str) -> (LoadErrorKind, usize, usize) {
        match lex(text) {
            Ok(tokens) => panic!("{text:?} lexed without error: {tokens:?}"),
            Err(error) => error,
        }
    }

    fn ident(name: &str) -> TokenKind {
        TokenKind::Identifier(name.to_string())
    }

    fn var(name: &str) -> TokenKind {
        TokenKind::Variable(name.to_string())
    }

    fn double(value: f64) -> TokenKind {
        TokenKind::Double(FiniteDouble::new(value).unwrap())
    }

    fn string(value: &str) -> TokenKind {
        TokenKind::Str(Symbol::new(value).unwrap())
    }

    use LoadErrorKind as K;
    use TokenKind as T;

    // --- The period-versus-decimal rule -------------------------------------------------------

    #[test]
    fn a_period_after_an_integer_cost_ends_the_clause() {
        assert_eq!(
            kinds("cost 4."),
            [T::Keyword(Keyword::Cost), T::Integer(4), T::Period, T::End]
        );
    }

    #[test]
    fn a_period_after_a_decimal_cost_ends_the_clause() {
        assert_eq!(
            kinds("cost 4.5."),
            [T::Keyword(Keyword::Cost), double(4.5), T::Period, T::End]
        );
    }

    #[test]
    fn two_clauses_need_no_whitespace_after_a_period() {
        assert_eq!(
            kinds("f(1).g(2)."),
            [
                ident("f"),
                T::LeftParen,
                T::Integer(1),
                T::RightParen,
                T::Period,
                ident("g"),
                T::LeftParen,
                T::Integer(2),
                T::RightParen,
                T::Period,
                T::End
            ]
        );
    }

    #[test]
    fn a_period_not_followed_by_a_digit_ends_the_number_even_before_an_exponent() {
        // `1.e5`: the number is 1, the period ends the clause, and `e5` is an identifier.
        assert_eq!(
            kinds("1.e5"),
            [T::Integer(1), T::Period, ident("e5"), T::End]
        );
    }

    #[test]
    fn a_period_never_starts_a_number() {
        assert_eq!(kinds(".5"), [T::Period, T::Integer(5), T::End]);
    }

    #[test]
    fn only_one_fraction_is_taken() {
        assert_eq!(
            kinds("4.5.6"),
            [double(4.5), T::Period, T::Integer(6), T::End]
        );
    }

    // --- Exponents -------------------------------------------------------------------------------

    #[test]
    fn a_complete_exponent_in_either_case_and_with_either_sign_makes_a_double() {
        assert_eq!(kinds("1E5"), [double(1e5), T::End]);
        assert_eq!(kinds("1e5"), [double(1e5), T::End]);
        assert_eq!(kinds("1E+17"), [double(1e17), T::End]);
        assert_eq!(kinds("2.5e-3"), [double(2.5e-3), T::End]);
        assert_eq!(kinds("-1E-5"), [double(-1e-5), T::End]);
    }

    #[test]
    fn an_incomplete_exponent_is_not_taken_and_then_runs_into_a_name() {
        assert_eq!(error("2E"), (K::MalformedNumber, 1, 1));
        assert_eq!(error("2E+"), (K::MalformedNumber, 1, 1));
        assert_eq!(error("2e-x"), (K::MalformedNumber, 1, 1));
    }

    // --- A number may not run into a name --------------------------------------------------------

    #[test]
    fn a_number_running_into_a_letter_or_underscore_is_malformed_at_its_first_code_point() {
        assert_eq!(error("count(logs, 3rd)"), (K::MalformedNumber, 1, 13));
        assert_eq!(error("x -3rd"), (K::MalformedNumber, 1, 3));
        assert_eq!(error("3_"), (K::MalformedNumber, 1, 1));
        assert_eq!(error("4.5x"), (K::MalformedNumber, 1, 1));
        assert_eq!(error("1E5e"), (K::MalformedNumber, 1, 1));
    }

    #[test]
    fn a_number_may_be_followed_directly_by_punctuation() {
        assert_eq!(kinds("3)"), [T::Integer(3), T::RightParen, T::End]);
        assert_eq!(kinds("3,"), [T::Integer(3), T::Comma, T::End]);
    }

    // --- Number typing ---------------------------------------------------------------------------

    #[test]
    fn integers_are_64_bit_with_leading_zeros_and_sign() {
        assert_eq!(kinds("007"), [T::Integer(7), T::End]);
        assert_eq!(kinds("-0"), [T::Integer(0), T::End]);
        assert_eq!(
            kinds("-9223372036854775808 9223372036854775807"),
            [T::Integer(i64::MIN), T::Integer(i64::MAX), T::End]
        );
    }

    #[test]
    fn an_integer_outside_64_signed_bits_is_out_of_range_at_its_first_code_point() {
        assert_eq!(error("9223372036854775808"), (K::IntegerOutOfRange, 1, 1));
        assert_eq!(
            error("x -9223372036854775809"),
            (K::IntegerOutOfRange, 1, 3)
        );
    }

    #[test]
    fn a_double_converting_to_an_infinity_is_out_of_range() {
        assert_eq!(error("1E309"), (K::NumberOutOfRange, 1, 1));
        assert_eq!(error("x -1E309"), (K::NumberOutOfRange, 1, 3));
    }

    #[test]
    fn a_double_underflowing_to_zero_is_not_an_error() {
        assert_eq!(kinds("1E-400"), [double(0.0), T::End]);
        assert_eq!(kinds("-0.0"), [double(0.0), T::End]);
    }

    #[test]
    fn doubles_round_to_nearest() {
        assert_eq!(kinds("0.1"), [double(0.1), T::End]);
        assert_eq!(kinds("1.7976931348623157E+308"), [double(f64::MAX), T::End]);
        assert_eq!(kinds("5E-324"), [double(5e-324), T::End]);
    }

    // --- `-`, `?`, `:`, `/` ----------------------------------------------------------------------

    #[test]
    fn a_minus_must_start_a_number() {
        assert_eq!(error("-x"), (K::UnexpectedCharacter, 1, 1));
        assert_eq!(error("- 1"), (K::UnexpectedCharacter, 1, 1));
        assert_eq!(error("-"), (K::UnexpectedCharacter, 1, 1));
    }

    #[test]
    fn a_question_mark_is_the_query_token_or_a_variable() {
        assert_eq!(kinds("?-"), [T::Query, T::End]);
        assert_eq!(kinds("?-x"), [T::Query, ident("x"), T::End]);
        assert_eq!(kinds("?tree"), [var("tree"), T::End]);
        assert_eq!(kinds("?the_log2"), [var("the_log2"), T::End]);
        assert_eq!(error("? x"), (K::UnexpectedCharacter, 1, 1));
        assert_eq!(error("?_x"), (K::UnexpectedCharacter, 1, 1));
        assert_eq!(error("?1"), (K::UnexpectedCharacter, 1, 1));
        assert_eq!(error("?"), (K::UnexpectedCharacter, 1, 1));
    }

    #[test]
    fn colon_minus_is_rules_not_supported_at_the_colon() {
        assert_eq!(
            error("canChop(?t) :- mature(?t)"),
            (K::RulesNotSupported, 1, 13)
        );
        assert_eq!(error(":x"), (K::UnexpectedCharacter, 1, 1));
        assert_eq!(error(":"), (K::UnexpectedCharacter, 1, 1));
    }

    #[test]
    fn two_slashes_begin_a_comment_and_one_is_unexpected() {
        assert_eq!(kinds("a // b ; :- \"\nc"), [ident("a"), ident("c"), T::End]);
        assert_eq!(
            kinds("a // last comment, no line feed"),
            [ident("a"), T::End]
        );
        assert_eq!(error("a / b"), (K::UnexpectedCharacter, 1, 3));
    }

    // --- Identifiers and reserved words ----------------------------------------------------------

    #[test]
    fn identifiers_are_ascii_and_end_at_the_first_other_code_point() {
        assert_eq!(
            kinds("fire_wood log_1 X9"),
            [ident("fire_wood"), ident("log_1"), ident("X9"), T::End]
        );
        // `café`: the identifier is `caf`, and `é` is then an unexpected character.
        let mut lexer = Lexer::new("café");
        assert_eq!(lexer.next_token().kind, ident("caf"));
        let TokenKind::Error(error) = lexer.next_token().kind else {
            panic!("'é' lexed as a token");
        };
        assert_eq!((error.kind(), error.column()), (K::UnexpectedCharacter, 4));
    }

    #[test]
    fn an_underscore_or_non_ascii_letter_cannot_begin_a_token() {
        assert_eq!(error("_x"), (K::UnexpectedCharacter, 1, 1));
        assert_eq!(error("é"), (K::UnexpectedCharacter, 1, 1));
        assert_eq!(error(";"), (K::UnexpectedCharacter, 1, 1));
    }

    #[test]
    fn reserved_words_match_exactly_and_case_sensitively() {
        assert_eq!(
            kinds("operator cost needs adds drops true false"),
            [
                T::Keyword(Keyword::Operator),
                T::Keyword(Keyword::Cost),
                T::Keyword(Keyword::Needs),
                T::Keyword(Keyword::Adds),
                T::Keyword(Keyword::Drops),
                T::Keyword(Keyword::True),
                T::Keyword(Keyword::False),
                T::End
            ]
        );
        assert_eq!(
            kinds("Cost costs TRUE operators"),
            [
                ident("Cost"),
                ident("costs"),
                ident("TRUE"),
                ident("operators"),
                T::End
            ]
        );
    }

    #[test]
    fn a_variable_named_by_a_reserved_word_is_reserved_word_at_the_question_mark() {
        assert_eq!(error("f(?cost)"), (K::ReservedWord, 1, 3));
        assert_eq!(error("?true"), (K::ReservedWord, 1, 1));
        assert_eq!(kinds("?costs"), [var("costs"), T::End]);
    }

    // --- Whitespace ------------------------------------------------------------------------------

    #[test]
    fn whitespace_is_space_tab_carriage_return_and_line_feed_only() {
        assert_eq!(kinds(" \t\r\n a"), [ident("a"), T::End]);
        assert_eq!(error("a\u{A0}b"), (K::UnexpectedCharacter, 1, 2));
        assert_eq!(error("a\u{C}b"), (K::UnexpectedCharacter, 1, 2));
        assert_eq!(error("a\u{B}b"), (K::UnexpectedCharacter, 1, 2));
        assert_eq!(error("a\u{2003}b"), (K::UnexpectedCharacter, 1, 2));
    }

    // --- Positions -------------------------------------------------------------------------------

    #[test]
    fn a_token_is_positioned_at_its_first_code_point() {
        assert_eq!(
            lex("at( agent ,\n  camp )").unwrap(),
            [
                (ident("at"), 1, 1),
                (T::LeftParen, 1, 3),
                (ident("agent"), 1, 5),
                (T::Comma, 1, 11),
                (ident("camp"), 2, 3),
                (T::RightParen, 2, 8),
                (T::End, 2, 9),
            ]
        );
    }

    #[test]
    fn columns_count_code_points_so_a_non_bmp_character_is_one_column() {
        // U+1F332 is one code point, two UTF-16 units, and four UTF-8 bytes.
        assert_eq!(
            error("label(tree, \"🌲\"; x)"),
            (K::UnexpectedCharacter, 1, 16)
        );
        assert_eq!(error("\"é\" ;"), (K::UnexpectedCharacter, 1, 5));
    }

    #[test]
    fn a_carriage_return_is_one_column_and_never_a_line_break() {
        assert_eq!(error("a\r\nb\r\nc\r;"), (K::UnexpectedCharacter, 3, 3));
        assert_eq!(error("a\r;"), (K::UnexpectedCharacter, 1, 3));
    }

    #[test]
    fn a_tab_is_one_column() {
        assert_eq!(error("\t\t;"), (K::UnexpectedCharacter, 1, 3));
    }

    #[test]
    fn a_single_leading_bom_is_skipped_and_occupies_no_column() {
        assert_eq!(
            lex("\u{FEFF}a").unwrap(),
            [(ident("a"), 1, 1), (T::End, 1, 2)]
        );
        assert_eq!(
            error("\u{FEFF}at(agent; camp)"),
            (K::UnexpectedCharacter, 1, 9)
        );
        assert_eq!(lex("\u{FEFF}").unwrap(), [(T::End, 1, 1)]);
    }

    #[test]
    fn a_bom_anywhere_else_is_an_unexpected_character() {
        assert_eq!(error("\u{FEFF}\u{FEFF}a"), (K::UnexpectedCharacter, 1, 1));
        assert_eq!(error("a \u{FEFF}"), (K::UnexpectedCharacter, 1, 3));
        // Inside a string or a comment it is an ordinary code point.
        assert_eq!(kinds("\"\u{FEFF}x\""), [string("\u{FEFF}x"), T::End]);
        assert_eq!(kinds("// \u{FEFF}\na"), [ident("a"), T::End]);
    }

    #[test]
    fn the_end_of_the_text_is_where_the_next_code_point_would_be() {
        assert_eq!(lex("").unwrap(), [(T::End, 1, 1)]);
        assert_eq!(lex("a\n").unwrap(), [(ident("a"), 1, 1), (T::End, 2, 1)]);
        assert_eq!(lex("ab").unwrap(), [(ident("ab"), 1, 1), (T::End, 1, 3)]);
        assert_eq!(lex("a\r\n").unwrap(), [(ident("a"), 1, 1), (T::End, 2, 1)]);
    }

    // --- Strings ---------------------------------------------------------------------------------

    #[test]
    fn a_string_takes_its_text_as_it_stands_except_two_escapes() {
        assert_eq!(kinds("\"Old Tom\""), [string("Old Tom"), T::End]);
        assert_eq!(
            kinds(r#""say \"hi\" \\ bye""#),
            [string(r#"say "hi" \ bye"#), T::End]
        );
        assert_eq!(kinds(r#""C:\\plant\\""#), [string(r"C:\plant\"), T::End]);
        assert_eq!(
            kinds("\"// not a comment, ?x :- f(g).\""),
            [string("// not a comment, ?x :- f(g)."), T::End]
        );
        assert_eq!(kinds("\"0042\""), [string("0042"), T::End]);
    }

    #[test]
    fn a_string_keeps_raw_tabs_and_carriage_returns() {
        assert_eq!(
            kinds("\"a\tb\rc\" x"),
            [string("a\tb\rc"), ident("x"), T::End]
        );
    }

    #[test]
    fn the_line_feed_escape_reads_as_a_line_feed() {
        assert_eq!(
            kinds(r#""Keep out.\nNo chopping.""#),
            [string("Keep out.\nNo chopping."), T::End]
        );
        assert_eq!(kinds(r#""a\n\nb""#), [string("a\n\nb"), T::End]);
    }

    #[test]
    fn a_line_feed_inside_a_string_is_unterminated_at_the_opening_quote() {
        // The string closes on a later line, but the first line feed already ended its extent.
        assert_eq!(
            error("x \"Keep out.\nNo chopping.\" y"),
            (K::UnterminatedString, 1, 3)
        );
        // A carriage return is not a line break, so the line feed after it is what ends the scan.
        assert_eq!(error("\"Keep out.\r\nNo.\""), (K::UnterminatedString, 1, 1));
        // Even a line feed right after a backslash ends the extent.
        assert_eq!(error("\"abc\\\ndef\""), (K::UnterminatedString, 1, 1));
    }

    #[test]
    fn an_unknown_escape_is_invalid_at_the_backslash() {
        assert_eq!(
            error(r#"note(sign, "Keep out\tNo chopping")"#),
            (K::InvalidEscape, 1, 21)
        );
        assert_eq!(error(r#""\t""#), (K::InvalidEscape, 1, 2));
        assert_eq!(error(r#""\r""#), (K::InvalidEscape, 1, 2));
        // The first invalid escape is reported.
        assert_eq!(error(r#""ok \\ \a \b""#), (K::InvalidEscape, 1, 8));
    }

    #[test]
    fn an_unterminated_string_is_positioned_at_its_opening_quote() {
        assert_eq!(error("x \"Old Tom)."), (K::UnterminatedString, 1, 3));
        // An escaped quote never closes the string.
        assert_eq!(error(r#""abc\""#), (K::UnterminatedString, 1, 1));
        // A backslash at the very end has no code point to pair with.
        assert_eq!(error("\"abc\\"), (K::UnterminatedString, 1, 1));
        // The extent is checked before the escapes.
        assert_eq!(error(r#""bad \t escape"#), (K::UnterminatedString, 1, 1));
        assert_eq!(error("\"bad \\t escape\n\""), (K::UnterminatedString, 1, 1));
    }

    #[test]
    fn a_blank_string_is_positioned_at_its_opening_quote() {
        assert_eq!(error("x \"\""), (K::BlankString, 1, 3));
        assert_eq!(error("\" \t \""), (K::BlankString, 1, 1));
        assert_eq!(error("\"\r\""), (K::BlankString, 1, 1));
        // The blank check runs after the escapes are read.
        assert_eq!(error(r#""\n""#), (K::BlankString, 1, 1));
        assert_eq!(error(r#"" \n ""#), (K::BlankString, 1, 1));
        // Escapes are checked before blankness.
        assert_eq!(error(r#"" \t ""#), (K::InvalidEscape, 1, 3));
    }

    #[test]
    fn every_code_point_on_the_blank_list_makes_a_blank_string() {
        // A raw line feed ends the string's extent instead; its escape is checked below.
        for c in BLANK_CODE_POINTS.into_iter().filter(|&c| c != '\n') {
            assert_eq!(
                error(&format!("\"{c}\"")),
                (K::BlankString, 1, 1),
                "U+{:04X}",
                u32::from(c)
            );
        }
        // A string mixing several of them is blank too.
        assert_eq!(error("\"\u{A0} \u{3000}\t\""), (K::BlankString, 1, 1));
        // The line feed is on the list too, but only through its escape.
        assert_eq!(error(r#""\n""#), (K::BlankString, 1, 1));
    }

    #[test]
    fn code_points_off_the_blank_list_are_not_blank() {
        // Zero width space, the Mongolian vowel separator (White_Space before Unicode 6.3), and
        // the byte order mark look blank but are not on the list.
        for c in ['\u{200B}', '\u{180E}', '\u{FEFF}'] {
            assert_eq!(
                kinds(&format!("\"{c}\"")),
                [string(&c.to_string()), T::End],
                "U+{:04X}",
                u32::from(c)
            );
        }
    }

    #[test]
    fn the_blank_list_is_exactly_rusts_white_space() {
        // The list is fixed in the design; this shows that `Symbol::new`, which tests Unicode
        // White_Space through `str::trim`, agrees with it on this toolchain, so the lexer's own
        // check is the only one that ever rejects a string.
        for c in (0..=0x0010_FFFF).filter_map(char::from_u32) {
            assert_eq!(
                BLANK_CODE_POINTS.contains(&c),
                c.is_whitespace(),
                "U+{:04X}",
                u32::from(c)
            );
        }
    }

    #[test]
    fn non_ascii_text_in_a_string_is_taken_as_it_stands() {
        assert_eq!(kinds("\"café 🌲\""), [string("café 🌲"), T::End]);
    }
}

/// The lossless token shape: spans, trivia, and resuming after every lexical error.
#[cfg(test)]
mod lossless_tests {
    use super::*;

    use LoadErrorKind as K;

    /// Every token of `text` through the first `End`. Each call must make progress, so a text of
    /// `n` code points yields at most `n + 1` tokens; more is a lexer that stopped advancing.
    fn tokens(text: &str) -> Vec<Token> {
        let bound = text.chars().count() + 1;
        let mut lexer = Lexer::new(text);
        let mut tokens = Vec::new();
        loop {
            let token = lexer.next_token();
            let done = token.kind == TokenKind::End;
            tokens.push(token);
            assert!(
                tokens.len() <= bound,
                "{text:?}: more tokens than code points"
            );
            if done {
                return tokens;
            }
        }
    }

    /// `(start line, start column, end line, end column, byte range)`.
    fn at(span: Span) -> (usize, usize, usize, usize, Range<usize>) {
        (
            span.start().line(),
            span.start().column(),
            span.end().line(),
            span.end().column(),
            span.bytes(),
        )
    }

    /// The tokens' trivia and text tile `text`: each piece's byte range starts where the last
    /// ended, its slice is its text, and together they rebuild the input.
    fn assert_lossless(text: &str, tokens: &[Token]) {
        let mut byte = 0;
        let mut rebuilt = String::new();
        let mut piece = |piece: &str, span: Span| {
            assert_eq!(
                span.bytes().start,
                byte,
                "{text:?}: a gap or overlap at {piece:?}"
            );
            assert_eq!(
                text.get(span.bytes()),
                Some(piece),
                "{text:?}: slice mismatch"
            );
            byte = span.bytes().end;
            rebuilt.push_str(piece);
        };
        for token in tokens {
            for trivia in token.leading_trivia() {
                assert!(!trivia.text().is_empty(), "{text:?}: empty trivia");
                piece(trivia.text(), trivia.span());
            }
            piece(token.text(), token.span());
        }
        assert_eq!(byte, text.len(), "{text:?}: the tokens stop short");
        assert_eq!(rebuilt, text);
    }

    fn trivia(token: &Token) -> Vec<(TriviaKind, &str)> {
        token
            .leading_trivia()
            .iter()
            .map(|trivia| (trivia.kind(), trivia.text()))
            .collect()
    }

    fn error_of(token: &Token) -> (LoadErrorKind, usize, usize) {
        match token.kind() {
            TokenKind::Error(error) => (error.kind(), error.line(), error.column()),
            other => panic!("{:?} is not an error token: {other:?}", token.text()),
        }
    }

    // --- Spans -----------------------------------------------------------------------------------

    #[test]
    fn every_token_carries_its_start_end_and_byte_range() {
        let text = "at(agent, 4.5).";
        let tokens = tokens(text);
        assert_lossless(text, &tokens);
        let spans: Vec<_> = tokens
            .iter()
            .map(|token| (token.text(), at(token.span())))
            .collect();
        assert_eq!(
            spans,
            [
                ("at", (1, 1, 1, 3, 0..2)),
                ("(", (1, 3, 1, 4, 2..3)),
                ("agent", (1, 4, 1, 9, 3..8)),
                (",", (1, 9, 1, 10, 8..9)),
                ("4.5", (1, 11, 1, 14, 10..13)),
                (")", (1, 14, 1, 15, 13..14)),
                (".", (1, 15, 1, 16, 14..15)),
                ("", (1, 16, 1, 16, 15..15)),
            ]
        );
    }

    #[test]
    fn an_astral_character_is_one_column_and_four_bytes() {
        // U+1F332 is one code point and four UTF-8 bytes.
        let text = "label(\"🌲\", ?x)";
        let tokens = tokens(text);
        assert_lossless(text, &tokens);
        assert_eq!(tokens[2].text(), "\"🌲\"");
        assert_eq!(at(tokens[2].span()), (1, 7, 1, 10, 6..12));
        assert_eq!(tokens[3].kind, TokenKind::Comma);
        assert_eq!(at(tokens[3].span()), (1, 10, 1, 11, 12..13));
        assert_eq!(at(tokens[4].span()), (1, 12, 1, 14, 14..16));
    }

    #[test]
    fn an_astral_character_outside_a_string_is_one_error_token_of_four_bytes() {
        let text = "a🌲b";
        let tokens = tokens(text);
        assert_lossless(text, &tokens);
        assert_eq!(error_of(&tokens[1]), (K::UnexpectedCharacter, 1, 2));
        assert_eq!(at(tokens[1].span()), (1, 2, 1, 3, 1..5));
        assert_eq!(tokens[2].kind, TokenKind::Identifier("b".to_string()));
        assert_eq!(at(tokens[2].span()), (1, 3, 1, 4, 5..6));
    }

    #[test]
    fn crlf_is_one_whitespace_run_and_the_carriage_return_is_a_column() {
        let text = "a\r\nbb\r\n";
        let tokens = tokens(text);
        assert_lossless(text, &tokens);
        assert_eq!(at(tokens[0].span()), (1, 1, 1, 2, 0..1));
        assert_eq!(trivia(&tokens[1]), [(TriviaKind::Whitespace, "\r\n")]);
        // The carriage return occupies column 2 of line 1; the line feed ends the line.
        assert_eq!(at(tokens[1].leading_trivia()[0].span()), (1, 2, 2, 1, 1..3));
        assert_eq!(at(tokens[1].span()), (2, 1, 2, 3, 3..5));
        assert_eq!(tokens[2].kind, TokenKind::End);
        assert_eq!(at(tokens[2].span()), (3, 1, 3, 1, 7..7));
    }

    #[test]
    fn a_lone_carriage_return_never_breaks_a_line() {
        let text = "a\rb";
        let tokens = tokens(text);
        assert_eq!(at(tokens[1].span()), (1, 3, 1, 4, 2..3));
    }

    // --- Trivia ----------------------------------------------------------------------------------

    #[test]
    fn comments_and_whitespace_are_the_next_tokens_leading_trivia() {
        let text = "a // one\n  // two\nb // tail";
        let tokens = tokens(text);
        assert_lossless(text, &tokens);
        assert_eq!(tokens[0].leading_trivia(), []);
        assert_eq!(
            trivia(&tokens[1]),
            [
                (TriviaKind::Whitespace, " "),
                (TriviaKind::Comment, "// one"),
                (TriviaKind::Whitespace, "\n  "),
                (TriviaKind::Comment, "// two"),
                (TriviaKind::Whitespace, "\n"),
            ]
        );
        assert_eq!(at(tokens[1].leading_trivia()[1].span()), (1, 3, 1, 9, 2..8));
        // Trailing trivia belongs to the end token.
        assert_eq!(tokens[2].kind, TokenKind::End);
        assert_eq!(
            trivia(&tokens[2]),
            [
                (TriviaKind::Whitespace, " "),
                (TriviaKind::Comment, "// tail")
            ]
        );
    }

    #[test]
    fn a_comment_under_crlf_keeps_its_carriage_return() {
        let text = "// note\r\na";
        let tokens = tokens(text);
        assert_lossless(text, &tokens);
        assert_eq!(
            trivia(&tokens[0]),
            [
                (TriviaKind::Comment, "// note\r"),
                (TriviaKind::Whitespace, "\n")
            ]
        );
        assert_eq!(at(tokens[0].span()), (2, 1, 2, 2, 9..10));
    }

    #[test]
    fn a_text_of_trivia_only_is_all_trailing_trivia() {
        for text in [
            "",
            " ",
            "// only",
            "\r\n\t// x\r\n",
            "\u{FEFF}",
            "\u{FEFF}// x",
        ] {
            let tokens = tokens(text);
            assert_lossless(text, &tokens);
            assert_eq!(tokens.len(), 1, "{text:?}");
            assert_eq!(tokens[0].kind, TokenKind::End);
        }
    }

    #[test]
    fn a_leading_bom_is_trivia_of_three_bytes_and_no_column() {
        let text = "\u{FEFF}a";
        let tokens = tokens(text);
        assert_lossless(text, &tokens);
        assert_eq!(
            trivia(&tokens[0]),
            [(TriviaKind::ByteOrderMark, "\u{FEFF}")]
        );
        assert_eq!(at(tokens[0].leading_trivia()[0].span()), (1, 1, 1, 1, 0..3));
        assert_eq!(at(tokens[0].span()), (1, 1, 1, 2, 3..4));
    }

    #[test]
    fn a_second_bom_is_an_error_token_not_trivia() {
        let text = "\u{FEFF}\u{FEFF}a";
        let tokens = tokens(text);
        assert_lossless(text, &tokens);
        assert_eq!(error_of(&tokens[0]), (K::UnexpectedCharacter, 1, 1));
        assert_eq!(tokens[0].span().bytes(), 3..6);
        assert_eq!(at(tokens[1].span()), (1, 2, 1, 3, 6..7));
    }

    // --- Resuming after every lexical error kind -------------------------------------------------

    /// `bad ok`: the error token covers `covers`, starts at `(line, column)` with `kind`, and the
    /// lexer resumes with the identifier `ok` at `ok_at`.
    fn assert_resumes(
        text: &str,
        kind: LoadErrorKind,
        covers: &str,
        ok_at: (usize, usize),
    ) -> Vec<Token> {
        let tokens = tokens(text);
        assert_lossless(text, &tokens);
        let bad = &tokens[0];
        assert_eq!(error_of(bad).0, kind, "{text:?}");
        assert_eq!(bad.text(), covers, "{text:?}");
        assert!(!bad.text().is_empty(), "{text:?}: an empty error token");
        let ok = tokens
            .iter()
            .find(|token| token.kind == TokenKind::Identifier("ok".to_string()))
            .unwrap_or_else(|| panic!("{text:?}: lexing did not resume: {tokens:?}"));
        assert_eq!(
            (ok.span().start().line(), ok.span().start().column()),
            ok_at,
            "{text:?}"
        );
        tokens
    }

    #[test]
    fn resumes_after_an_unexpected_character() {
        assert_resumes("; ok", K::UnexpectedCharacter, ";", (1, 3));
        assert_resumes("? ok", K::UnexpectedCharacter, "?", (1, 3));
        assert_resumes("-ok", K::UnexpectedCharacter, "-", (1, 2));
        assert_resumes("/ok", K::UnexpectedCharacter, "/", (1, 2));
        assert_resumes(":ok", K::UnexpectedCharacter, ":", (1, 2));
        assert_resumes("_ok", K::UnexpectedCharacter, "_", (1, 2));
        assert_resumes("🌲ok", K::UnexpectedCharacter, "🌲", (1, 2));
        assert_resumes("\u{A0}ok", K::UnexpectedCharacter, "\u{A0}", (1, 2));
    }

    #[test]
    fn resumes_after_an_unterminated_string_at_its_line_feed() {
        let resumed = assert_resumes("\"abc\nok", K::UnterminatedString, "\"abc", (2, 1));
        // The line feed that ended the string is trivia before the next token.
        assert_eq!(trivia(&resumed[1]), [(TriviaKind::Whitespace, "\n")]);
        // Under CRLF the carriage return is part of the string's line, so the error token's.
        assert_resumes("\"abc\r\nok", K::UnterminatedString, "\"abc\r", (2, 1));
        // A backslash right before the line feed is still unterminated.
        assert_resumes("\"abc\\\nok", K::UnterminatedString, "\"abc\\", (2, 1));
        // At the end of the text the error token is followed by the end token.
        let tokens = tokens("x \"abc");
        assert_eq!(tokens[1].text(), "\"abc");
        assert_eq!(error_of(&tokens[1]), (K::UnterminatedString, 1, 3));
        assert_eq!(tokens[2].kind, TokenKind::End);
    }

    #[test]
    fn resumes_after_an_invalid_escape_past_the_closing_quote() {
        let tokens = assert_resumes("\"a\\tb\" ok", K::InvalidEscape, "\"a\\tb\"", (1, 8));
        // The error is at the backslash, the token at the opening quote.
        assert_eq!(error_of(&tokens[0]), (K::InvalidEscape, 1, 3));
        assert_eq!(at(tokens[0].span()), (1, 1, 1, 7, 0..6));
    }

    #[test]
    fn resumes_after_a_malformed_number_and_the_name_it_runs_into() {
        assert_resumes("3rd ok", K::MalformedNumber, "3rd", (1, 5));
        assert_resumes("-4.5e_x ok", K::MalformedNumber, "-4.5e_x", (1, 9));
        assert_resumes("2E ok", K::MalformedNumber, "2E", (1, 4));
        // The name ends at the first code point that is not a letter, digit, or `_`.
        let tokens = assert_resumes("2E+ok", K::MalformedNumber, "2E", (1, 4));
        assert_eq!(error_of(&tokens[1]), (K::UnexpectedCharacter, 1, 3));
    }

    #[test]
    fn resumes_after_an_integer_out_of_range() {
        assert_resumes(
            "9223372036854775808,ok",
            K::IntegerOutOfRange,
            "9223372036854775808",
            (1, 21),
        );
    }

    #[test]
    fn resumes_after_a_number_out_of_range() {
        assert_resumes("1E309)ok", K::NumberOutOfRange, "1E309", (1, 7));
    }

    #[test]
    fn resumes_after_a_blank_string() {
        assert_resumes("\" \t\" ok", K::BlankString, "\" \t\"", (1, 6));
        assert_resumes("\"\" ok", K::BlankString, "\"\"", (1, 4));
    }

    #[test]
    fn resumes_after_colon_minus_having_taken_both_characters() {
        let tokens = assert_resumes(":-ok", K::RulesNotSupported, ":-", (1, 3));
        assert_eq!(tokens.len(), 3);
    }

    #[test]
    fn resumes_after_a_reserved_word_variable_having_taken_the_whole_name() {
        assert_resumes("?cost ok", K::ReservedWord, "?cost", (1, 7));
        assert_resumes("?true(ok", K::ReservedWord, "?true", (1, 7));
    }

    #[test]
    fn several_errors_in_a_row_each_become_one_token() {
        let text = ";;🌲:-?drops\"\"3rd\"x";
        let tokens = tokens(text);
        assert_lossless(text, &tokens);
        let errors: Vec<_> = tokens
            .iter()
            .filter(|token| token.kind != TokenKind::End)
            .map(|token| (token.text(), error_of(token)))
            .collect();
        assert_eq!(
            errors,
            [
                (";", (K::UnexpectedCharacter, 1, 1)),
                (";", (K::UnexpectedCharacter, 1, 2)),
                ("🌲", (K::UnexpectedCharacter, 1, 3)),
                (":-", (K::RulesNotSupported, 1, 4)),
                ("?drops", (K::ReservedWord, 1, 6)),
                ("\"\"", (K::BlankString, 1, 12)),
                ("3rd", (K::MalformedNumber, 1, 14)),
                ("\"x", (K::UnterminatedString, 1, 17)),
            ]
        );
    }

    #[test]
    fn the_end_token_repeats_and_never_advances() {
        let mut lexer = Lexer::new("a ");
        assert_eq!(lexer.next_token().text(), "a");
        let end = lexer.next_token();
        assert_eq!(end.kind, TokenKind::End);
        assert_eq!(at(end.span()), (1, 3, 1, 3, 2..2));
        for _ in 0..3 {
            let again = lexer.next_token();
            assert_eq!(again.kind, TokenKind::End);
            assert_eq!(again.span(), end.span());
            assert_eq!(again.leading_trivia(), []);
        }
    }
}

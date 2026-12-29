//! Load errors: the fixed list of kinds, their positions, and the failure value [`crate::load`]
//! returns.

use std::fmt;

/// A 1-based line and column in a loaded text, columns counted in Unicode code points.
///
/// A line feed (U+000A) ends a line; every other code point, including a carriage return and a
/// tab, advances the column by one. A single leading U+FEFF occupies no column. See
/// `docs/designs/language.md`, "Characters and positions".
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct Position {
    line: usize,
    column: usize,
}

impl Position {
    /// Line 1, column 1: the start of every text, and the end of the empty text.
    pub const START: Self = Self { line: 1, column: 1 };

    /// Builds a position from a 1-based `line` and `column`.
    #[must_use]
    pub const fn new(line: usize, column: usize) -> Self {
        Self { line, column }
    }

    /// The 1-based line.
    #[must_use]
    pub const fn line(self) -> usize {
        self.line
    }

    /// The 1-based column, counted in code points.
    #[must_use]
    pub const fn column(self) -> usize {
        self.column
    }
}

impl fmt::Display for Position {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{}:{}", self.line, self.column)
    }
}

/// Which loading phase reports an error kind, and so which error policy applies.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum LoadPhase {
    /// The syntax phase: lexing and parsing, which stops at the first error.
    Syntax,
    /// The semantic phase: goal naming and schema registration, which collects every error.
    Semantic,
}

impl LoadPhase {
    /// The phase's name as the conformance cases spell it: `syntax` or `semantic`.
    #[must_use]
    pub const fn name(self) -> &'static str {
        match self {
            Self::Syntax => "syntax",
            Self::Semantic => "semantic",
        }
    }
}

impl fmt::Display for LoadPhase {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(self.name())
    }
}

/// The kind of a load error: the fixed list in `docs/designs/language.md`, "Error kinds".
///
/// Exhaustive by design. The list is a closed contract shared by every implementation
/// (ADR-0011), so adding a kind is a design change, not an incremental extension.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum LoadErrorKind {
    /// A code point that cannot begin a token, or a lone `-`, `?`, `:`, or `/`.
    UnexpectedCharacter,
    /// A token the grammar does not accept at that place.
    UnexpectedToken,
    /// The text ends where a token is required.
    UnexpectedEndOfText,
    /// The text ends inside a string.
    UnterminatedString,
    /// A `\` in a string followed by neither `"` nor `\`.
    InvalidEscape,
    /// A string whose value is blank: empty, or only code points on the fixed list of
    /// `docs/designs/language.md`, "Strings" (the 25 Unicode `White_Space` code points).
    BlankString,
    /// A number directly followed by an ASCII letter or `_`.
    MalformedNumber,
    /// An integer literal outside 64 signed bits.
    IntegerOutOfRange,
    /// A double literal that converts to an infinity.
    NumberOutOfRange,
    /// A reserved word as a functor, operator name, goal name, variable name, or argument other
    /// than `true`/`false`.
    ReservedWord,
    /// `:-` outside a string or comment.
    RulesNotSupported,
    /// `(` directly after an argument.
    NestedTerm,
    /// `()` after a functor or an operator name.
    EmptyArguments,
    /// A fact clause containing a variable.
    NonGroundFact,
    /// An operator parameter that is an identifier, reserved word, number, or string.
    ParameterNotVariable,
    /// A section word used twice in one operator clause.
    DuplicateSection,
    /// A negative cost literal.
    InvalidCost,
    /// A limit's count that is not an integer literal from 1 to 2147483647.
    InvalidLimit,
    /// A `+` or `-` directly after a variable or a number in an argument list that is not in
    /// `adds`.
    ExpressionNotAllowed,
    /// An anonymous goal in a text with two or more goals.
    UnnamedGoal,
    /// A goal name already used by an earlier goal.
    DuplicateGoalName,
    /// An effect variable in no parameter or precondition (schema registration).
    UnboundEffectVariable,
    /// An operator with the name and parameter count of an earlier one.
    DuplicateSchemaSignature,
    /// A parameter in no precondition and no effect (schema registration).
    UnusedParameter,
    /// A parameter in no precondition and no add effect (schema registration).
    UnbindableParameter,
    /// A variable of a comparison or a sum that no term of the operator's `needs`, or of the goal,
    /// holds.
    UnboundNumericVariable,
    /// A key variable missing from one of its limit's patterns (registration).
    LimitKeyNotInPattern,
    /// A variable outside the key in two of a limit's patterns (registration).
    LimitVariableShared,
}

impl LoadErrorKind {
    /// Every kind, in the order of `docs/designs/language.md`'s "Error kinds" table.
    pub const ALL: [Self; 28] = [
        Self::UnexpectedCharacter,
        Self::UnexpectedToken,
        Self::UnexpectedEndOfText,
        Self::UnterminatedString,
        Self::InvalidEscape,
        Self::BlankString,
        Self::MalformedNumber,
        Self::IntegerOutOfRange,
        Self::NumberOutOfRange,
        Self::ReservedWord,
        Self::RulesNotSupported,
        Self::NestedTerm,
        Self::EmptyArguments,
        Self::NonGroundFact,
        Self::ParameterNotVariable,
        Self::DuplicateSection,
        Self::InvalidCost,
        Self::InvalidLimit,
        Self::ExpressionNotAllowed,
        Self::UnnamedGoal,
        Self::DuplicateGoalName,
        Self::UnboundEffectVariable,
        Self::DuplicateSchemaSignature,
        Self::UnusedParameter,
        Self::UnbindableParameter,
        Self::UnboundNumericVariable,
        Self::LimitKeyNotInPattern,
        Self::LimitVariableShared,
    ];

    /// The kind's name exactly as `docs/designs/language.md` writes it (`unexpectedCharacter`,
    /// `duplicateSchemaSignature`, ...). Semantic errors sort by this name after their position.
    #[must_use]
    pub const fn name(self) -> &'static str {
        match self {
            Self::UnexpectedCharacter => "unexpectedCharacter",
            Self::UnexpectedToken => "unexpectedToken",
            Self::UnexpectedEndOfText => "unexpectedEndOfText",
            Self::UnterminatedString => "unterminatedString",
            Self::InvalidEscape => "invalidEscape",
            Self::BlankString => "blankString",
            Self::MalformedNumber => "malformedNumber",
            Self::IntegerOutOfRange => "integerOutOfRange",
            Self::NumberOutOfRange => "numberOutOfRange",
            Self::ReservedWord => "reservedWord",
            Self::RulesNotSupported => "rulesNotSupported",
            Self::NestedTerm => "nestedTerm",
            Self::EmptyArguments => "emptyArguments",
            Self::NonGroundFact => "nonGroundFact",
            Self::ParameterNotVariable => "parameterNotVariable",
            Self::DuplicateSection => "duplicateSection",
            Self::InvalidCost => "invalidCost",
            Self::InvalidLimit => "invalidLimit",
            Self::ExpressionNotAllowed => "expressionNotAllowed",
            Self::UnnamedGoal => "unnamedGoal",
            Self::DuplicateGoalName => "duplicateGoalName",
            Self::UnboundEffectVariable => "unboundEffectVariable",
            Self::DuplicateSchemaSignature => "duplicateSchemaSignature",
            Self::UnusedParameter => "unusedParameter",
            Self::UnbindableParameter => "unbindableParameter",
            Self::UnboundNumericVariable => "unboundNumericVariable",
            Self::LimitKeyNotInPattern => "limitKeyNotInPattern",
            Self::LimitVariableShared => "limitVariableShared",
        }
    }

    /// The kind whose [`name`](Self::name) is `name`, or `None` when no kind is spelled so.
    #[must_use]
    pub fn from_name(name: &str) -> Option<Self> {
        Self::ALL.into_iter().find(|kind| kind.name() == name)
    }

    /// The phase that reports this kind.
    #[must_use]
    pub const fn phase(self) -> LoadPhase {
        match self {
            Self::UnnamedGoal
            | Self::DuplicateGoalName
            | Self::UnboundEffectVariable
            | Self::DuplicateSchemaSignature
            | Self::UnusedParameter
            | Self::UnbindableParameter
            | Self::UnboundNumericVariable
            | Self::LimitKeyNotInPattern
            | Self::LimitVariableShared => LoadPhase::Semantic,
            _ => LoadPhase::Syntax,
        }
    }
}

impl fmt::Display for LoadErrorKind {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(self.name())
    }
}

/// One load error: its kind, its position, and a human-readable message.
///
/// The kind and position are the contract every implementation shares; the message wording is
/// not, and may change.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct LoadError {
    kind: LoadErrorKind,
    position: Position,
    message: String,
}

impl LoadError {
    pub(crate) fn new(kind: LoadErrorKind, position: Position, message: impl Into<String>) -> Self {
        Self {
            kind,
            position,
            message: message.into(),
        }
    }

    /// The error's kind.
    #[must_use]
    pub fn kind(&self) -> LoadErrorKind {
        self.kind
    }

    /// Where the error is positioned (each kind's rule is in `docs/designs/language.md`).
    #[must_use]
    pub fn position(&self) -> Position {
        self.position
    }

    /// The 1-based line of [`position`](Self::position).
    #[must_use]
    pub fn line(&self) -> usize {
        self.position.line
    }

    /// The 1-based column of [`position`](Self::position), counted in code points.
    #[must_use]
    pub fn column(&self) -> usize {
        self.position.column
    }

    /// A human-readable description. Its wording is not part of the contract.
    #[must_use]
    pub fn message(&self) -> &str {
        &self.message
    }
}

impl fmt::Display for LoadError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{} at {}: {}", self.kind, self.position, self.message)
    }
}

impl std::error::Error for LoadError {}

/// The failure side of [`crate::load`]: every error one load reported, all from one phase.
///
/// Always non-empty. A syntax failure holds exactly one error, the first one in the text. A
/// semantic failure holds every semantic error, sorted by line, then column, then kind name, with
/// exact duplicates removed.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct LoadErrors {
    phase: LoadPhase,
    errors: Vec<LoadError>,
}

impl LoadErrors {
    /// A syntax failure: the single first error.
    pub(crate) fn syntax(error: LoadError) -> Self {
        Self {
            phase: LoadPhase::Syntax,
            errors: vec![error],
        }
    }

    /// A semantic failure. The caller passes a non-empty, sorted, de-duplicated list.
    pub(crate) fn semantic(errors: Vec<LoadError>) -> Self {
        Self {
            phase: LoadPhase::Semantic,
            errors,
        }
    }

    /// The phase that failed.
    #[must_use]
    pub fn phase(&self) -> LoadPhase {
        self.phase
    }

    /// The errors, in reporting order.
    #[must_use]
    pub fn errors(&self) -> &[LoadError] {
        &self.errors
    }
}

impl fmt::Display for LoadErrors {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{} error", self.phase)?;
        if self.errors.len() != 1 {
            write!(f, "s")?;
        }
        for (index, error) in self.errors.iter().enumerate() {
            write!(f, "{}{error}", if index == 0 { ": " } else { "; " })?;
        }
        Ok(())
    }
}

impl std::error::Error for LoadErrors {}

impl std::ops::Deref for LoadErrors {
    type Target = [LoadError];

    fn deref(&self) -> &[LoadError] {
        &self.errors
    }
}

impl<'a> IntoIterator for &'a LoadErrors {
    type Item = &'a LoadError;
    type IntoIter = std::slice::Iter<'a, LoadError>;

    fn into_iter(self) -> Self::IntoIter {
        self.errors.iter()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_kind_round_trips_through_its_name() {
        for kind in LoadErrorKind::ALL {
            assert_eq!(LoadErrorKind::from_name(kind.name()), Some(kind));
        }
        assert_eq!(LoadErrorKind::from_name("UnexpectedToken"), None);
    }

    #[test]
    fn nine_kinds_are_semantic_and_the_rest_syntax() {
        let semantic: Vec<&str> = LoadErrorKind::ALL
            .into_iter()
            .filter(|kind| kind.phase() == LoadPhase::Semantic)
            .map(LoadErrorKind::name)
            .collect();
        assert_eq!(
            semantic,
            [
                "unnamedGoal",
                "duplicateGoalName",
                "unboundEffectVariable",
                "duplicateSchemaSignature",
                "unusedParameter",
                "unbindableParameter",
                "unboundNumericVariable",
                "limitKeyNotInPattern",
                "limitVariableShared",
            ]
        );
    }
}

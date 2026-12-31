//! Error values for corpus term parsing and scenario loading.
//!
//! Both errors name the offending input (a term string, or a scenario file) and, where the
//! problem is lexical, the character position — `corpus/FORMAT.md`'s "malformed files always
//! fail" rule requires this, never a silent skip.

use std::fmt;

/// A term string did not match the grammar in `corpus/FORMAT.md`.
///
/// Carries the full offending input, the 0-based character position where parsing failed, and
/// what was expected there — mirroring `dotnet/tests/Planter.ScenarioTests/TermParseException.cs`.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct TermParseError {
    /// The full term string that failed to parse.
    pub input: String,
    /// The 0-based character position within `input` where parsing failed.
    pub position: usize,
    /// What the parser expected to find at `position`.
    pub expected: String,
}

impl TermParseError {
    /// Builds a parse error naming `input`, the failing `position`, and what was `expected` there.
    pub fn new(input: &str, position: usize, expected: impl Into<String>) -> Self {
        Self {
            input: input.to_string(),
            position,
            expected: expected.into(),
        }
    }
}

impl fmt::Display for TermParseError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(
            f,
            "cannot parse term '{}' at position {}: expected {}.",
            self.input, self.position, self.expected
        )
    }
}

impl std::error::Error for TermParseError {}

/// A scenario file failed to parse or failed validation.
///
/// Carries the offending file (or, from unit tests, a synthetic identifier) and a detail message
/// naming the violated rule — mirroring
/// `dotnet/tests/Planter.ScenarioTests/ScenarioLoadException.cs`. A malformed scenario is a failing
/// test, never a skipped one (`corpus/FORMAT.md`, "Malformed files always fail").
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ScenarioLoadError {
    /// The path (or synthetic identifier) of the offending scenario file.
    pub file: String,
    /// What rule was violated, and any offending value.
    pub detail: String,
}

impl ScenarioLoadError {
    /// Builds a scenario load error naming `file` and a `detail` message describing the violated
    /// rule.
    pub fn new(file: impl Into<String>, detail: impl Into<String>) -> Self {
        Self {
            file: file.into(),
            detail: detail.into(),
        }
    }
}

impl fmt::Display for ScenarioLoadError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "scenario '{}': {}", self.file, self.detail)
    }
}

impl std::error::Error for ScenarioLoadError {}

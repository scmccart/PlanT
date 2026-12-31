//! The conformance case format of `fixtures/language/README.md`, as serde types.
//!
//! Every object denies unknown properties, every field the README marks required has no default,
//! and a term is an externally tagged enum, so a term object with zero keys, two keys, or an
//! unknown key fails to parse. What serde cannot check by shape (a known error-kind name, a
//! ground fact, sorted errors) is checked when the case is turned into values.

use serde::{Deserialize, Deserializer};

/// `description` is optional, but when present it must be a string (not `null`).
fn optional_string<'de, D: Deserializer<'de>>(deserializer: D) -> Result<Option<String>, D::Error> {
    String::deserialize(deserializer).map(Some)
}

/// A load case: `load/<name>.json`.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct LoadCase {
    pub name: String,
    #[serde(default, deserialize_with = "optional_string")]
    #[allow(dead_code)] // Read only for its type.
    pub description: Option<String>,
    pub expect: LoadExpectation,
}

/// What loading a case's source must produce.
#[derive(Debug, Deserialize)]
#[serde(tag = "kind", rename_all = "camelCase", deny_unknown_fields)]
pub enum LoadExpectation {
    Document {
        facts: Vec<FactDto>,
        #[serde(default)]
        limits: Vec<LimitDto>,
        operators: Vec<OperatorDto>,
        goals: Vec<GoalDto>,
    },
    Errors {
        phase: String,
        errors: Vec<ErrorDto>,
    },
}

/// A write case: `write/<name>.json`.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct WriteCase {
    pub name: String,
    #[serde(default, deserialize_with = "optional_string")]
    #[allow(dead_code)] // Read only for its type.
    pub description: Option<String>,
    pub document: DocumentDto,
    pub expect: WriteExpectation,
}

/// A document as data.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct DocumentDto {
    pub facts: Vec<FactDto>,
    #[serde(default)]
    pub limits: Vec<LimitDto>,
    pub operators: Vec<OperatorDto>,
    pub goals: Vec<GoalDto>,
}

/// A limit.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct LimitDto {
    pub count: u32,
    pub key: Vec<String>,
    pub patterns: Vec<FactDto>,
}

/// What writing a case's document must produce.
#[derive(Debug, Deserialize)]
#[serde(tag = "kind", rename_all = "camelCase", deny_unknown_fields)]
pub enum WriteExpectation {
    Text {
        text: String,
    },
    WriteError {
        #[serde(rename = "errorKind")]
        error_kind: String,
    },
}

/// One expected load error.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct ErrorDto {
    pub kind: String,
    pub line: usize,
    pub column: usize,
}

/// A fact, a section term, or a goal condition.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct FactDto {
    pub functor: String,
    pub args: Vec<TermDto>,
}

/// A term: an object with exactly one key.
#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub enum TermDto {
    Variable(String),
    #[serde(rename = "string")]
    Str(String),
    /// A 64-bit integer as a decimal string.
    Long(String),
    Double(f64),
    Bool(bool),
    /// Write cases only: the variable after standardize-apart renaming.
    RenamedVariable(String),
    /// Two operands or more. Only a side of a comparison or an argument in `adds` may be one.
    Sum(SumDto),
}

/// A sum: its first operand, then the others with the sign before each.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SumDto {
    pub first: Box<TermDto>,
    pub rest: Vec<SignedDto>,
}

/// An operand of a sum after the first.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SignedDto {
    pub sign: String,
    pub operand: TermDto,
}

/// A comparison: two sides, each an operand or a sum.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct ComparisonDto {
    pub left: TermDto,
    pub relation: String,
    pub right: TermDto,
}

/// An operator schema.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct OperatorDto {
    pub name: String,
    pub parameters: Vec<String>,
    pub cost: CostDto,
    pub needs: Vec<FactDto>,
    #[serde(default)]
    pub comparisons: Vec<ComparisonDto>,
    pub adds: Vec<FactDto>,
    pub drops: Vec<FactDto>,
}

/// A static cost as a JSON number, or (write cases only) `{ "host": true }`.
#[derive(Debug, Deserialize)]
#[serde(untagged)]
pub enum CostDto {
    Static(f64),
    Host(HostCostDto),
}

/// `{ "host": true }`.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct HostCostDto {
    pub host: bool,
}

/// A goal: its name (required, and `null` when anonymous) and its conditions.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct GoalDto {
    // `deserialize_with` makes the field required: serde's implicit "missing means `None`" for
    // `Option` applies only without it.
    #[serde(deserialize_with = "Option::deserialize")]
    pub name: Option<String>,
    pub conditions: Vec<FactDto>,
    #[serde(default)]
    pub comparisons: Vec<ComparisonDto>,
}

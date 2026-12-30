//! The writer: a document in, canonical text (or a write failure) out.
//!
//! The layout is `docs/designs/language.md`, "Canonical layout", byte for byte. The text loads
//! back to a document equal to the one written, and writing that document again gives the same
//! text.

use std::cmp::Ordering;
use std::fmt;

use planter_planner::{
    ActionCost, Comparison, Cost, Effect, EffectArgument, Expression, Limit, Operand,
    OperatorSchema,
};
use planter_unification::{Constant, Fact, GroundFact, Term, Variable};

use crate::document::{Document, NamedGoal};
use crate::syntax::lexer::RESERVED_WORDS;

/// The kind of a write failure: what the document holds that the language cannot express.
///
/// Exhaustive by design, like [`crate::LoadErrorKind`]: the list is a closed contract shared by
/// every implementation.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum WriteErrorKind {
    /// A functor, operator name, or goal name that is not an identifier or is a reserved word.
    UnwritableName,
    /// A variable whose name is not an identifier or is a reserved word, or that carries a
    /// standardize-apart generation.
    UnwritableVariable,
    /// An operator whose cost is computed by the host.
    UnwritableCost,
}

impl WriteErrorKind {
    /// Every kind, in the order of `docs/designs/language.md`'s "Write failures" table.
    pub const ALL: [Self; 3] = [
        Self::UnwritableName,
        Self::UnwritableVariable,
        Self::UnwritableCost,
    ];

    /// The kind's name exactly as `docs/designs/language.md` writes it (`unwritableName`, ...).
    #[must_use]
    pub const fn name(self) -> &'static str {
        match self {
            Self::UnwritableName => "unwritableName",
            Self::UnwritableVariable => "unwritableVariable",
            Self::UnwritableCost => "unwritableCost",
        }
    }

    /// The kind whose [`name`](Self::name) is `name`, or `None` when no kind is spelled so.
    #[must_use]
    pub fn from_name(name: &str) -> Option<Self> {
        Self::ALL.into_iter().find(|kind| kind.name() == name)
    }
}

impl fmt::Display for WriteErrorKind {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(self.name())
    }
}

/// The failure side of [`write`](fn@write): the first thing, in writing order, the language cannot express.
#[derive(Clone, Debug, PartialEq, Eq, Hash)]
pub struct WriteError {
    kind: WriteErrorKind,
    message: String,
}

impl WriteError {
    fn new(kind: WriteErrorKind, message: String) -> Self {
        Self { kind, message }
    }

    /// The failure's kind.
    #[must_use]
    pub fn kind(&self) -> WriteErrorKind {
        self.kind
    }

    /// A human-readable description naming the unwritable item. Its wording is not part of the
    /// contract.
    #[must_use]
    pub fn message(&self) -> &str {
        &self.message
    }
}

impl fmt::Display for WriteError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{}: {}", self.kind, self.message)
    }
}

impl std::error::Error for WriteError {}

/// Writes `document` as canonical text: a pure computation that never panics.
///
/// The facts come first, in `docs/designs/planner.md`'s canonical condition order, then the limits
/// and then the operators in schema-set order, then the goals in document order, the four groups
/// separated by one blank line. A non-empty text ends with one line feed; the empty document writes the empty
/// text. Loading the text gives a document equal to `document`, with the same static costs.
///
/// # Errors
///
/// Returns the first [`WriteError`] in writing order (the facts in canonical order, then each
/// limit's key and patterns, then each operator's name, parameters, cost, `needs`, `adds`, and `drops`, then each goal's name and
/// conditions) when the document holds a name or variable that is not an identifier or is a
/// reserved word, a variable with a standardize-apart generation, or a host-computed cost. Every
/// string constant has a written form.
///
/// # Examples
///
/// ```
/// let document = planter_language::load("at(guard, \"Old Tom\").\noperator Wait cost 1.").unwrap();
/// assert_eq!(
///     planter_language::write(&document).unwrap(),
///     "at(guard, \"Old Tom\").\n\noperator Wait.\n",
/// );
/// ```
pub fn write(document: &Document) -> Result<String, WriteError> {
    let mut groups: Vec<String> = Vec::with_capacity(4);

    let mut facts: Vec<&GroundFact> = document.state().facts().collect();
    facts.sort_by(|a, b| compare_facts(a, b));
    let mut text = String::new();
    for fact in facts {
        write_name(&mut text, fact.functor(), "functor")?;
        write_list(&mut text, fact.args(), |out, constant| {
            write_constant(out, constant);
            Ok(())
        })?;
        text.push_str(".\n");
    }
    if !text.is_empty() {
        groups.push(text);
    }

    let mut text = String::new();
    for limit in document.schemas().limits() {
        write_limit(&mut text, limit)?;
    }
    if !text.is_empty() {
        groups.push(text);
    }

    let operators = document
        .schemas()
        .schemas()
        .iter()
        .map(write_operator)
        .collect::<Result<Vec<_>, _>>()?;
    if !operators.is_empty() {
        groups.push(operators.join("\n"));
    }

    let mut text = String::new();
    for goal in document.goals() {
        write_goal(&mut text, goal)?;
    }
    if !text.is_empty() {
        groups.push(text);
    }

    Ok(groups.join("\n"))
}

fn write_limit(text: &mut String, limit: &Limit) -> Result<(), WriteError> {
    text.push_str("limit ");
    text.push_str(&limit.count().to_string());
    for (index, variable) in limit.key().iter().enumerate() {
        text.push_str(if index == 0 { " per " } else { ", " });
        write_variable(text, variable)?;
    }
    text.push(' ');
    write_terms(text, limit.patterns())?;
    text.push_str(".\n");
    Ok(())
}

fn write_operator(schema: &OperatorSchema) -> Result<String, WriteError> {
    let mut text = String::from("operator ");
    write_name(&mut text, schema.name(), "operator name")?;
    if !schema.parameters().is_empty() {
        text.push('(');
        for (index, parameter) in schema.parameters().iter().enumerate() {
            if index > 0 {
                text.push_str(", ");
            }
            write_variable(&mut text, parameter)?;
        }
        text.push(')');
    }
    match schema.cost() {
        ActionCost::Static(cost) => {
            if !is_default_cost(*cost) {
                text.push_str(" cost ");
                text.push_str(&cost.to_string());
            }
        }
        ActionCost::Computed(_) => {
            return Err(WriteError::new(
                WriteErrorKind::UnwritableCost,
                format!(
                    "the operator '{}' has a cost computed by the host, which the language cannot express",
                    schema.name()
                ),
            ));
        }
    }
    if !(schema.preconditions().is_empty() && schema.comparisons().is_empty()) {
        text.push_str("\n    needs ");
        write_conditions(&mut text, schema.preconditions(), schema.comparisons())?;
    }
    if !schema.add_list().is_empty() {
        text.push_str("\n    adds ");
        write_effects(&mut text, schema.add_list())?;
    }
    if !schema.delete_list().is_empty() {
        text.push_str("\n    drops ");
        write_terms(&mut text, schema.delete_list())?;
    }
    text.push_str(".\n");
    Ok(text)
}

fn is_default_cost(cost: Cost) -> bool {
    cost.value().to_bits() == 1.0_f64.to_bits()
}

fn write_goal(text: &mut String, goal: &NamedGoal) -> Result<(), WriteError> {
    if let Some(name) = goal.name() {
        write_name(text, name, "goal name")?;
        text.push(' ');
    }
    text.push_str("?- ");
    write_conditions(text, goal.goal().conditions(), goal.goal().comparisons())?;
    text.push_str(".\n");
    Ok(())
}

/// Terms separated by a comma and one space, in the document's order.
fn write_terms(text: &mut String, terms: &[Fact]) -> Result<(), WriteError> {
    for (index, term) in terms.iter().enumerate() {
        if index > 0 {
            text.push_str(", ");
        }
        write_term(text, term)?;
    }
    Ok(())
}

fn write_term(text: &mut String, term: &Fact) -> Result<(), WriteError> {
    write_name(text, term.functor(), "functor")?;
    write_list(text, term.args(), write_argument)
}

fn write_argument(text: &mut String, argument: &Term) -> Result<(), WriteError> {
    match argument {
        Term::Constant(constant) => {
            write_constant(text, constant);
            Ok(())
        }
        Term::Variable(variable) => write_variable(text, variable),
    }
}

/// The terms, then the comparisons.
fn write_conditions(
    text: &mut String,
    terms: &[Fact],
    comparisons: &[Comparison],
) -> Result<(), WriteError> {
    write_terms(text, terms)?;
    for (index, comparison) in comparisons.iter().enumerate() {
        if index > 0 || !terms.is_empty() {
            text.push_str(", ");
        }
        write_expression(text, comparison.left())?;
        text.push(' ');
        text.push_str(&comparison.relation().to_string());
        text.push(' ');
        write_expression(text, comparison.right())?;
    }
    Ok(())
}

fn write_effects(text: &mut String, effects: &[Effect]) -> Result<(), WriteError> {
    for (index, effect) in effects.iter().enumerate() {
        if index > 0 {
            text.push_str(", ");
        }
        match effect {
            Effect::Fact(fact) => write_term(text, fact)?,
            Effect::Computed(computed) => {
                write_name(text, computed.functor(), "functor")?;
                write_list(text, computed.args(), |out, argument| match argument {
                    EffectArgument::Term(term) => write_argument(out, term),
                    EffectArgument::Sum(sum) => write_expression(out, sum),
                })?;
            }
        }
    }
    Ok(())
}

fn write_expression(text: &mut String, expression: &Expression) -> Result<(), WriteError> {
    write_operand(text, expression.first())?;
    for (sign, operand) in expression.rest() {
        text.push(' ');
        text.push_str(&sign.to_string());
        text.push(' ');
        write_operand(text, operand)?;
    }
    Ok(())
}

fn write_operand(text: &mut String, operand: &Operand) -> Result<(), WriteError> {
    match operand {
        Operand::Variable(variable) => write_variable(text, variable),
        Operand::Number(number) => {
            write_constant(text, number.constant());
            Ok(())
        }
    }
}

/// `(a, b)` after a functor, or nothing for a term with no arguments.
fn write_list<T>(
    text: &mut String,
    items: &[T],
    mut write_item: impl FnMut(&mut String, &T) -> Result<(), WriteError>,
) -> Result<(), WriteError> {
    if items.is_empty() {
        return Ok(());
    }
    text.push('(');
    for (index, item) in items.iter().enumerate() {
        if index > 0 {
            text.push_str(", ");
        }
        write_item(text, item)?;
    }
    text.push(')');
    Ok(())
}

fn write_name(text: &mut String, name: &str, role: &str) -> Result<(), WriteError> {
    if !is_identifier(name) {
        return Err(WriteError::new(
            WriteErrorKind::UnwritableName,
            format!("the {role} {name:?} is not an identifier, so it has no written form"),
        ));
    }
    if is_reserved(name) {
        return Err(WriteError::new(
            WriteErrorKind::UnwritableName,
            format!("the {role} '{name}' is a reserved word, so it has no written form"),
        ));
    }
    text.push_str(name);
    Ok(())
}

fn write_variable(text: &mut String, variable: &Variable) -> Result<(), WriteError> {
    let name = variable.name();
    if variable.generation() != 0 {
        return Err(WriteError::new(
            WriteErrorKind::UnwritableVariable,
            format!(
                "the variable '{variable}' carries a standardize-apart generation, which '?{name}' cannot express"
            ),
        ));
    }
    if !is_identifier(name) || is_reserved(name) {
        return Err(WriteError::new(
            WriteErrorKind::UnwritableVariable,
            format!(
                "the variable name {name:?} is not an identifier or is a reserved word, so it has no written form"
            ),
        ));
    }
    text.push('?');
    text.push_str(name);
    Ok(())
}

/// Every constant has a written form: strings are quoted when they must be (a line feed written
/// as `\n` so the string closes on its line), and doubles keep a `.` or `E` so they read back as
/// doubles.
fn write_constant(text: &mut String, constant: &Constant) {
    match constant {
        Constant::Str(value) => {
            if is_identifier(value) && !is_reserved(value) {
                text.push_str(value);
            } else {
                text.push('"');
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
            }
        }
        Constant::Long(value) => text.push_str(&value.to_string()),
        Constant::Double(_) => {
            // `Constant`'s display is `planner.md`'s canonical double rendering; `FiniteDouble`
            // has already normalized `-0.0`, so zero of either sign renders `0` here.
            let rendered = constant.to_string();
            let reads_as_double = rendered.contains(['.', 'E']);
            text.push_str(&rendered);
            if !reads_as_double {
                text.push_str(".0");
            }
        }
        Constant::Bool(value) => text.push_str(if *value { "true" } else { "false" }),
    }
}

/// An ASCII letter followed by ASCII letters, ASCII digits, or `_`.
fn is_identifier(text: &str) -> bool {
    let mut chars = text.chars();
    chars.next().is_some_and(|c| c.is_ascii_alphabetic())
        && chars.all(|c| c.is_ascii_alphanumeric() || c == '_')
}

fn is_reserved(text: &str) -> bool {
    RESERVED_WORDS.contains(&text)
}

// --- The canonical condition order (`docs/designs/planner.md`) ----------------------------------
//
// Functor by code point (Rust's `str` order compares UTF-8 bytes, which agrees with code-point
// order), then arity, then arguments left to right: constants by kind (string, integer, double,
// boolean), then by value. The planner keeps its own copy of this order private, and a fact in
// the initial state is ground, so the constant-only form is all the writer needs.

fn compare_facts(a: &GroundFact, b: &GroundFact) -> Ordering {
    a.functor()
        .cmp(b.functor())
        .then_with(|| a.arity().cmp(&b.arity()))
        .then_with(|| {
            a.args()
                .iter()
                .zip(b.args())
                .map(|(x, y)| compare_constants(x, y))
                .find(|ordering| ordering.is_ne())
                .unwrap_or(Ordering::Equal)
        })
}

fn compare_constants(a: &Constant, b: &Constant) -> Ordering {
    fn rank(constant: &Constant) -> u8 {
        match constant {
            Constant::Str(_) => 0,
            Constant::Long(_) => 1,
            Constant::Double(_) => 2,
            Constant::Bool(_) => 3,
        }
    }
    match (a, b) {
        (Constant::Str(x), Constant::Str(y)) => Ord::cmp(&**x, &**y),
        (Constant::Long(x), Constant::Long(y)) => x.cmp(y),
        // Finite and with `-0.0` normalized, so the total order is the numeric order.
        (Constant::Double(x), Constant::Double(y)) => x.get().total_cmp(&y.get()),
        (Constant::Bool(x), Constant::Bool(y)) => x.cmp(y),
        _ => rank(a).cmp(&rank(b)),
    }
}

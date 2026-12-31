//! Recursive-descent parser for the scenario corpus's compact term syntax
//! (`corpus/FORMAT.md`, "The term grammar"):
//!
//! ```text
//! term     := functor [ "(" arg { "," arg } ")" ]     // zero-arity: bare functor
//! arg      := variable | constant
//! variable := "?" identifier
//! constant := identifier (string) | integer (long) | decimal (double) | "true" | "false" (bool)
//! ```
//!
//! Terms are flat by design (no nested compounds), so `f(g(x))` is a parse error, never a smaller
//! term tree. Ports `dotnet/tests/Planter.ScenarioTests/TermParser.cs` line for line where the
//! grammar allows. [`parse_condition`] and [`parse_effect`] also read comparisons and sums
//! (`corpus/FORMAT.md`, "Comparisons and sums").

use planter_planner::{
    Comparison, Effect, EffectArgument, Expression, Number, Operand, Relation, Sign,
};
use planter_unification::{Constant, Fact, GroundFact, Term, Variable};

use super::error::TermParseError;

/// An item of a precondition list or of a goal.
#[derive(Clone, Debug, PartialEq)]
pub enum Condition {
    Fact(Fact),
    Comparison(Comparison),
}

/// Parses `input` as a term or a comparison.
///
/// # Errors
///
/// Returns [`TermParseError`] if `input` does not match the grammar.
pub fn parse_condition(input: &str) -> Result<Condition, TermParseError> {
    let chars: Vec<char> = input.chars().collect();
    let mut position = 0usize;
    skip_whitespace(&chars, &mut position);
    if !starts_operand(&chars, position) {
        return parse_fact(input).map(Condition::Fact);
    }
    let left = parse_expression(&chars, input, &mut position)?;
    let relation = parse_relation(&chars, input, &mut position)?;
    let right = parse_expression(&chars, input, &mut position)?;
    if position != chars.len() {
        return Err(TermParseError::new(
            input,
            position,
            "'+', '-' or end of input",
        ));
    }
    Ok(Condition::Comparison(Comparison::new(
        left, relation, right,
    )))
}

/// Parses `input` as an effect: a term in which an argument may be a sum.
///
/// # Errors
///
/// Returns [`TermParseError`] if `input` does not match the grammar.
pub fn parse_effect(input: &str) -> Result<Effect, TermParseError> {
    let chars: Vec<char> = input.chars().collect();
    let mut position = 0usize;
    let (functor, arguments) = parse_functor_and(&chars, input, &mut position, |position| {
        if starts_operand(&chars, *position) {
            parse_expression(&chars, input, position).map(EffectArgument::from)
        } else {
            parse_argument(&chars, input, position).map(EffectArgument::from)
        }
    })?;
    if position != chars.len() {
        return Err(TermParseError::new(input, position, "end of input"));
    }
    Ok(Effect::new(&functor, arguments)
        .expect("functor already validated non-empty by parse_identifier"))
}

fn starts_operand(chars: &[char], position: usize) -> bool {
    chars
        .get(position)
        .is_some_and(|&c| c == '?' || c == '-' || c.is_ascii_digit())
}

/// Leaves `position` at the first thing after the expression that is not whitespace.
fn parse_expression(
    chars: &[char],
    input: &str,
    position: &mut usize,
) -> Result<Expression, TermParseError> {
    let mut expression = Expression::of(parse_operand(chars, input, position)?);
    loop {
        skip_whitespace(chars, position);
        let sign = match chars.get(*position) {
            Some('+') => Sign::Plus,
            Some('-') => Sign::Minus,
            _ => return Ok(expression),
        };
        *position += 1;
        expression = expression.then(sign, parse_operand(chars, input, position)?);
    }
}

fn parse_operand(
    chars: &[char],
    input: &str,
    position: &mut usize,
) -> Result<Operand, TermParseError> {
    skip_whitespace(chars, position);
    if !starts_operand(chars, *position) {
        return Err(TermParseError::new(
            input,
            *position,
            "a variable or a number",
        ));
    }
    Ok(match parse_argument(chars, input, position)? {
        Term::Variable(variable) => variable.into(),
        Term::Constant(constant) => Number::from_constant(&constant)
            .expect("what starts like a number is one")
            .into(),
    })
}

fn parse_relation(
    chars: &[char],
    input: &str,
    position: &mut usize,
) -> Result<Relation, TermParseError> {
    let less = match chars.get(*position) {
        Some('<') => true,
        Some('>') => false,
        _ => {
            return Err(TermParseError::new(
                input,
                *position,
                "'+', '-', '<', '<=', '>' or '>='",
            ));
        }
    };
    *position += 1;
    let or_equal = chars.get(*position) == Some(&'=');
    if or_equal {
        *position += 1;
    }
    Ok(match (less, or_equal) {
        (true, false) => Relation::Less,
        (true, true) => Relation::AtMost,
        (false, false) => Relation::Greater,
        (false, true) => Relation::AtLeast,
    })
}

/// Parses `input` into a [`Fact`], variables allowed.
///
/// # Errors
///
/// Returns [`TermParseError`] if `input` does not match the grammar.
pub fn parse_fact(input: &str) -> Result<Fact, TermParseError> {
    let chars: Vec<char> = input.chars().collect();
    let mut position = 0usize;
    let (fact, _argument_positions) = parse_term_core(&chars, input, &mut position)?;
    skip_whitespace(&chars, &mut position);
    if position != chars.len() {
        return Err(TermParseError::new(input, position, "end of input"));
    }
    Ok(fact)
}

/// Parses `input` into a [`GroundFact`]. Fails with a position at the offending `?variable` when
/// the parsed fact is not ground.
///
/// # Errors
///
/// Returns [`TermParseError`] if `input` does not match the grammar, or parses to a non-ground
/// fact.
pub fn parse_ground_fact(input: &str) -> Result<GroundFact, TermParseError> {
    let chars: Vec<char> = input.chars().collect();
    let mut position = 0usize;
    let (fact, argument_positions) = parse_term_core(&chars, input, &mut position)?;
    skip_whitespace(&chars, &mut position);
    if position != chars.len() {
        return Err(TermParseError::new(input, position, "end of input"));
    }

    for (index, argument) in fact.args().iter().enumerate() {
        if let Term::Variable(variable) = argument {
            return Err(TermParseError::new(
                input,
                argument_positions[index],
                format!("a ground argument, found variable '?{}'", variable.name()),
            ));
        }
    }

    fact.to_ground()
        .ok_or_else(|| TermParseError::new(input, position, "a ground fact"))
}

fn parse_term_core(
    chars: &[char],
    input: &str,
    position: &mut usize,
) -> Result<(Fact, Vec<usize>), TermParseError> {
    let mut argument_positions = Vec::new();
    let (functor, arguments) = parse_functor_and(chars, input, position, |position| {
        argument_positions.push(*position);
        parse_argument(chars, input, position)
    })?;
    let fact = Fact::new(&functor, arguments)
        .expect("functor already validated non-empty by parse_identifier");
    Ok((fact, argument_positions))
}

/// A functor and its arguments, each read by `argument`, and the whitespace after them.
fn parse_functor_and<A>(
    chars: &[char],
    input: &str,
    position: &mut usize,
    mut argument: impl FnMut(&mut usize) -> Result<A, TermParseError>,
) -> Result<(String, Vec<A>), TermParseError> {
    skip_whitespace(chars, position);
    let functor = parse_identifier(chars, input, position, "a functor name")?;
    let mut arguments = Vec::new();

    if chars.get(*position) == Some(&'(') {
        *position += 1;
        loop {
            skip_whitespace(chars, position);
            arguments.push(argument(position)?);
            skip_whitespace(chars, position);
            match chars.get(*position) {
                Some(',') => *position += 1,
                Some(')') => {
                    *position += 1;
                    break;
                }
                _ => return Err(TermParseError::new(input, *position, "',' or ')'")),
            }
        }
    }

    skip_whitespace(chars, position);
    Ok((functor, arguments))
}

fn parse_argument(
    chars: &[char],
    input: &str,
    position: &mut usize,
) -> Result<Term, TermParseError> {
    if *position >= chars.len() {
        return Err(TermParseError::new(
            input,
            *position,
            "a variable or constant",
        ));
    }

    let current = chars[*position];

    if current == '?' {
        *position += 1;
        let name = parse_identifier(chars, input, position, "a variable name")?;
        return Ok(Term::Variable(
            Variable::new(&name).expect("variable name already validated non-empty"),
        ));
    }

    if current == '-' || current.is_ascii_digit() {
        return parse_number(chars, input, position);
    }

    if current.is_alphabetic() {
        let identifier = parse_identifier(chars, input, position, "a constant")?;

        if *position < chars.len() && chars[*position] == '(' {
            return Err(TermParseError::new(
                input,
                *position,
                "a flat argument (nested compound terms are not supported)",
            ));
        }

        return Ok(match identifier.as_str() {
            "true" => Term::Constant(Constant::from(true)),
            "false" => Term::Constant(Constant::from(false)),
            _ => Term::Constant(
                Constant::str(&identifier).expect("identifier already validated non-empty"),
            ),
        });
    }

    Err(TermParseError::new(
        input,
        *position,
        "a variable or constant",
    ))
}

fn parse_number(chars: &[char], input: &str, position: &mut usize) -> Result<Term, TermParseError> {
    let start = *position;
    if chars[*position] == '-' {
        *position += 1;
    }

    if *position >= chars.len() || !chars[*position].is_ascii_digit() {
        return Err(TermParseError::new(input, *position, "a digit"));
    }

    while *position < chars.len() && chars[*position].is_ascii_digit() {
        *position += 1;
    }

    let mut is_decimal = false;
    if *position < chars.len() && chars[*position] == '.' {
        is_decimal = true;
        *position += 1;

        if *position >= chars.len() || !chars[*position].is_ascii_digit() {
            return Err(TermParseError::new(
                input,
                *position,
                "a digit after the decimal point",
            ));
        }

        while *position < chars.len() && chars[*position].is_ascii_digit() {
            *position += 1;
        }
    }

    let text: String = chars[start..*position].iter().collect();

    if is_decimal {
        let value: f64 = text
            .parse()
            .map_err(|_| TermParseError::new(input, start, "a decimal number"))?;
        let constant = Constant::double(value)
            .map_err(|_| TermParseError::new(input, start, "a finite decimal number"))?;
        Ok(Term::Constant(constant))
    } else {
        let value: i64 = text
            .parse()
            .map_err(|_| TermParseError::new(input, start, "an integer in range"))?;
        Ok(Term::Constant(Constant::from(value)))
    }
}

fn parse_identifier(
    chars: &[char],
    input: &str,
    position: &mut usize,
    expected: &str,
) -> Result<String, TermParseError> {
    if *position >= chars.len() || !chars[*position].is_alphabetic() {
        return Err(TermParseError::new(input, *position, expected));
    }

    let start = *position;
    *position += 1;
    while *position < chars.len() && chars[*position].is_alphanumeric() {
        *position += 1;
    }

    Ok(chars[start..*position].iter().collect())
}

fn skip_whitespace(chars: &[char], position: &mut usize) {
    while *position < chars.len() && chars[*position].is_whitespace() {
        *position += 1;
    }
}

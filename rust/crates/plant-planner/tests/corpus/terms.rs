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
//! term tree. Ports `dotnet/tests/PlanT.ScenarioTests/TermParser.cs` line for line where the
//! grammar allows.

use plant_unification::{Constant, Fact, GroundFact, Term, Variable};

use super::error::TermParseError;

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
    skip_whitespace(chars, position);
    let functor = parse_identifier(chars, input, position, "a functor name")?;

    if *position >= chars.len() || chars[*position] != '(' {
        let fact = Fact::new(&functor, [])
            .expect("functor already validated non-empty by parse_identifier");
        return Ok((fact, Vec::new()));
    }

    *position += 1; // consume '('
    let mut arguments = Vec::new();
    let mut argument_positions = Vec::new();

    loop {
        skip_whitespace(chars, position);
        argument_positions.push(*position);
        arguments.push(parse_argument(chars, input, position)?);
        skip_whitespace(chars, position);

        if *position < chars.len() && chars[*position] == ',' {
            *position += 1;
            continue;
        }

        if *position < chars.len() && chars[*position] == ')' {
            *position += 1;
            break;
        }

        return Err(TermParseError::new(input, *position, "',' or ')'"));
    }

    let fact = Fact::new(&functor, arguments)
        .expect("functor already validated non-empty by parse_identifier");
    Ok((fact, argument_positions))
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

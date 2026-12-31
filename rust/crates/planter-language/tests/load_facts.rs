//! Loading fact clauses and terms: the `domain-language` spec's "A file is a sequence of
//! clauses", "Terms are flat and constants type themselves by shape", "Identifiers are ASCII",
//! "Quoted strings write any string constant", and "Fact clauses form the initial state".

use planter_fact_store::State;
use planter_language::{Document, LoadPhase, load};
use planter_unification::{Constant, GroundFact};

fn document(text: &str) -> Document {
    load(text).unwrap_or_else(|errors| panic!("{text:?} failed to load: {errors}"))
}

/// The single syntax error `text` reports, as (kind name, line, column).
fn syntax_error(text: &str) -> (&'static str, usize, usize) {
    let errors = match load(text) {
        Ok(document) => panic!("{text:?} loaded: {document:?}"),
        Err(errors) => errors,
    };
    assert_eq!(errors.phase(), LoadPhase::Syntax, "{errors}");
    assert_eq!(errors.errors().len(), 1, "{errors}");
    let error = &errors.errors()[0];
    (error.kind().name(), error.line(), error.column())
}

fn str(value: &str) -> Constant {
    Constant::str(value).unwrap()
}

fn double(value: f64) -> Constant {
    Constant::double(value).unwrap()
}

fn fact(functor: &str, args: impl IntoIterator<Item = Constant>) -> GroundFact {
    GroundFact::new(functor, args).unwrap()
}

fn state(facts: impl IntoIterator<Item = GroundFact>) -> State {
    State::from_facts(facts)
}

/// The arguments of the one fact in `text`.
fn only_fact_args(text: &str) -> Vec<Constant> {
    let document = document(text);
    let facts: Vec<&GroundFact> = document.state().facts().collect();
    assert_eq!(facts.len(), 1, "{text:?}");
    facts[0].args().to_vec()
}

// --- A file is a sequence of clauses ------------------------------------------------------------

#[test]
fn mixed_clauses_load_in_any_order() {
    let document = document(
        "?- hasFirewood.\nmature(oak3).\noperator Chop needs hasAxe adds hasFirewood.\naxeAvailable.\n",
    );
    assert_eq!(
        document.state(),
        &state([fact("mature", [str("oak3")]), fact("axeAvailable", [])])
    );
    assert_eq!(document.schemas().schemas().len(), 1);
    assert_eq!(document.goals().len(), 1);
}

#[test]
fn an_empty_text_or_only_whitespace_and_comments_is_the_empty_document() {
    for text in ["", "  \n\t\r\n", "// a comment\n\n// another, no line feed"] {
        let document = document(text);
        assert!(document.state().is_empty(), "{text:?}");
        assert!(document.schemas().schemas().is_empty(), "{text:?}");
        assert!(document.goals().is_empty(), "{text:?}");
    }
}

#[test]
fn layout_is_free() {
    let one_line = "operator ChopLog(?tree) cost 4 needs mature(?tree), hasAxe adds log(?tree).";
    let spread = "operator // keyword\nChopLog\n( ?tree ) // parameters\ncost\t4\nneeds mature (\n?tree\n) ,hasAxe\nadds log(?tree)\n.";
    assert_eq!(document(one_line), document(spread));
}

#[test]
fn a_missing_period_is_an_error_where_the_period_was_expected() {
    assert_eq!(
        syntax_error("mature(oak3)\naxeAvailable."),
        ("unexpectedToken", 2, 1)
    );
    assert_eq!(
        syntax_error("mature(oak3).\naxeAvailable\n"),
        ("unexpectedEndOfText", 3, 1)
    );
    assert_eq!(syntax_error("hasAxe"), ("unexpectedEndOfText", 1, 7));
}

// --- Terms are flat and constants type themselves by shape -------------------------------------

#[test]
fn constant_kinds() {
    assert_eq!(
        only_fact_args("reading(sensor1, 42, 4.5, true)."),
        [
            str("sensor1"),
            Constant::Long(42),
            double(4.5),
            Constant::Bool(true)
        ]
    );
    assert_eq!(only_fact_args("flag(false)."), [Constant::Bool(false)]);
}

#[test]
fn negative_and_exponent_numbers() {
    assert_eq!(
        only_fact_args("offset(-3, -4.5, 1E+17)."),
        [Constant::Long(-3), double(-4.5), double(1e17)]
    );
}

#[test]
fn an_integer_and_an_integral_double_are_different_constants() {
    let document = document("weight(log, 4.0).\nweight(log, 4).\n");
    assert_eq!(document.state().len(), 2);
    assert!(
        document
            .state()
            .contains(&fact("weight", [str("log"), double(4.0)]))
    );
    assert!(
        document
            .state()
            .contains(&fact("weight", [str("log"), Constant::Long(4)]))
    );
}

#[test]
fn negative_zero_is_the_double_zero() {
    assert_eq!(only_fact_args("level(-0.0)."), [double(0.0)]);
    assert_eq!(only_fact_args("level(-0)."), [Constant::Long(0)]);
}

#[test]
fn a_zero_argument_term_is_a_bare_functor() {
    assert_eq!(only_fact_args("axeAvailable."), []);
}

#[test]
fn empty_parentheses_are_rejected_at_the_closing_parenthesis() {
    assert_eq!(syntax_error("hasAxe()."), ("emptyArguments", 1, 8));
}

#[test]
fn a_nested_term_is_rejected_at_its_opening_parenthesis() {
    assert_eq!(syntax_error("f(g(x))."), ("nestedTerm", 1, 4));
    assert_eq!(
        syntax_error("holds(agent, item(axe))."),
        ("nestedTerm", 1, 18)
    );
    assert_eq!(syntax_error("f(1(x))."), ("nestedTerm", 1, 4));
}

#[test]
fn an_integer_out_of_range_is_rejected_at_the_literal() {
    assert_eq!(
        syntax_error("count(logs, 9223372036854775808)."),
        ("integerOutOfRange", 1, 13)
    );
}

#[test]
fn argument_lists_need_commas_and_a_closing_parenthesis() {
    assert_eq!(
        syntax_error("mature(oak3 birch7)."),
        ("unexpectedToken", 1, 13)
    );
    assert_eq!(syntax_error("at(agent,)."), ("unexpectedToken", 1, 10));
    assert_eq!(syntax_error("at(,agent)."), ("unexpectedToken", 1, 4));
    assert_eq!(syntax_error("at(agent"), ("unexpectedEndOfText", 1, 9));
}

// --- Identifiers are ASCII ----------------------------------------------------------------------

#[test]
fn an_underscore_in_a_name() {
    let document = document("fire_wood(log_1).");
    assert_eq!(
        document.state(),
        &state([fact("fire_wood", [str("log_1")])])
    );
}

#[test]
fn a_non_ascii_letter_in_a_name_is_rejected_at_that_character() {
    assert_eq!(syntax_error("café(open)."), ("unexpectedCharacter", 1, 4));
    assert_eq!(
        syntax_error("at(agent, lobbyé)."),
        ("unexpectedCharacter", 1, 16)
    );
}

// --- Quoted strings write any string constant --------------------------------------------------

#[test]
fn a_string_that_looks_like_a_number() {
    assert_eq!(
        only_fact_args("code(vault, \"0042\")."),
        [str("vault"), str("0042")]
    );
}

#[test]
fn a_string_with_a_space() {
    assert_eq!(
        only_fact_args("name(guard, \"Old Tom\")."),
        [str("guard"), str("Old Tom")]
    );
}

#[test]
fn quoted_and_bare_forms_agree() {
    let document = document("at(guard, lobby).\nat(guard, \"lobby\").\nat(\"guard\", \"lobby\").");
    assert_eq!(
        document.state(),
        &state([fact("at", [str("guard"), str("lobby")])])
    );
}

#[test]
fn escapes() {
    assert_eq!(
        only_fact_args(r#"said(guard, "say \"hi\" \\ bye")."#),
        [str("guard"), str(r#"say "hi" \ bye"#)]
    );
}

#[test]
fn the_line_feed_escape_denotes_a_line_feed() {
    assert_eq!(
        only_fact_args(r#"note(sign, "Keep out.\nNo chopping.")."#),
        [str("sign"), str("Keep out.\nNo chopping.")]
    );
}

#[test]
fn a_raw_tab_or_carriage_return_stays_in_the_string() {
    assert_eq!(
        only_fact_args("note(sign, \"a\tb\rc\")."),
        [str("sign"), str("a\tb\rc")]
    );
}

#[test]
fn a_line_break_inside_a_string_is_rejected_at_its_opening_quote() {
    // A `"` on a later line does not rescue the string.
    assert_eq!(
        syntax_error("note(sign, \"Keep out.\nNo chopping.\")."),
        ("unterminatedString", 1, 12)
    );
    // Nor does a line feed right after a backslash.
    assert_eq!(
        syntax_error("note(sign, \"Keep out.\\\nNo chopping.\")."),
        ("unterminatedString", 1, 12)
    );
}

#[test]
fn an_unterminated_string_is_rejected_at_its_opening_quote() {
    assert_eq!(
        syntax_error("axeAvailable.\nlabel(guard, \"Old Tom).\nready.\n"),
        ("unterminatedString", 2, 14)
    );
}

#[test]
fn an_unknown_escape_is_rejected_at_the_backslash() {
    assert_eq!(
        syntax_error(r#"note(sign, "Keep out\tNo chopping")."#),
        ("invalidEscape", 1, 21)
    );
    assert_eq!(
        syntax_error(r#"note(sign, "Keep out\rNo chopping")."#),
        ("invalidEscape", 1, 21)
    );
}

#[test]
fn a_blank_string_is_rejected_at_its_opening_quote() {
    assert_eq!(
        syntax_error("name(guard, \" \t \")."),
        ("blankString", 1, 13)
    );
    assert_eq!(syntax_error("name(guard, \"\")."), ("blankString", 1, 13));
    // The blank check runs after the escapes are read.
    assert_eq!(
        syntax_error(r#"name(guard, "\n")."#),
        ("blankString", 1, 13)
    );
}

// --- Fact clauses form the initial state --------------------------------------------------------

#[test]
fn facts_become_the_state() {
    let document = document("mature(oak3).\naxeAvailable.");
    assert_eq!(
        document.state(),
        &state([fact("mature", [str("oak3")]), fact("axeAvailable", [])])
    );
}

#[test]
fn a_variable_in_a_fact_is_rejected_at_the_variable() {
    assert_eq!(syntax_error("mature(?tree)."), ("nonGroundFact", 1, 8));
    // The first variable is reported.
    assert_eq!(syntax_error("at(a, ?x, ?y)."), ("nonGroundFact", 1, 7));
}

#[test]
fn a_fact_is_known_to_be_a_fact_only_at_its_period() {
    // An error before the period wins over the variable.
    assert_eq!(
        syntax_error("mature(?tree) ;"),
        ("unexpectedCharacter", 1, 15)
    );
    assert_eq!(
        syntax_error("mature(?tree)"),
        ("unexpectedEndOfText", 1, 14)
    );
    // The non-ground fact is reported at its period, before the next clause is lexed.
    assert_eq!(syntax_error("mature(?tree). ;"), ("nonGroundFact", 1, 8));
}

#[test]
fn a_repeated_fact_is_not_an_error() {
    let document = document("mature(oak3).\nmature(oak3).");
    assert_eq!(document.state(), &state([fact("mature", [str("oak3")])]));
}

#[test]
fn a_clause_cannot_start_with_punctuation_or_a_constant() {
    assert_eq!(syntax_error("(a)."), ("unexpectedToken", 1, 1));
    assert_eq!(syntax_error("42."), ("unexpectedToken", 1, 1));
    assert_eq!(syntax_error("\"a\"."), ("unexpectedToken", 1, 1));
    assert_eq!(syntax_error("?x."), ("unexpectedToken", 1, 1));
    assert_eq!(syntax_error("."), ("unexpectedToken", 1, 1));
}

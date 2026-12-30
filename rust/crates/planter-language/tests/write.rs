//! Writing documents: the `domain-language` spec's "Writing produces canonical text that loads
//! back equal", "Unwritable documents fail as values", and "Existing rendering is unchanged".

use std::sync::Arc;

use planter_fact_store::State;
use planter_language::{Document, NamedGoal, WriteErrorKind, load, write};
use planter_planner::{
    ActionCost, Comparison, Cost, Effect, Expression, Goal, Number, OperatorSchema, Relation,
    SchemaSet,
};
use planter_unification::{Constant, Fact, GroundFact, Renaming, Symbol, Term, Variable};

fn str(value: &str) -> Constant {
    Constant::str(value).unwrap()
}

fn double(value: f64) -> Constant {
    Constant::double(value).unwrap()
}

fn ground(functor: &str, args: impl IntoIterator<Item = Constant>) -> GroundFact {
    GroundFact::new(functor, args).unwrap()
}

fn var(name: &str) -> Term {
    Term::Variable(Variable::new(name).unwrap())
}

fn fact(functor: &str, args: impl IntoIterator<Item = Term>) -> Fact {
    Fact::new(functor, args).unwrap()
}

fn with_cost(schema: OperatorSchema, value: f64) -> OperatorSchema {
    schema.with_cost(ActionCost::Static(Cost::new(value).unwrap()))
}

fn document(
    facts: impl IntoIterator<Item = GroundFact>,
    schemas: impl IntoIterator<Item = OperatorSchema>,
    goals: impl IntoIterator<Item = NamedGoal>,
) -> Document {
    Document::new(
        State::from_facts(facts),
        SchemaSet::create(schemas).unwrap(),
        goals,
    )
    .unwrap()
}

fn facts_only(facts: impl IntoIterator<Item = GroundFact>) -> Document {
    document(facts, [], [])
}

fn written(document: &Document) -> String {
    write(document).unwrap_or_else(|error| panic!("writing failed: {error}"))
}

/// Writes `document`, checks the text loads back equal (with equal static costs) and writes
/// again to the same text, and returns the text.
fn round_trip(document: &Document) -> String {
    let text = written(document);
    let loaded = load(&text).unwrap_or_else(|errors| panic!("{text:?} failed to load: {errors}"));
    assert_eq!(&loaded, document, "{text:?}");
    for (a, b) in loaded
        .schemas()
        .schemas()
        .iter()
        .zip(document.schemas().schemas())
    {
        assert_eq!(static_cost(a), static_cost(b), "{text:?}");
    }
    assert_eq!(written(&loaded), text);
    text
}

fn static_cost(schema: &OperatorSchema) -> u64 {
    match schema.cost() {
        ActionCost::Static(cost) => cost.value().to_bits(),
        ActionCost::Computed(_) => panic!("host cost"),
    }
}

fn write_error(document: &Document) -> WriteErrorKind {
    match write(document) {
        Ok(text) => panic!("writing succeeded: {text:?}"),
        Err(error) => error.kind(),
    }
}

fn host_cost(schema: OperatorSchema) -> OperatorSchema {
    schema.with_cost(ActionCost::Computed(Arc::new(|_, _| Cost::ZERO)))
}

fn chop() -> OperatorSchema {
    OperatorSchema::new(
        "Chop",
        [Variable::new("tree").unwrap()],
        [fact("mature", [var("tree")])],
        [fact("log", [var("tree")])],
        [],
    )
    .unwrap()
}

// --- Writing produces canonical text that loads back equal -------------------------------------

#[test]
fn the_firewood_text_is_canonical_and_round_trips() {
    let text = "axeAvailable.\nmature(birch7).\nmature(oak3).\n\noperator GetAxe cost 2\n    needs axeAvailable\n    adds hasAxe.\n\noperator ChopLog(?tree) cost 4\n    needs mature(?tree), hasAxe\n    adds log(?tree), felled(?tree)\n    drops mature(?tree).\n\noperator MakeFirewood(?log)\n    needs log(?log)\n    adds hasFirewood.\n\n?- hasFirewood.\n";
    let loaded = load(text).unwrap();
    assert_eq!(round_trip(&loaded), text);
}

#[test]
fn strings_are_quoted_only_when_needed() {
    let text = round_trip(&facts_only([ground(
        "s",
        [str("lobby"), str("Old Tom"), str("0042"), str("true")],
    )]));
    assert_eq!(text, "s(lobby, \"Old Tom\", \"0042\", \"true\").\n");
}

#[test]
fn quotes_escape_quote_backslash_and_line_feed_only() {
    let text = round_trip(&facts_only([ground(
        "s",
        [
            str(r#"say "hi" \ bye"#),
            str("line\nbreak\ttab"),
            str("café 🌲"),
            str("_hidden"),
            str("x_1"),
            str("cost"),
        ],
    )]));
    assert_eq!(
        text,
        "s(\"say \\\"hi\\\" \\\\ bye\", \"line\\nbreak\ttab\", \"café 🌲\", \"_hidden\", x_1, \"cost\").\n"
    );
}

#[test]
fn an_integral_double_is_written_with_a_point_and_loads_back_a_double() {
    let text = round_trip(&facts_only([ground("weight", [double(4.0)])]));
    assert_eq!(text, "weight(4.0).\n");
    let loaded = load(&text).unwrap();
    assert!(loaded.state().contains(&ground("weight", [double(4.0)])));
    assert!(
        !loaded
            .state()
            .contains(&ground("weight", [Constant::Long(4)]))
    );
}

#[test]
fn doubles_use_the_canonical_rendering() {
    let cases = [
        (-2.0, "-2.0"),
        (-0.0, "0.0"),
        (0.0, "0.0"),
        (1e16, "10000000000000000.0"),
        (1e17, "1E+17"),
        (1.5e20, "1.5E+20"),
        (1e-5, "1E-05"),
        (-2.5e-7, "-2.5E-07"),
        (0.0001, "0.0001"),
        (0.1 + 0.2, "0.30000000000000004"),
        (f64::MAX, "1.7976931348623157E+308"),
        (5e-324, "5E-324"),
    ];
    for (value, expected) in cases {
        let text = round_trip(&facts_only([ground("d", [double(value)])]));
        assert_eq!(text, format!("d({expected}).\n"), "{value:?}");
    }
}

#[test]
fn integers_and_booleans() {
    let text = round_trip(&facts_only([ground(
        "n",
        [
            Constant::Long(-5),
            Constant::Long(i64::MIN),
            Constant::Long(i64::MAX),
            Constant::Bool(false),
            Constant::Bool(true),
        ],
    )]));
    assert_eq!(
        text,
        "n(-5, -9223372036854775808, 9223372036854775807, false, true).\n"
    );
}

#[test]
fn facts_are_written_in_canonical_condition_order() {
    let text = round_trip(&facts_only([
        ground("k", [Constant::Bool(true)]),
        ground("k", [double(0.5)]),
        ground("k", [Constant::Long(20)]),
        ground("hasAxe", [str("guard")]),
        ground("k", [str("zzz")]),
        ground("k", [Constant::Long(3)]),
        ground("hasAxe", []),
        ground("k", [str("Apple")]),
        ground("Zed", []),
        ground("s", [str("🌲")]),
        ground("s", [str("ｚ")]),
    ]));
    assert_eq!(
        text,
        "Zed.\nhasAxe.\nhasAxe(guard).\nk(Apple).\nk(zzz).\nk(3).\nk(20).\nk(0.5).\nk(true).\ns(\"ｚ\").\ns(\"🌲\").\n"
    );
}

#[test]
fn writing_is_stable() {
    let source = "?-hasFirewood .\noperator ChopLog(?tree) drops mature(?tree) adds log(?tree) needs mature(?tree) cost 4.\nat(agent,camp).";
    let first = written(&load(source).unwrap());
    let second = written(&load(&first).unwrap());
    assert_eq!(first, second);
}

#[test]
fn the_default_cost_is_omitted_and_other_costs_are_written() {
    let rest = || OperatorSchema::new("Rest", [], [], [fact("rested", [])], []).unwrap();
    let nap = || OperatorSchema::new("Nap", [], [], [fact("rested", [])], []).unwrap();
    let text = round_trip(&document([], [rest(), with_cost(nap(), 0.0)], []));
    assert_eq!(
        text,
        "operator Rest\n    adds rested.\n\noperator Nap cost 0\n    adds rested.\n"
    );
    for (cost, expected) in [(2.5, " cost 2.5"), (1e17, " cost 1E+17"), (4.0, " cost 4")] {
        let text = round_trip(&document([], [with_cost(rest(), cost)], []));
        assert_eq!(text, format!("operator Rest{expected}\n    adds rested.\n"));
    }
}

#[test]
fn the_canonical_layout() {
    let walk = OperatorSchema::new(
        "Walk",
        [Variable::new("from").unwrap(), Variable::new("to").unwrap()],
        [
            fact("at", [var("from")]),
            fact("path", [var("from"), var("to")]),
        ],
        [fact("at", [var("to")])],
        [fact("at", [var("from")])],
    )
    .unwrap();
    let wait = OperatorSchema::new("Wait", [], [], [], []).unwrap();
    let text = round_trip(&document(
        [
            ground("at", [str("camp")]),
            ground("path", [str("camp"), str("lobby")]),
        ],
        [with_cost(walk, 3.0), wait],
        [
            NamedGoal::named(
                Symbol::new("home").unwrap(),
                Goal::of([
                    fact("at", [Term::Constant(str("lobby"))]),
                    fact("log", [var("any")]),
                ]),
            ),
            NamedGoal::named(Symbol::new("idle").unwrap(), Goal::of([])),
        ],
    ));
    assert_eq!(
        text,
        "at(camp).\npath(camp, lobby).\n\noperator Walk(?from, ?to) cost 3\n    needs at(?from), path(?from, ?to)\n    adds at(?to)\n    drops at(?from).\n\noperator Wait.\n\nhome ?- at(lobby), log(?any).\nidle ?- .\n"
    );
}

#[test]
fn an_anonymous_and_an_empty_goal() {
    let text = round_trip(&document([], [], [NamedGoal::anonymous(Goal::of([]))]));
    assert_eq!(text, "?- .\n");
    let text = round_trip(&document(
        [],
        [],
        [NamedGoal::anonymous(Goal::of([fact("hasFirewood", [])]))],
    ));
    assert_eq!(text, "?- hasFirewood.\n");
}

#[test]
fn an_empty_document_writes_the_empty_text() {
    assert_eq!(round_trip(&document([], [], [])), "");
}

#[test]
fn an_empty_group_is_omitted_with_its_separator() {
    let goal = || NamedGoal::anonymous(Goal::of([fact("ready", [])]));
    assert_eq!(
        round_trip(&document([ground("ready", [])], [], [goal()])),
        "ready.\n\n?- ready.\n"
    );
    assert_eq!(
        round_trip(&document(
            [],
            [OperatorSchema::new("Wait", [], [], [], []).unwrap()],
            [goal()]
        )),
        "operator Wait.\n\n?- ready.\n"
    );
}

// --- Unwritable documents fail as values --------------------------------------------------------

#[test]
fn a_functor_with_a_space_is_unwritable() {
    let error = write(&facts_only([ground("has axe", [])])).unwrap_err();
    assert_eq!(error.kind(), WriteErrorKind::UnwritableName);
    assert!(error.message().contains("has axe"), "{}", error.message());
}

#[test]
fn a_reserved_or_non_ascii_functor_is_unwritable() {
    assert_eq!(
        write_error(&facts_only([ground("cost", [str("axe")])])),
        WriteErrorKind::UnwritableName
    );
    assert_eq!(
        write_error(&facts_only([ground("café", [])])),
        WriteErrorKind::UnwritableName
    );
    assert_eq!(
        write_error(&facts_only([ground("_x", [])])),
        WriteErrorKind::UnwritableName
    );
}

#[test]
fn an_unwritable_operator_name_or_goal_name() {
    let schema = OperatorSchema::new("Chop Log", [], [], [fact("log", [])], []).unwrap();
    assert_eq!(
        write_error(&document([], [schema], [])),
        WriteErrorKind::UnwritableName
    );
    let goal = NamedGoal::named(Symbol::new("go home").unwrap(), Goal::of([]));
    assert_eq!(
        write_error(&document([], [], [goal])),
        WriteErrorKind::UnwritableName
    );
    let goal = NamedGoal::named(Symbol::new("needs").unwrap(), Goal::of([]));
    assert_eq!(
        write_error(&document([], [], [goal])),
        WriteErrorKind::UnwritableName
    );
}

#[test]
fn a_host_cost_function_is_unwritable() {
    let error = write(&document([], [host_cost(chop())], [])).unwrap_err();
    assert_eq!(error.kind(), WriteErrorKind::UnwritableCost);
    assert!(error.message().contains("Chop"), "{}", error.message());
}

#[test]
fn a_renamed_variable_is_unwritable() {
    let mut renaming = Renaming::fresh();
    let renamed = Term::Variable(renaming.rename(&Variable::new("any").unwrap()));
    let goal = NamedGoal::anonymous(Goal::of([fact("log", [renamed])]));
    assert_eq!(
        write_error(&document([], [], [goal])),
        WriteErrorKind::UnwritableVariable
    );
}

#[test]
fn a_variable_named_by_a_reserved_word_or_a_non_identifier_is_unwritable() {
    for name in ["cost", "true", "two words", "1st"] {
        let goal = NamedGoal::anonymous(Goal::of([fact("log", [var(name)])]));
        assert_eq!(
            write_error(&document([], [], [goal])),
            WriteErrorKind::UnwritableVariable,
            "{name:?}"
        );
    }
}

#[test]
fn the_first_failure_in_writing_order_is_reported() {
    // Facts come before operators.
    assert_eq!(
        write_error(&document([ground("has axe", [])], [host_cost(chop())], [])),
        WriteErrorKind::UnwritableName
    );
    // An operator's parameters come before its cost.
    let renamed = host_cost(chop()).standardize_apart();
    assert_eq!(
        write_error(&document([], [renamed], [])),
        WriteErrorKind::UnwritableVariable
    );
    // Its cost comes before its sections.
    let schema =
        host_cost(OperatorSchema::new("Chop", [], [fact("bad name", [])], [], []).unwrap());
    assert_eq!(
        write_error(&document([], [schema], [])),
        WriteErrorKind::UnwritableCost
    );
    // Operators come before goals.
    let goal = NamedGoal::named(Symbol::new("go home").unwrap(), Goal::of([]));
    assert_eq!(
        write_error(&document([], [host_cost(chop())], [goal])),
        WriteErrorKind::UnwritableCost
    );
    // A goal's name comes before its conditions.
    let goal = NamedGoal::named(
        Symbol::new("go home").unwrap(),
        Goal::of([fact("log", [var("cost")])]),
    );
    assert_eq!(
        write_error(&document([], [], [goal])),
        WriteErrorKind::UnwritableName
    );
}

#[test]
fn every_string_constant_has_a_written_form_and_blank_ones_cannot_be_built() {
    // `Constant::str` rejects every value the language calls blank, so the writer has no error
    // kind for one.
    for value in ["", " ", "\u{A0}", "\u{3000}\t", "\u{2028}\u{85}", "\n"] {
        assert!(Constant::str(value).is_err(), "{value:?}");
    }
    // A line feed is written as `\n` so the string closes on its line; a tab and a carriage
    // return are written as themselves.
    let mixed = ground("note", [str("Keep out.\nNo \"chopping\" \\ \t\r.")]);
    let text = round_trip(&facts_only([mixed]));
    assert_eq!(
        text,
        "note(\"Keep out.\\nNo \\\"chopping\\\" \\\\ \t\r.\").\n"
    );
    let two_lines = ground("note", [str("a\n\nb")]);
    assert_eq!(
        round_trip(&facts_only([two_lines])),
        "note(\"a\\n\\nb\").\n"
    );
    // A string that only looks blank is not: it is written quoted and loads back.
    let zero_width = ground("label", [str("\u{200B}")]);
    assert_eq!(
        round_trip(&facts_only([zero_width])),
        "label(\"\u{200B}\").\n"
    );
}

#[test]
fn comparisons_follow_the_terms_and_nothing_is_simplified() {
    let variable = |name| Expression::of(Variable::new(name).unwrap());
    let health = fact("hp", [var("e"), var("h")]);
    let left = variable("h").minus(2).minus(Number::double(1.0).unwrap());
    let shoot = OperatorSchema::new(
        "Shoot",
        [Variable::new("e").unwrap()],
        [health.clone(), fact("ammo", [var("a")])],
        [],
        [health.clone()],
    )
    .unwrap()
    .with_comparisons([
        Comparison::new(variable("a"), Relation::AtLeast, Expression::of(1)),
        Comparison::new(Expression::of(-3), Relation::Less, variable("h").plus(-1)),
    ])
    .with_add_list([
        fact("noisy", []).into(),
        Effect::new("hp", [var("e").into(), left.into()]).unwrap(),
    ]);
    let goal = Goal::with_comparisons(
        [health],
        [Comparison::new(
            variable("h"),
            Relation::AtMost,
            Expression::of(0),
        )],
    )
    .unwrap();

    let text = written(&document([], [shoot], [NamedGoal::anonymous(goal)]));

    assert_eq!(
        text,
        "operator Shoot(?e)\n    \
             needs hp(?e, ?h), ammo(?a), ?a >= 1, -3 < ?h + -1\n    \
             adds noisy, hp(?e, ?h - 2 - 1.0)\n    \
             drops hp(?e, ?h).\n\n\
         ?- hp(?e, ?h), ?h <= 0.\n"
    );
}

#[test]
fn write_error_kinds_round_trip_through_their_names() {
    for kind in WriteErrorKind::ALL {
        assert_eq!(WriteErrorKind::from_name(kind.name()), Some(kind));
    }
    let names: Vec<&str> = WriteErrorKind::ALL
        .into_iter()
        .map(WriteErrorKind::name)
        .collect();
    assert_eq!(
        names,
        ["unwritableName", "unwritableVariable", "unwritableCost"]
    );
}

// --- Existing rendering is unchanged ------------------------------------------------------------

#[test]
fn the_display_form_never_quotes_while_the_writer_does() {
    let step = ground("Unlock", [str("vault"), str("0042")]);
    assert_eq!(step.to_string(), "Unlock(vault, 0042)");
    assert_eq!(written(&facts_only([step])), "Unlock(vault, \"0042\").\n");
}

//! Property tests for the language (`docs/designs/language.md`; the `domain-language` design's
//! "Rust adds a property test that loading never panics and that write-then-load is the
//! identity over generated documents").
//!
//! - Loading any string returns a document or errors and never panics, and the errors obey their
//!   policy: a syntax failure holds one error, a semantic failure is sorted and de-duplicated.
//! - Every loaded document writes, and its text loads back to an equal document.
//! - Over generated writable documents, write-then-load is the identity (with equal static
//!   costs), and writing the loaded document again gives the same text.

use planter_fact_store::State;
use planter_language::{Document, LoadPhase, NamedGoal, RESERVED_WORDS, load, write};
use planter_planner::{
    ActionCost, Comparison, Cost, Effect, EffectArgument, Expression, Goal, Limit, Number, Operand,
    OperatorSchema, Relation, SchemaSet, Sign,
};
use planter_unification::{Constant, Fact, GroundFact, Symbol, Term, Variable};
use proptest::prelude::*;

// --- Arbitrary text -------------------------------------------------------------------------------

/// Fragments that reach deep into the lexer and parser when strung together, including every
/// lexical edge the design names.
const FRAGMENTS: &[&str] = &[
    "operator",
    "cost",
    "needs",
    "adds",
    "drops",
    "limit",
    "limit 1 per ?x a(?x)",
    "limit 2 a(?x), B_1(?x)",
    "per",
    "true",
    "false",
    "?-",
    "?x",
    "?cost",
    "?",
    "-",
    ":-",
    ":",
    "//",
    "/",
    "(",
    ")",
    ",",
    ".",
    "\"",
    "\\",
    "\\\"",
    "\"a b\"",
    "\"\"",
    "a",
    "B_1",
    "mature",
    "Chop",
    "0",
    "4",
    "4.",
    "4.5",
    "1E5",
    "1e",
    "2E+",
    "-3",
    "007",
    "3rd",
    "9223372036854775808",
    "-9223372036854775808",
    "1E309",
    "1E-400",
    "+",
    "<",
    "<=",
    ">",
    ">=",
    "=",
    "?x-1",
    "operator S needs a(?x), ?x>=1 adds a(?x -1+2.5)",
    "?- a(?x), ?x < 4",
    " ",
    "\n",
    "\r",
    "\t",
    "\u{FEFF}",
    "é",
    "🌲",
    "\u{A0}",
    ";",
    "_",
];

fn fragment_text() -> impl Strategy<Value = String> {
    prop::collection::vec(prop::sample::select(FRAGMENTS), 0..48).prop_map(|parts| parts.concat())
}

fn check_load(text: &str) -> Result<(), TestCaseError> {
    match load(text) {
        Ok(document) => {
            let written = write(&document);
            prop_assert!(
                written.is_ok(),
                "a loaded document failed to write: {written:?}"
            );
            let written = written.unwrap_or_default();
            let reloaded = load(&written);
            prop_assert!(reloaded.is_ok(), "{written:?} failed to load: {reloaded:?}");
            if let Ok(reloaded) = reloaded {
                prop_assert_eq!(&reloaded, &document);
                prop_assert_eq!(costs(&reloaded), costs(&document));
            }
        }
        Err(errors) => {
            prop_assert!(!errors.errors().is_empty());
            for error in &errors {
                prop_assert!(error.line() >= 1 && error.column() >= 1);
                prop_assert_eq!(error.kind().phase(), errors.phase());
            }
            if errors.phase() == LoadPhase::Syntax {
                prop_assert_eq!(errors.errors().len(), 1);
            }
            let keys: Vec<_> = errors
                .iter()
                .map(|error| (error.line(), error.column(), error.kind().name()))
                .collect();
            prop_assert!(
                keys.windows(2).all(|pair| pair[0] < pair[1]),
                "errors not sorted and de-duplicated: {keys:?}"
            );
        }
    }
    Ok(())
}

proptest! {
    #[test]
    fn loading_any_string_never_panics(text in any::<String>()) {
        check_load(&text)?;
    }

    #[test]
    fn loading_any_string_of_language_fragments_never_panics(text in fragment_text()) {
        check_load(&text)?;
    }
}

// --- Generated writable documents ------------------------------------------------------------

fn is_reserved(word: &str) -> bool {
    RESERVED_WORDS.contains(&word)
}

fn identifier() -> impl Strategy<Value = String> {
    "[a-zA-Z][a-zA-Z0-9_]{0,5}".prop_filter("not a reserved word", |word| !is_reserved(word))
}

fn string_constant() -> impl Strategy<Value = Constant> {
    prop_oneof![
        identifier(),
        prop::sample::select(RESERVED_WORDS.as_slice()).prop_map(ToString::to_string),
        any::<String>(),
        "[ \"\\\\a\n\r\t]{1,6}",
        // Strings with line feeds beside other text: each is written with `\n` and loads back.
        "[a-z \n\"\\\\]{0,4}\n[a-z \n\"\\\\]{0,4}",
    ]
    .prop_filter_map("a string constant is never blank", |value| {
        Constant::str(&value).ok()
    })
}

fn double_constant() -> impl Strategy<Value = Constant> {
    prop_oneof![
        any::<f64>(),
        prop::sample::select(vec![
            0.0,
            -0.0,
            4.0,
            -2.0,
            0.1,
            1e16,
            1e17,
            1e-5,
            0.0001,
            5e-324,
            f64::MAX,
            f64::MIN_POSITIVE,
        ]),
    ]
    .prop_filter_map("a double constant is finite", |value| {
        Constant::double(value).ok()
    })
}

fn constant() -> impl Strategy<Value = Constant> {
    prop_oneof![
        string_constant(),
        any::<i64>().prop_map(Constant::Long),
        double_constant(),
        any::<bool>().prop_map(Constant::Bool),
    ]
}

/// A term's argument before variables are resolved: an index into the variables in scope, or a
/// constant.
#[derive(Clone, Debug)]
enum RawArg {
    Var(usize),
    Const(Constant),
}

#[derive(Clone, Debug)]
struct RawTerm {
    functor: String,
    args: Vec<RawArg>,
}

fn raw_term() -> impl Strategy<Value = RawTerm> {
    let arg = prop_oneof![
        (0..8_usize).prop_map(RawArg::Var),
        constant().prop_map(RawArg::Const),
    ];
    (identifier(), prop::collection::vec(arg, 0..4))
        .prop_map(|(functor, args)| RawTerm { functor, args })
}

/// An expression before variables are resolved: each operand with the sign before it, which the
/// first one does not use.
type RawExpression = Vec<(Sign, RawArg)>;

fn raw_expression() -> impl Strategy<Value = RawExpression> {
    let operand = prop_oneof![
        (0..8_usize).prop_map(RawArg::Var),
        (-9..10_i64).prop_map(|value| RawArg::Const(Constant::Long(value))),
        any::<i64>().prop_map(|value| RawArg::Const(Constant::Long(value))),
        double_constant().prop_map(RawArg::Const),
    ];
    let sign = prop::sample::select(&[Sign::Plus, Sign::Minus][..]);
    prop::collection::vec((sign, operand), 1..4)
}

type RawComparison = (RawExpression, Relation, RawExpression);

fn raw_comparisons() -> impl Strategy<Value = Vec<RawComparison>> {
    let relation = prop::sample::select(
        &[
            Relation::Less,
            Relation::AtMost,
            Relation::Greater,
            Relation::AtLeast,
        ][..],
    );
    prop::collection::vec((raw_expression(), relation, raw_expression()), 0..3)
}

#[derive(Clone, Debug)]
struct RawOperator {
    comparisons: Vec<RawComparison>,
    sums: Vec<(RawTerm, RawExpression)>,
    name: String,
    parameters: Vec<String>,
    extra_variables: Vec<String>,
    needs: Vec<RawTerm>,
    adds: Vec<RawTerm>,
    drops: Vec<RawTerm>,
    cost: f64,
}

fn cost_value() -> impl Strategy<Value = f64> {
    prop_oneof![
        Just(1.0),
        Just(0.0),
        0.0..1.0e6_f64,
        (0..1_000_u32).prop_map(f64::from),
        any::<f64>().prop_map(f64::abs),
    ]
    .prop_filter("a cost is finite", |value| value.is_finite())
}

fn raw_operator() -> impl Strategy<Value = RawOperator> {
    (
        identifier(),
        prop::collection::btree_set(identifier(), 0..3),
        prop::collection::btree_set(identifier(), 0..2),
        prop::collection::vec(raw_term(), 0..3),
        prop::collection::vec(raw_term(), 0..3),
        prop::collection::vec(raw_term(), 0..3),
        cost_value(),
        raw_comparisons(),
        prop::collection::vec((raw_term(), raw_expression()), 0..3),
    )
        .prop_map(
            |(name, parameters, extra, needs, adds, drops, cost, comparisons, sums)| RawOperator {
                comparisons,
                sums,
                name,
                // Distinct prefixes keep parameters and extra variables apart. The underscore keeps
                // a prefixed name from being a reserved word: `p` and `er` would make `per`.
                parameters: parameters.into_iter().map(|p| format!("p_{p}")).collect(),
                extra_variables: extra.into_iter().map(|x| format!("x_{x}")).collect(),
                needs,
                adds,
                drops,
                cost,
            },
        )
}

fn var(name: &str) -> Variable {
    Variable::new(name).unwrap()
}

/// Resolves a raw term against the variables in scope; with none in scope a variable index
/// becomes an integer constant.
fn resolve(term: &RawTerm, scope: &[String]) -> Fact {
    let args = term.args.iter().map(|arg| match arg {
        RawArg::Var(index) if !scope.is_empty() => Term::Variable(var(&scope[index % scope.len()])),
        RawArg::Var(index) => Term::Constant(Constant::Long(i64::try_from(*index).unwrap_or(0))),
        RawArg::Const(constant) => Term::Constant(constant.clone()),
    });
    Fact::new(&term.functor, args).unwrap()
}

/// Resolves a raw expression as [`resolve`] does a term.
fn resolve_expression(raw: &RawExpression, scope: &[String]) -> Expression {
    let mut operands = raw.iter().map(|(sign, arg)| {
        let operand = match arg {
            RawArg::Var(index) if !scope.is_empty() => {
                Operand::Variable(var(&scope[index % scope.len()]))
            }
            RawArg::Var(index) => Operand::from(i64::try_from(*index).unwrap_or(0)),
            RawArg::Const(constant) => Operand::Number(Number::from_constant(constant).unwrap()),
        };
        (*sign, operand)
    });
    let (_, first) = operands.next().unwrap();
    operands.fold(Expression::of(first), |sum, (sign, operand)| {
        sum.then(sign, operand)
    })
}

fn resolve_comparisons(raw: &[RawComparison], scope: &[String]) -> Vec<Comparison> {
    raw.iter()
        .map(|(left, relation, right)| {
            Comparison::new(
                resolve_expression(left, scope),
                *relation,
                resolve_expression(right, scope),
            )
        })
        .collect()
}

fn variables_of(facts: &[Fact]) -> Vec<String> {
    let mut names: Vec<String> = Vec::new();
    for fact in facts {
        for arg in fact.args() {
            if let Term::Variable(variable) = arg {
                if !names.iter().any(|name| name == variable.name()) {
                    names.push(variable.name().to_string());
                }
            }
        }
    }
    names
}

/// Builds a schema that registers by construction: every parameter appears in a precondition
/// (so it is used and bindable), and every effect variable is a parameter or appears in a
/// precondition (so it is bound). `index` keeps every name, and so every signature, distinct.
fn operator(raw: &RawOperator, index: usize) -> OperatorSchema {
    let need_scope: Vec<String> = raw
        .parameters
        .iter()
        .chain(&raw.extra_variables)
        .cloned()
        .collect();
    let mut needs: Vec<Fact> = raw
        .needs
        .iter()
        .map(|term| resolve(term, &need_scope))
        .collect();
    let covered = variables_of(&needs);
    if raw.parameters.iter().any(|p| !covered.contains(p)) {
        needs.push(
            Fact::new(
                "bind",
                raw.parameters.iter().map(|p| Term::Variable(var(p))),
            )
            .unwrap(),
        );
    }
    let mut effect_scope = raw.parameters.clone();
    for name in variables_of(&needs) {
        if !effect_scope.contains(&name) {
            effect_scope.push(name);
        }
    }
    // Every variable in scope is in a precondition, so comparisons and sums may use all of them.
    let comparisons = resolve_comparisons(&raw.comparisons, &effect_scope);
    let plain = raw
        .adds
        .iter()
        .map(|term| Effect::from(resolve(term, &effect_scope)));
    let sums = raw.sums.iter().map(|(term, sum)| {
        let term = resolve(term, &effect_scope);
        let args = term.args().iter().cloned().map(EffectArgument::from);
        let sum = EffectArgument::from(resolve_expression(sum, &effect_scope));
        Effect::new(term.functor(), std::iter::once(sum).chain(args)).unwrap()
    });
    let adds: Vec<Effect> = plain.chain(sums).collect();
    let drops: Vec<Fact> = raw
        .drops
        .iter()
        .map(|term| resolve(term, &effect_scope))
        .collect();
    OperatorSchema::new(
        &format!("Op{index}_{}", raw.name),
        raw.parameters.iter().map(|p| var(p)),
        needs,
        [],
        drops,
    )
    .unwrap()
    .with_comparisons(comparisons)
    .with_add_list(adds)
    .with_cost(ActionCost::Static(Cost::new(raw.cost).unwrap()))
}

#[derive(Clone, Debug)]
struct RawLimit {
    count: u32,
    key: Vec<String>,
    patterns: Vec<RawTerm>,
}

fn raw_limit() -> impl Strategy<Value = RawLimit> {
    (
        prop_oneof![1..4_u32, Just(Limit::MAX_COUNT)],
        prop::collection::btree_set(identifier(), 0..3),
        prop::collection::vec(raw_term(), 1..4),
    )
        .prop_map(|(count, key, patterns)| RawLimit {
            count,
            key: key.into_iter().map(|k| format!("k_{k}")).collect(),
            patterns,
        })
}

/// Builds a limit that registers by construction: every pattern holds the whole key, and any other
/// variable is one pattern's own.
fn limit(raw: &RawLimit) -> Limit {
    let patterns = raw.patterns.iter().enumerate().map(|(index, term)| {
        let own: Vec<String> = (0..3).map(|n| format!("v{index}_{n}")).collect();
        let resolved = resolve(term, &own);
        let mut args: Vec<Term> = raw.key.iter().map(|k| Term::Variable(var(k))).collect();
        // The key written in either order, so that the written order is the pattern's.
        if raw.count % 2 == 0 {
            args.reverse();
        }
        args.extend(resolved.args().iter().cloned());
        Fact::new(resolved.functor(), args).unwrap()
    });
    Limit::new(
        raw.count,
        raw.key.iter().map(|k| var(k)),
        patterns.collect::<Vec<_>>(),
    )
}

#[derive(Clone, Debug)]
struct RawGoal {
    name: String,
    variables: Vec<String>,
    conditions: Vec<RawTerm>,
    comparisons: Vec<RawComparison>,
}

fn raw_goal() -> impl Strategy<Value = RawGoal> {
    (
        identifier(),
        prop::collection::vec(identifier(), 0..3),
        prop::collection::vec(raw_term(), 0..3),
        raw_comparisons(),
    )
        .prop_map(|(name, variables, conditions, comparisons)| RawGoal {
            name,
            variables,
            conditions,
            comparisons,
        })
}

#[derive(Clone, Debug)]
struct RawDocument {
    facts: Vec<(String, Vec<Constant>)>,
    limits: Vec<RawLimit>,
    operators: Vec<RawOperator>,
    goals: Vec<RawGoal>,
    single_goal_anonymous: bool,
}

fn raw_document() -> impl Strategy<Value = RawDocument> {
    (
        prop::collection::vec(
            (identifier(), prop::collection::vec(constant(), 0..4)),
            0..6,
        ),
        prop::collection::vec(raw_limit(), 0..3),
        prop::collection::vec(raw_operator(), 0..4),
        prop::collection::vec(raw_goal(), 0..4),
        any::<bool>(),
    )
        .prop_map(
            |(facts, limits, operators, goals, single_goal_anonymous)| RawDocument {
                facts,
                limits,
                operators,
                goals,
                single_goal_anonymous,
            },
        )
}

fn document(raw: &RawDocument) -> Document {
    let facts = raw
        .facts
        .iter()
        .map(|(functor, args)| GroundFact::new(functor, args.iter().cloned()).unwrap());
    let schemas = SchemaSet::create_with_limits(
        raw.operators
            .iter()
            .enumerate()
            .map(|(index, raw)| operator(raw, index)),
        raw.limits.iter().map(limit),
    )
    .unwrap_or_else(|errors| panic!("the generator built an unregistrable schema: {errors}"));
    let anonymous = raw.goals.len() == 1 && raw.single_goal_anonymous;
    let goals = raw.goals.iter().enumerate().map(|(index, goal)| {
        let terms: Vec<Fact> = goal
            .conditions
            .iter()
            .map(|term| resolve(term, &goal.variables))
            .collect();
        let comparisons = resolve_comparisons(&goal.comparisons, &variables_of(&terms));
        let conditions = Goal::with_comparisons(terms, comparisons).unwrap();
        if anonymous {
            NamedGoal::anonymous(conditions)
        } else {
            let name = Symbol::new(&format!("g{index}_{}", goal.name)).unwrap();
            NamedGoal::named(name, conditions)
        }
    });
    Document::new(State::from_facts(facts), schemas, goals).unwrap()
}

/// Each operator's static cost, bit for bit (operator schema equality excludes the cost).
fn costs(document: &Document) -> Vec<Option<u64>> {
    document
        .schemas()
        .schemas()
        .iter()
        .map(|schema| match schema.cost() {
            ActionCost::Static(cost) => Some(cost.value().to_bits()),
            ActionCost::Computed(_) => None,
        })
        .collect()
}

proptest! {
    #[test]
    fn write_then_load_is_the_identity(raw in raw_document()) {
        let document = document(&raw);
        let text = write(&document);
        prop_assert!(text.is_ok(), "a writable document failed to write: {text:?}");
        let text = text.unwrap_or_default();
        let loaded = load(&text);
        prop_assert!(loaded.is_ok(), "{text:?} failed to load: {loaded:?}");
        if let Ok(loaded) = loaded {
            prop_assert_eq!(&loaded, &document, "text: {:?}", text);
            prop_assert_eq!(costs(&loaded), costs(&document));
            prop_assert_eq!(write(&loaded).ok(), Some(text));
        }
    }
}

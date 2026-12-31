//! The search-trace fixtures (`fixtures/search-trace/README.md`): loading a case, encoding the
//! events of a real search, and comparing the two.
//!
//! Shared by `search_trace.rs`, which runs the fixtures, and `search_observer.rs`, which borrows
//! the variable numbering. Both must also declare the `corpus` module.
#![allow(dead_code)] // each test target uses a different part of this module.

use std::collections::BTreeMap;
use std::path::Path;
use std::sync::{Arc, Mutex};

use planter_fact_store::CandidateOrdering;
use planter_planner::{
    PlannerOptions, RejectionReason, SearchCandidate, SearchEvent, SearchMove, plan,
};
use planter_unification::{Fact, GroundFact, Term};
use serde::Deserialize;
use serde_json::{Map, Value, json};

use crate::corpus::backward::with_settings;
use crate::corpus::files::collect_scenario_files;
use crate::corpus::model::{OptionsDto, Scenario};
use crate::corpus::ordering::compare_canonical;
use crate::corpus::validate::{apply_options, load_scenario_file};

/// An event in the fixture's JSON encoding.
pub type EncodedEvent = Map<String, Value>;

/// One fixture file. Serde rejects unknown fields here and in `options`; an unknown field in an
/// event is caught by the exact comparison.
#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields, rename_all = "camelCase")]
pub struct TraceCase {
    pub scenario: String,
    pub description: String,
    pub options: Option<OptionsDto>,
    pub events: Vec<EncodedEvent>,
}

/// Parses one fixture. `name` is only for the message.
///
/// # Errors
///
/// Returns a message naming the fixture when its JSON does not have the documented shape.
pub fn parse_case(name: &str, json: &str) -> Result<TraceCase, String> {
    serde_json::from_str(json).map_err(|error| format!("{name}: {error}"))
}

/// Loads every `*.json` file in `directory`, in name order.
///
/// # Errors
///
/// Returns a message when the directory cannot be read, holds no cases, or holds a malformed one.
pub fn load_cases(directory: &Path) -> Result<Vec<(String, TraceCase)>, String> {
    let describe = |error: std::io::Error| format!("{}: {error}", directory.display());
    let mut cases = Vec::new();
    for entry in std::fs::read_dir(directory).map_err(describe)? {
        let path = entry.map_err(describe)?.path();
        if path
            .extension()
            .is_some_and(|extension| extension == "json")
        {
            let name = path
                .file_name()
                .map(|name| name.to_string_lossy().into_owned())
                .unwrap_or_default();
            let json = std::fs::read_to_string(&path).map_err(describe)?;
            let case = parse_case(&name, &json)?;
            cases.push((name, case));
        }
    }
    if cases.is_empty() {
        return Err(format!("{}: no search-trace cases", directory.display()));
    }
    cases.sort_by(|(a, _), (b, _)| a.cmp(b));
    Ok(cases)
}

/// Runs every case in `directory` against the scenarios under `corpus`, under both runs of
/// [`TraceRun::ALL`], and returns one message for each run of a case that fails.
///
/// # Errors
///
/// Returns a message when the cases themselves cannot be loaded.
pub fn check_directory(directory: &Path, corpus: &Path) -> Result<Vec<String>, String> {
    let cases = load_cases(directory)?;
    Ok(cases
        .into_iter()
        .flat_map(|(name, case)| check_case(&name, &case, corpus))
        .collect())
}

/// One of the two runs the README requires of every case (step 3).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum TraceRun {
    /// The canonical order, ascending, supplied as the call's candidate ordering.
    CanonicalAscending,
    /// No candidate ordering for the call, from a state that has no default ordering. The planner
    /// then tries matching facts in the canonical condition order, ascending, so this run must
    /// give the same events as the other.
    NoOrdering,
}

impl TraceRun {
    /// Both runs, in the order the README lists them.
    pub const ALL: [Self; 2] = [Self::CanonicalAscending, Self::NoOrdering];

    /// The run's name in a mismatch message.
    #[must_use]
    pub fn label(self) -> &'static str {
        match self {
            Self::CanonicalAscending => "canonical order, ascending",
            Self::NoOrdering => "no candidate ordering",
        }
    }

    fn candidate_ordering(self) -> Option<CandidateOrdering> {
        match self {
            Self::CanonicalAscending => Some(CandidateOrdering::new(compare_canonical)),
            Self::NoOrdering => None,
        }
    }
}

/// Plans one case under both runs and returns a message for each run that fails.
fn check_case(name: &str, case: &TraceCase, corpus: &Path) -> Vec<String> {
    let scenario = match load_scenario(corpus, &case.scenario) {
        Ok(scenario) => scenario,
        Err(error) => return vec![format!("{name}: {error}")],
    };
    TraceRun::ALL
        .into_iter()
        .filter_map(|run| {
            let name = format!("{name} ({})", run.label());
            match run_trace(&name, &scenario, case.options.clone(), run) {
                Ok(actual) => trace_mismatch(&name, &case.events, &actual),
                Err(error) => Some(error),
            }
        })
        .collect()
}

/// Loads the corpus scenario called `name`, wherever it is under `corpus`. The loader requires a
/// scenario's name to be its file's name.
///
/// # Errors
///
/// Returns a message when there is not exactly one, or when it does not load.
pub fn load_scenario(corpus: &Path, name: &str) -> Result<Scenario, String> {
    let paths: Vec<_> = collect_scenario_files(corpus)
        .into_iter()
        .map(|(_, path)| path)
        .filter(|path| path.file_stem().is_some_and(|stem| stem == name))
        .collect();
    match paths.as_slice() {
        [path] => load_scenario_file(path).map_err(|error| error.to_string()),
        _ => Err(format!("{} corpus scenarios named '{name}'", paths.len())),
    }
}

/// Plans `scenario`, with `overrides` over its own options, under `run`'s candidate ordering, and
/// returns the encoded trace.
///
/// # Errors
///
/// Returns a message when the options or the schemas are invalid, or when the scenario's state
/// has a default ordering, which would stand in for the ordering the no-ordering run leaves out.
pub fn run_trace(
    name: &str,
    scenario: &Scenario,
    overrides: Option<OptionsDto>,
    run: TraceRun,
) -> Result<Vec<EncodedEvent>, String> {
    if scenario.initial_state.default_ordering().is_some() {
        return Err(format!(
            "{name}: the scenario's state has a default ordering"
        ));
    }
    let schemas = scenario
        .register()
        .map_err(|_| format!("{name}: schema registration failed"))?;
    let options = apply_options(name, scenario.options.clone(), overrides)
        .map_err(|error| error.to_string())?;
    let options = with_settings(options, |s| {
        s.with_candidate_ordering(run.candidate_ordering())
    });
    let (options, events) = recording(options);
    // The corpus runner checks the outcome. Here it supplies one number: the README requires the
    // node-creation events to equal the outcome's nodes created, however the call ended.
    let outcome = plan(&scenario.initial_state, &schemas, &scenario.goal, &options);
    let nodes_created = match &outcome {
        Ok(success) => success.diagnostics().nodes_created(),
        Err(failure) => failure.diagnostics().nodes_created(),
    };
    let events = events.lock().unwrap();
    let created_events = events
        .iter()
        .filter(|event| matches!(event, SearchEvent::NodeCreated { .. }))
        .count();
    if u64::try_from(created_events) != Ok(nodes_created) {
        return Err(format!(
            "{name}: {created_events} node-creation events but nodesCreated is {nodes_created}"
        ));
    }
    Ok(encode_trace(&events))
}

/// Adds an observer that records every event.
#[must_use]
pub fn recording(options: PlannerOptions) -> (PlannerOptions, Arc<Mutex<Vec<SearchEvent>>>) {
    let events = Arc::new(Mutex::new(Vec::new()));
    let sink = Arc::clone(&events);
    let options = options.with_observer(Some(Arc::new(move |event: &SearchEvent| {
        sink.lock().unwrap().push(event.clone());
    })));
    (options, events)
}

/// Renumbers variables by first appearance, per name: `?t`, `?t'1`, `?t'2`. Their real numbers are
/// process-wide, so they differ between runs.
#[derive(Debug, Default)]
pub struct Numbering(BTreeMap<String, Vec<u64>>);

impl Numbering {
    fn term(&mut self, term: &Term) -> String {
        let Term::Variable(variable) = term else {
            return term.to_string();
        };
        let name = variable.name();
        let seen = self.0.entry(name.to_string()).or_default();
        let index = seen
            .iter()
            .position(|generation| *generation == variable.generation())
            .unwrap_or_else(|| {
                seen.push(variable.generation());
                seen.len() - 1
            });
        if index == 0 {
            format!("?{name}")
        } else {
            format!("?{name}'{index}")
        }
    }

    fn applied(&mut self, name: &str, arguments: &[Term]) -> String {
        if arguments.is_empty() {
            return name.to_string();
        }
        let arguments: Vec<String> = arguments.iter().map(|term| self.term(term)).collect();
        format!("{name}({})", arguments.join(", "))
    }

    /// The display form of `fact`, with its variables renumbered.
    pub fn fact(&mut self, fact: &Fact) -> String {
        self.applied(fact.functor(), fact.args())
    }

    /// As [`Self::fact`], for each of `facts` in turn.
    pub fn facts(&mut self, facts: &[Fact]) -> Vec<String> {
        facts.iter().map(|fact| self.fact(fact)).collect()
    }
}

/// Encodes a trace as the README specifies.
///
/// # Panics
///
/// Panics on an event the README has no encoding for, so that a new kind cannot go unpinned.
#[must_use]
pub fn encode_trace(events: &[SearchEvent]) -> Vec<EncodedEvent> {
    let mut numbering = Numbering::default();
    events
        .iter()
        .map(|event| encode(event, &mut numbering))
        .collect()
}

// Fields are encoded in the README's order, which the renumbering depends on.
fn encode(event: &SearchEvent, numbering: &mut Numbering) -> EncodedEvent {
    let mut out = Map::new();
    let mut put = |key: &str, value: Value| {
        out.insert(key.to_string(), value);
    };
    match event {
        SearchEvent::NodeCreated {
            node,
            parent,
            r#move,
            open,
            g,
            h,
            plan_length,
        } => {
            put("created", json!(node));
            if let Some(parent) = parent {
                put("parent", json!(parent));
            }
            match r#move {
                None => {}
                Some(SearchMove::Resolved { condition, fact }) => {
                    put("condition", json!(numbering.fact(condition)));
                    put("fact", json!(ground(fact)));
                }
                Some(SearchMove::Regressed {
                    condition,
                    operator_name,
                    operator_arguments,
                    supplied,
                }) => {
                    put("condition", json!(numbering.fact(condition)));
                    let operator = numbering.applied(operator_name, operator_arguments);
                    put("operator", json!(operator));
                    put("supplied", json!(numbering.facts(supplied)));
                }
                Some(other) => panic!("no encoding for {other:?}"),
            }
            put("open", json!(numbering.facts(open)));
            put("g", json!(g));
            put("h", json!(h));
            put("planLength", json!(plan_length));
        }
        SearchEvent::NodeExpanded { node } => put("expanded", json!(node)),
        SearchEvent::PassStarted {
            max_revisits,
            iterations,
        } => {
            put("pass", json!(max_revisits));
            put("iterations", json!(iterations));
        }
        SearchEvent::ConditionSelected {
            node,
            condition,
            alternative,
        } => {
            put("selected", json!(node));
            put("condition", json!(numbering.fact(condition)));
            if *alternative {
                put("alternative", json!(true));
            }
        }
        SearchEvent::CandidateRejected {
            node,
            condition,
            candidate,
            reason,
        } => {
            put("rejected", json!(node));
            put("condition", json!(numbering.fact(condition)));
            match candidate {
                SearchCandidate::Fact { fact } => put("fact", json!(ground(fact))),
                SearchCandidate::Operator { operator_name } => {
                    put("operator", json!(operator_name));
                }
                other => panic!("no encoding for {other:?}"),
            }
            for (key, value) in encode_reason(reason, numbering) {
                put(key, value);
            }
        }
        SearchEvent::SolutionAccepted { node } => put("accepted", json!(node)),
        SearchEvent::SolutionSkipped { node, ungrounded } => {
            put("skipped", json!(node));
            put("operator", json!(ungrounded.schema_name()));
            put("symbol", json!(ungrounded.offending_symbol()));
        }
        other => panic!("no encoding for {other:?}"),
    }
    out
}

fn encode_reason(
    reason: &RejectionReason,
    numbering: &mut Numbering,
) -> Vec<(&'static str, Value)> {
    match reason {
        RejectionReason::DeletesNeeded { fact } => vec![
            ("reason", json!("deletesNeeded")),
            ("collision", json!(numbering.fact(fact))),
        ],
        RejectionReason::ViolatesConstraint { fact } => vec![
            ("reason", json!("violatesConstraint")),
            ("collision", json!(numbering.fact(fact))),
        ],
        // A limit's variables are its own, so it is written as the model states it.
        RejectionReason::BreaksLimit { limit, conditions } => vec![
            ("reason", json!("breaksLimit")),
            ("limit", json!(limit.to_string())),
            ("conditions", json!(numbering.facts(conditions))),
        ],
        RejectionReason::PlanLengthLimit => vec![("reason", json!("planLengthLimit"))],
        other => panic!("no encoding for {other:?}"),
    }
}

fn ground(fact: &GroundFact) -> String {
    fact.to_string()
}

/// `None` when the traces match, or a message naming the case and the first event that differs.
#[must_use]
pub fn trace_mismatch(
    name: &str,
    expected: &[EncodedEvent],
    actual: &[EncodedEvent],
) -> Option<String> {
    let show = |event: Option<&EncodedEvent>| {
        event.map_or_else(|| "no event".to_string(), |event| json!(event).to_string())
    };
    (0..expected.len().max(actual.len()))
        .map(|index| (index, expected.get(index), actual.get(index)))
        .find(|(_, expected, actual)| expected.map(by_value) != actual.map(by_value))
        .map(|(index, expected, actual)| {
            format!(
                "{name}: event {index} differs: expected {}, got {}",
                show(expected),
                show(actual)
            )
        })
}

// `serde_json` keeps `1` and `1.0` apart; the README compares numbers by value.
fn by_value(event: &EncodedEvent) -> EncodedEvent {
    event
        .iter()
        .map(|(key, value)| {
            let value = value.as_f64().map_or_else(|| value.clone(), Value::from);
            (key.clone(), value)
        })
        .collect()
}

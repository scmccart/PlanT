//! Runs the shared search-trace fixtures (`fixtures/search-trace/README.md`), and checks that the
//! runner reports a difference usefully and that the cases cover the whole event vocabulary.

#[path = "corpus/mod.rs"]
mod corpus;
#[path = "trace/mod.rs"]
mod trace;

use std::collections::BTreeSet;
use std::path::{Path, PathBuf};

use corpus::files::corpus_root;
use serde_json::json;
use trace::{
    EncodedEvent, TraceRun, check_directory, load_cases, load_scenario, parse_case, run_trace,
    trace_mismatch,
};

fn fixtures_root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../fixtures/search-trace")
}

/// An empty directory of this test's own, under Cargo's scratch space for integration tests.
fn scratch(name: &str) -> PathBuf {
    let directory = Path::new(env!("CARGO_TARGET_TMPDIR")).join(format!("search-trace-{name}"));
    let _ = std::fs::remove_dir_all(&directory);
    std::fs::create_dir_all(&directory).unwrap();
    directory
}

fn event(json: serde_json::Value) -> EncodedEvent {
    serde_json::from_value(json).unwrap()
}

#[test]
fn every_fixture_matches_the_search() {
    let failures = check_directory(&fixtures_root(), &corpus_root()).unwrap();
    assert!(failures.is_empty(), "{}", failures.join("\n"));
}

#[test]
fn the_cases_cover_every_event_kind_move_candidate_and_reason() {
    let mut seen = BTreeSet::new();
    for (_, case) in load_cases(&fixtures_root()).unwrap() {
        for event in &case.events {
            let has = |key: &str| event.contains_key(key);
            for kind in [
                "created", "expanded", "selected", "rejected", "accepted", "skipped",
            ] {
                if has(kind) {
                    seen.insert(kind.to_string());
                }
            }
            for kind in ["created", "rejected"] {
                for source in ["fact", "operator"] {
                    if has(kind) && has(source) {
                        seen.insert(format!("{kind} {source}"));
                    }
                }
            }
            if let Some(reason) = event.get("reason").and_then(|reason| reason.as_str()) {
                seen.insert(reason.to_string());
            }
            if event
                .get("supplied")
                .and_then(|supplied| supplied.as_array())
                .is_some_and(|supplied| !supplied.is_empty())
            {
                seen.insert("supplied".to_string());
            }
        }
    }

    let required = [
        "created",
        "expanded",
        "selected",
        "rejected",
        "accepted",
        "skipped",
        "created fact",
        "created operator",
        "supplied",
        "rejected fact",
        "rejected operator",
        "deletesNeeded",
        "violatesConstraint",
        "planLengthLimit",
    ];
    let missing: Vec<_> = required
        .iter()
        .filter(|key| !seen.contains(**key))
        .collect();
    assert!(missing.is_empty(), "no case covers {missing:?}");
}

#[test]
fn an_altered_copy_of_a_fixture_fails_naming_the_case_and_event() {
    let directory = scratch("altered");
    let original = std::fs::read_to_string(fixtures_root().join("firewood-basic.json")).unwrap();
    let altered = original.replace(r#""fact":"mature(oak3)""#, r#""fact":"mature(elm1)""#);
    assert_ne!(altered, original);
    std::fs::write(directory.join("altered.json"), altered).unwrap();
    std::fs::write(directory.join("unaltered.json"), original).unwrap();

    let failures = check_directory(&directory, &corpus_root()).unwrap();

    // Both runs of the altered case fail, each naming the case, the run, and the event. The
    // unaltered case passes both.
    assert_eq!(failures.len(), 2, "{failures:?}");
    for (message, run) in failures.iter().zip(TraceRun::ALL) {
        let start = format!(
            "altered.json ({}): event 16 differs: expected {{",
            run.label()
        );
        assert!(message.starts_with(&start), "{message}");
        let (expected, actual) = message.split_once(", got ").unwrap();
        assert!(expected.contains("mature(elm1)"), "{message}");
        assert!(actual.contains("mature(oak3)"), "{message}");
    }
}

/// `fixtures/search-trace/README.md`, step 3: every case is planned under the canonical order and
/// with no candidate ordering, and both runs must give the recorded events.
#[test]
fn the_two_runs_are_the_canonical_order_and_no_ordering() {
    assert_eq!(
        TraceRun::ALL.map(TraceRun::label),
        ["canonical order, ascending", "no candidate ordering"]
    );
}

/// The eight facts are listed in descending canonical order and the recorded events create them
/// ascending, so the run with no ordering shows the planner's own order and not the fact list's
/// or a hash set's.
#[test]
fn eight_matching_facts_are_tried_in_canonical_order_with_no_ordering() {
    let scenario = load_scenario(&corpus_root(), "resolve-many-candidates").unwrap();
    let events = run_trace(
        "resolve-many-candidates",
        &scenario,
        None,
        TraceRun::NoOrdering,
    )
    .unwrap();

    let tried: Vec<_> = events
        .iter()
        .filter(|event| event.contains_key("created"))
        .filter_map(|event| event.get("fact").and_then(|fact| fact.as_str()))
        .collect();
    assert_eq!(
        tried,
        [
            "has(B)",
            "has(a)",
            "has(aa)",
            "has(-3)",
            "has(2)",
            "has(10)",
            "has(1.5)",
            "has(true)"
        ]
    );
}

#[test]
fn a_mismatch_names_the_case_and_the_first_differing_event() {
    let [zero, one, two] = [0, 1, 2].map(|node| event(json!({ "expanded": node })));
    let both = [zero.clone(), one.clone()];
    assert_eq!(
        trace_mismatch(
            "case.json",
            &[zero.clone(), one.clone(), one],
            &[zero, two.clone(), two]
        )
        .as_deref(),
        Some(r#"case.json: event 1 differs: expected {"expanded":1}, got {"expanded":2}"#)
    );
    assert_eq!(
        trace_mismatch("case.json", &both, &both[..1]).as_deref(),
        Some(r#"case.json: event 1 differs: expected {"expanded":1}, got no event"#)
    );
    assert_eq!(
        trace_mismatch("case.json", &both[..1], &both).as_deref(),
        Some(r#"case.json: event 1 differs: expected no event, got {"expanded":1}"#)
    );
}

#[test]
fn the_comparison_is_exact_except_that_numbers_compare_by_value() {
    let expected = [event(json!({ "created": 0, "open": ["a", "b"], "g": 1 }))];
    let same = [event(json!({ "created": 0, "open": ["a", "b"], "g": 1.0 }))];
    assert_eq!(trace_mismatch("case", &expected, &same), None);

    for different in [
        json!({ "created": 0, "open": ["b", "a"], "g": 1 }),
        json!({ "created": 0, "open": ["a", "b"], "g": 1.5 }),
        json!({ "created": 0, "open": ["a", "b"] }),
        json!({ "created": 0, "open": ["a", "b"], "g": 1, "extra": true }),
    ] {
        let actual = [event(different)];
        assert!(trace_mismatch("case", &expected, &actual).is_some());
    }
}

#[test]
fn a_malformed_fixture_is_rejected() {
    for (json, problem) in [
        (
            r#"{"scenario":"a","description":"b","events":[],"note":1}"#,
            "unknown field `note`",
        ),
        (
            r#"{"scenario":"a","description":"b","options":{"depth":1},"events":[]}"#,
            "unknown field `depth`",
        ),
        (
            r#"{"scenario":"a","events":[]}"#,
            "missing field `description`",
        ),
        (
            r#"{"scenario":"a","description":"b"}"#,
            "missing field `events`",
        ),
    ] {
        let error = parse_case("bad.json", json).unwrap_err();
        assert!(error.starts_with("bad.json: "), "{error}");
        assert!(error.contains(problem), "{error}");
    }
}

#[test]
fn a_directory_without_cases_fails() {
    let directory = scratch("empty");
    std::fs::write(directory.join("README.md"), "not a case").unwrap();
    let error = check_directory(&directory, &corpus_root()).unwrap_err();
    assert!(error.contains("no search-trace cases"), "{error}");
    assert!(check_directory(&directory.join("missing"), &corpus_root()).is_err());
}

#[test]
fn a_case_for_an_unknown_scenario_fails() {
    let directory = scratch("unknown-scenario");
    let json = r#"{"scenario":"nonesuch","description":"b","events":[]}"#;
    std::fs::write(directory.join("case.json"), json).unwrap();
    assert_eq!(
        check_directory(&directory, &corpus_root()).unwrap(),
        ["case.json: 0 corpus scenarios named 'nonesuch'"]
    );
}

fn trace_with(scenario: &str, options: serde_json::Value) -> Vec<EncodedEvent> {
    let loaded = load_scenario(&corpus_root(), scenario).unwrap();
    let options = serde_json::from_value(options).unwrap();
    run_trace(scenario, &loaded, options, TraceRun::CanonicalAscending).unwrap()
}

/// Applies the override to a scenario no shared fixture overrides, and checks that it took effect.
#[test]
fn a_cases_options_override_the_scenarios() {
    let events = trace_with("length-cap-exhaustion", json!({ "maxPlanLength": 1 }));
    assert_eq!(
        events.last(),
        Some(&event(json!({
            "rejected": 1,
            "condition": "log(?log)",
            "operator": "ChopLog",
            "reason": "planLengthLimit"
        })))
    );
}

/// `planner.md`, "Which reason": the first check to discard a candidate gives the reason, and the
/// plan-length limit is the last check. Each candidate here also exceeds the limit.
#[test]
fn a_clobber_is_reported_ahead_of_the_plan_length_limit() {
    for (scenario, limit, reason) in [
        ("selection-commitment-boundary", 0, "deletesNeeded"),
        (
            "nogood-violated-by-regress-binding",
            1,
            "violatesConstraint",
        ),
    ] {
        let events = trace_with(
            scenario,
            json!({ "maxPlanLength": limit, "maxSelectionRevisits": 0 }),
        );
        let reasons: Vec<_> = events
            .iter()
            .filter_map(|event| event.get("reason"))
            .collect();
        assert_eq!(reasons, [reason], "{scenario}");
    }
}

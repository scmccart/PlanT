//! Every missing or malformed file fails the run and is named (`fixtures/solve-rate/README.md`,
//! "Malformed files fail the run"), each on a scratch copy of the fixture held in memory.

use crate::fixture::{Snapshot, combinations, read_fixture};
use crate::support::{edit, read, scratch, sound};

const PLANT: &str = "borrow-and-return/smith.plain.plant";
const REFERENCE: &str = "borrow-and-return/smith.plain.reference.json";
const BASELINE: &str = "borrow-and-return/smith.plain.baseline.json";
const BY_DEFAULT: &str = r#"{ "name": "default", "options": {} }"#;

fn real() -> Snapshot {
    scratch(&["smith.plain"])
}

fn with(path: &str, text: &str) -> Snapshot {
    edit(&real(), path, Some(text))
}

fn without(path: &str) -> Snapshot {
    edit(&real(), path, None)
}

/// `path` with the first `from`, which it must hold, replaced by `to`.
fn replaced(path: &str, from: &str, to: &str) -> Snapshot {
    let text = read(&real(), path);
    assert!(text.contains(from), "{path} does not hold {from}");
    with(path, &text.replacen(from, to, 1))
}

/// `path` with the first line that starts with `start` written `times` times.
fn repeated(path: &str, start: &str, times: usize) -> Snapshot {
    let text = read(&real(), path);
    let line = text
        .split_inclusive('\n')
        .find(|line| line.starts_with(start) && line.ends_with(",\n"))
        .unwrap_or_else(|| panic!("{path} has no line starting {start}"));
    with(path, &text.replacen(line, &line.repeat(times), 1))
}

fn configurations(entries: &str) -> Snapshot {
    with(
        "configurations.json",
        &format!(r#"{{ "configurations": [ {entries} ] }}"#),
    )
}

fn options(text: &str) -> Snapshot {
    configurations(&format!(
        r#"{BY_DEFAULT}, {{ "name": "other", "options": {text} }}"#
    ))
}

/// Reads `snapshot` and requires a fault that holds every one of `parts`, the first of which the
/// fault starts with. `measurable` says whether a summary can still be written.
fn faulted(name: &str, snapshot: &Snapshot, parts: &[&str], measurable: bool) {
    let reading = read_fixture(snapshot);
    let matches = |fault: &String| {
        fault.starts_with(parts[0]) && parts.iter().all(|part| fault.contains(part))
    };
    assert!(
        reading.faults.iter().any(matches),
        "{name}: no fault holds {parts:?}: {:?}",
        reading.faults
    );
    assert_eq!(reading.measurement.is_some(), measurable, "{name}");
}

#[test]
fn malformed_bounds_fail_and_are_named() {
    let file = "bounds.json: ";
    faulted(
        "missing",
        &without("bounds.json"),
        &[file, "is missing"],
        false,
    );
    faulted(
        "not JSON",
        &with("bounds.json", "{"),
        &[file, "malformed JSON"],
        false,
    );
    faulted(
        "not an object",
        &with("bounds.json", "[1000, 100000]"),
        &[file, "not an object"],
        false,
    );
    faulted(
        "an unknown property",
        &replaced("bounds.json", "{", r#"{ "timeoutMs": 5,"#),
        &[file, "'timeoutMs'"],
        false,
    );
    faulted(
        "a repeated property",
        &replaced("bounds.json", "{", r#"{ "maxIterations": 5,"#),
        &[file, "duplicate field"],
        false,
    );
    faulted(
        "a fraction",
        &replaced("bounds.json", ", \"max", ".0, \"max"),
        &[file, "'maxIterations' is not a whole number"],
        false,
    );
}

#[test]
fn malformed_configurations_fail_and_are_named() {
    let file = "configurations.json: ";
    let cases = [
        (
            without("configurations.json"),
            vec!["is missing".to_string()],
        ),
        (
            configurations(r#"{ "name": "other", "options": {} }"#),
            vec!["there is no configuration 'default'".to_string()],
        ),
        (
            configurations(&format!(
                r#"{{ "name": "other", "options": {{}} }}, {BY_DEFAULT}"#
            )),
            vec!["configuration 'default' is not first".to_string()],
        ),
        (
            configurations(
                r#"{ "name": "default", "options": { "branchOverTiedConditions": false } }"#,
            ),
            vec!["'default' sets no option".to_string()],
        ),
        (
            configurations(&format!("{BY_DEFAULT}, {BY_DEFAULT}")),
            vec!["configuration 'default' is listed twice".to_string()],
        ),
        (
            options(r#"{ "searchDirection": "forward" }"#),
            vec!["configuration 'other', option 'searchDirection': this port".to_string()],
        ),
        (
            options(r#"{ "strategy": "sideways" }"#),
            vec![
                "configuration 'other', option 'strategy': there is no strategy 'sideways'"
                    .to_string(),
            ],
        ),
        (
            options(r#"{ "strategy": "forward", "branchOverTiedConditions": true }"#),
            vec!["configuration 'other', option 'branchOverTiedConditions': only".to_string()],
        ),
        (
            options(r#"{ "branchOverTiedConditions": true }"#),
            vec!["configuration 'other', option 'branchOverTiedConditions': only".to_string()],
        ),
        (
            configurations(r#"{ "name": "default", "options": {}, "note": "x" }"#),
            vec!["'note'".to_string()],
        ),
    ];
    for (snapshot, parts) in &cases {
        faulted(&parts[0], snapshot, &[file, &parts[0]], false);
    }
    for option in [
        "maxIterations",
        "maxNodesCreated",
        "maxGroundSteps",
        "timeoutMs",
        "candidateOrdering",
    ] {
        let expected = format!("configuration 'other', option '{option}': no configuration may");
        faulted(
            option,
            &options(&format!(r#"{{ "{option}": 1 }}"#)),
            &[file, &expected],
            false,
        );
    }
}

#[test]
fn stray_files_and_folders_fail_and_are_named() {
    faulted("top", &with("notes.txt", "x"), &["notes.txt: "], true);
    faulted(
        "in a type folder",
        &with("borrow-and-return/smith.goals", "x"),
        &["borrow-and-return/smith.goals: belongs to no world"],
        true,
    );
    faulted(
        "a reference with no world",
        &with("borrow-and-return/other.plain.reference.json", "{}"),
        &["borrow-and-return/other.plain.reference.json: belongs to no world"],
        true,
    );
    faulted(
        "a host-strategy result with no world",
        &with("borrow-and-return/other.plain.strategies.json", "{}"),
        &["borrow-and-return/other.plain.strategies.json: belongs to no world"],
        true,
    );
    let mut deep = real();
    deep.folders[0].folders.push("deep".to_string());
    faulted("a folder", &deep, &["borrow-and-return/deep/: "], true);
    let mut empty = real();
    empty.folders.clear();
    faulted("no world", &empty, &["the fixture holds no world"], false);
}

#[test]
fn malformed_worlds_fail_and_are_named() {
    let file = "borrow-and-return/smith.plain.plant: ";
    for (text, expected) in [
        ("nonsense(", "does not load"),
        ("a.\n", "has no goal"),
        ("a.\n?- a.\n", "holds an unnamed goal"),
        (
            "a.\ng ?- a, b.\n",
            "pool goal 'g' does not have exactly one",
        ),
        (
            "a(x).\ng ?- a(?t).\nh ?- b(?t).\n",
            "variable '?t' is in the pool goals 'g'",
        ),
    ] {
        faulted(expected, &with(PLANT, text), &[file, expected], false);
    }
    let mut snapshot = real();
    let world = snapshot.folders[0]
        .files
        .iter_mut()
        .find(|known| known.name == "smith.plain.plant")
        .expect("the world is in the copy");
    world.bytes = vec![0xff];
    faulted("not UTF-8", &snapshot, &[file, "is not UTF-8"], false);
}

#[test]
fn malformed_references_fail_and_are_named() {
    let file = "borrow-and-return/smith.plain.reference.json: ";
    let cases = [
        (without(REFERENCE), "is missing"),
        (
            replaced(REFERENCE, r#""smith.plain""#, r#""kitchen.plain""#),
            "'world' is 'kitchen.plain'",
        ),
        (replaced(REFERENCE, "{", r#"{ "note": 1,"#), "'note'"),
        (
            replaced(
                REFERENCE,
                r#""answer": "impossible""#,
                r#""answer": "impossible", "leastCost": 1"#,
            ),
            "'leastCost'",
        ),
        (
            replaced(REFERENCE, r#""impossible""#, r#""unknown""#),
            "answers 'unknown'",
        ),
        (
            repeated(REFERENCE, r#"    { "goal": ["#, 0),
            "does not hold one answer",
        ),
    ];
    for (snapshot, expected) in &cases {
        faulted(expected, snapshot, &[file, expected], false);
    }
}

#[test]
fn malformed_baselines_fail_and_are_named_and_still_leave_a_measurement() {
    let file = "borrow-and-return/smith.plain.baseline.json: ";
    let cases = [
        (without(BASELINE), "is missing"),
        (
            replaced(BASELINE, r#""smith.plain""#, r#""kitchen.plain""#),
            "'world' is 'kitchen.plain'",
        ),
        (replaced(BASELINE, "{", r#"{ "note": 1,"#), "'note'"),
        (
            options("{}"),
            "world 'smith.plain' has no entry for configuration 'other'",
        ),
        (
            replaced(
                BASELINE,
                r#""default": ["#,
                "\"other\": [],\n  \"default\": [",
            ),
            "world 'smith.plain' has an entry for configuration 'other'",
        ),
        (
            replaced(
                BASELINE,
                r#""default": ["#,
                "\"default\": [\n    [\"nothing\"],",
            ),
            r#"["nothing"], which is not a measured goal"#,
        ),
        (repeated(BASELINE, "    [", 2), " twice"),
    ];
    for (snapshot, expected) in &cases {
        faulted(expected, snapshot, &[file, expected], true);
    }
}

#[test]
fn the_whole_fixture_reads_with_no_fault() {
    let worlds = sound(&scratch(&[
        "lumberjack",
        "kitchen",
        "smith",
        "blocks",
        "courier",
        "keys",
        "tactics-m",
        "tactics-l",
    ]))
    .worlds;
    assert_eq!(worlds.len(), 20);
}

#[test]
fn measured_goals_are_every_one_two_or_three_of_the_pool() {
    let expected: [&[usize]; 7] = [&[0], &[1], &[2], &[0, 1], &[0, 2], &[1, 2], &[0, 1, 2]];
    assert_eq!(combinations(3), expected);
    assert_eq!(combinations(4).len(), 14);
}

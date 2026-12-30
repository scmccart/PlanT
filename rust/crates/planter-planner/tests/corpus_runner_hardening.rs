//! Runner-hardening tests (Task 16): prove that a malformed scenario file is always surfaced as
//! a load failure — never silently dropped from enumeration and never treated as "nothing to
//! check" — the same guarantee `corpus_runner.rs`'s `scenario_trial` depends on (every file the
//! walk finds gets exactly one `Trial`, and that trial's body maps any [`Result::Err`] from
//! [`load_scenario_file`] straight to a failed trial via `?`, with no branch that could turn an
//! error into a skip).
//!
//! `corpus_runner.rs` itself is a `harness = false` binary (its own `fn main`), so its trial-
//! building functions aren't importable from here; instead this file exercises the same
//! `tests/corpus/` modules that binary is built on (Task 15, shared via `#[path = "corpus/mod.rs"]`
//! exactly like `corpus_model.rs`), plus a minimal recursive walk mirroring
//! `corpus_runner.rs::collect_scenario_files_into`, to prove the two properties a "never skip"
//! guarantee actually requires:
//!
//! 1. Directory enumeration does not pre-filter by validity — a malformed `.json` file is
//!    collected exactly like a well-formed one, so it is guaranteed to get a `Trial`.
//! 2. Loading that file always returns `Err` (never `Ok`, never `None`/silently-ignored) — so the
//!    `Trial` built from it always fails.

#[path = "corpus/mod.rs"]
mod corpus;

use std::path::{Path, PathBuf};

use corpus::validate::{load_scenario_file, load_scenario_str};

/// Mirrors `corpus_runner.rs::collect_scenario_files_into`: walks `dir` recursively, collecting
/// every `*.json` file without inspecting its contents.
fn walk_json_files(dir: &Path) -> Vec<PathBuf> {
    let mut files = Vec::new();
    let Ok(entries) = std::fs::read_dir(dir) else {
        return files;
    };

    for entry in entries.flatten() {
        let path = entry.path();
        if path.is_dir() {
            files.extend(walk_json_files(&path));
        } else if path.extension().is_some_and(|ext| ext == "json") {
            files.push(path);
        }
    }

    files.sort();
    files
}

/// A directory containing one malformed and one well-formed scenario file, in a temp dir cleaned
/// up on drop.
struct FixtureCorpus {
    root: PathBuf,
}

impl FixtureCorpus {
    fn new(unique: &str) -> Self {
        let root = std::env::temp_dir().join(format!("planter-corpus-hardening-{unique}"));
        let _ = std::fs::remove_dir_all(&root);
        std::fs::create_dir_all(root.join("Domains")).expect("create fixture corpus dir");
        Self { root }
    }

    fn write(&self, relative: &str, contents: &str) -> PathBuf {
        let path = self.root.join(relative);
        std::fs::write(&path, contents).expect("write fixture scenario file");
        path
    }
}

impl Drop for FixtureCorpus {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.root);
    }
}

#[test]
fn malformed_json_syntax_is_enumerated_and_fails_to_load_never_skipped() {
    let fixture = FixtureCorpus::new("malformed-json");
    let bad_path = fixture.write("Domains/malformed-json.json", "{ this is not valid json");

    let files = walk_json_files(&fixture.root);
    assert!(
        files.contains(&bad_path),
        "expected the malformed file to still be enumerated by the directory walk (never \
         pre-filtered), found {files:?}"
    );

    let result = load_scenario_file(&bad_path);
    assert!(
        result.is_err(),
        "expected a malformed scenario file to fail loading (never succeed or be skipped), got \
         {result:?}"
    );
}

#[test]
fn scenario_with_unknown_top_level_field_is_enumerated_and_fails_to_load_never_skipped() {
    let fixture = FixtureCorpus::new("unknown-field");
    let bad_path = fixture.write(
        "Domains/unknown-field.json",
        r#"{
          "name": "unknown-field",
          "facts": [],
          "schemas": [],
          "goal": [],
          "expect": { "kind": "alreadySatisfied" },
          "notAField": true
        }"#,
    );

    let files = walk_json_files(&fixture.root);
    assert!(
        files.contains(&bad_path),
        "expected the file with an unknown field to still be enumerated, found {files:?}"
    );

    let result = load_scenario_file(&bad_path);
    assert!(
        result.is_err(),
        "expected an unknown top-level field to fail loading (deny_unknown_fields), got \
         {result:?}"
    );
}

#[test]
fn scenario_name_mismatched_with_file_stem_is_enumerated_and_fails_to_load_never_skipped() {
    let fixture = FixtureCorpus::new("name-mismatch");
    let bad_path = fixture.write(
        "Domains/name-mismatch.json",
        r#"{
          "name": "some-other-name",
          "facts": [],
          "schemas": [],
          "goal": [],
          "expect": { "kind": "alreadySatisfied" }
        }"#,
    );

    let files = walk_json_files(&fixture.root);
    assert!(
        files.contains(&bad_path),
        "expected the mismatched-name file to still be enumerated, found {files:?}"
    );

    let result = load_scenario_file(&bad_path);
    assert!(
        result.is_err(),
        "expected a declared name not matching the file stem to fail loading, got {result:?}"
    );
}

#[test]
fn a_malformed_file_alongside_valid_files_is_individually_enumerated_and_fails() {
    // The interesting failure mode a directory-level "at least one file" check could miss: a
    // directory with one good file and one bad file must still surface the bad file as its own
    // failure, not be glossed over because the area "has coverage".
    let fixture = FixtureCorpus::new("mixed-directory");
    let good_path = fixture.write(
        "Domains/mixed-good.json",
        r#"{
          "name": "mixed-good",
          "facts": [],
          "schemas": [],
          "goal": [],
          "options": { "strategy": "forward" },
          "expect": { "kind": "alreadySatisfied" }
        }"#,
    );
    let bad_path = fixture.write("Domains/mixed-bad.json", "not json at all");

    let files = walk_json_files(&fixture.root);
    assert_eq!(
        files.len(),
        2,
        "expected both files to be enumerated, found {files:?}"
    );
    assert!(files.contains(&good_path) && files.contains(&bad_path));

    assert!(
        load_scenario_file(&good_path).is_ok(),
        "the well-formed sibling file should still load successfully"
    );
    assert!(
        load_scenario_file(&bad_path).is_err(),
        "the malformed file must fail on its own, regardless of its well-formed sibling"
    );
}

// ============================================================================
// Task 16, Task 2: nodesExpanded loader rejection (corpus/FORMAT.md, "Optional node-count pin")
// ============================================================================

// `nodesExpanded` deserializes as `Option<i64>` (`model::ExpectDto::nodes_expanded`), so a
// non-integer JSON value (`4.5`) is rejected at the serde layer itself — a type-shape rejection,
// not a custom validation rule — exactly like the existing `length`/`maxIterations` fields.
#[test]
fn non_integer_nodes_expanded_is_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "plan", "length": 0, "nodesExpanded": 4.5 }
    }
    "#;

    let result = load_scenario_str("t.json", "t", json);
    assert!(
        result.is_err(),
        "expected a non-integer nodesExpanded to fail loading, got {result:?}"
    );
}

#[test]
fn negative_nodes_expanded_is_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "plan", "length": 0, "nodesExpanded": -1 }
    }
    "#;

    let result = load_scenario_str("t.json", "t", json);
    let message = result
        .expect_err("expected a negative nodesExpanded to fail loading")
        .to_string();
    assert!(
        message.contains("must be non-negative"),
        "expected the rejection to name the non-negative rule, got: {message}"
    );
}

#[test]
fn nodes_expanded_on_already_satisfied_is_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": { "kind": "alreadySatisfied", "nodesExpanded": 0 }
    }
    "#;

    let result = load_scenario_str("t.json", "t", json);
    let message = result
        .expect_err("expected nodesExpanded on an alreadySatisfied expectation to fail loading")
        .to_string();
    assert!(
        message.contains("not meaningful alongside expect.kind 'alreadySatisfied'"),
        "expected the rejection to name the offending expectation kind, got: {message}"
    );
}

#[test]
fn nodes_expanded_on_schema_rejection_is_rejected() {
    let json = r#"
    {
      "name": "t",
      "facts": [],
      "schemas": [],
      "goal": [],
      "expect": {
        "kind": "schemaRejection",
        "errorKinds": ["unboundEffectVariable"],
        "nodesExpanded": 3
      }
    }
    "#;

    let result = load_scenario_str("t.json", "t", json);
    let message = result
        .expect_err("expected nodesExpanded on a schemaRejection expectation to fail loading")
        .to_string();
    assert!(
        message.contains("not meaningful alongside expect.kind 'schemaRejection'"),
        "expected the rejection to name the offending expectation kind, got: {message}"
    );
}

//! The layering check for the language layer (`docs/designs/language.md`, "A fourth layer"; the
//! `domain-language` spec's "The language is a layer above the planner").
//!
//! Cargo already rejects a cycle among normal dependencies, but not one through a
//! `[dev-dependencies]` table, so a lower crate could still reach this layer from its tests. This
//! check reads every lower crate's manifest and fails if any of its dependency tables names
//! `plant-language`. It also checks that this crate's own runtime dependencies are only the three
//! `PlanT` crates below it, so the language adds no third-party runtime dependency.

use std::path::{Path, PathBuf};

const LOWER_CRATES: &[&str] = &["plant-unification", "plant-fact-store", "plant-planner"];

fn crates_dir() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("..")
}

fn read_manifest(crate_name: &str) -> String {
    let path = crates_dir().join(crate_name).join("Cargo.toml");
    std::fs::read_to_string(&path)
        .unwrap_or_else(|err| panic!("cannot read '{}': {err}", path.display()))
}

/// The dependency names listed in every table of `manifest` whose header names dependencies
/// (`[dependencies]`, `[dev-dependencies]`, `[build-dependencies]`, and target-specific forms).
fn dependency_names(manifest: &str, include: impl Fn(&str) -> bool) -> Vec<String> {
    let mut names = Vec::new();
    let mut in_table = false;
    for line in manifest.lines() {
        let trimmed = line.trim();
        if trimmed.starts_with('[') {
            in_table = include(trimmed);
            continue;
        }
        if !in_table || trimmed.is_empty() || trimmed.starts_with('#') {
            continue;
        }
        if let Some((key, _)) = trimmed.split_once('=') {
            let key = key.trim();
            let name = key
                .split('.')
                .next()
                .unwrap_or(key)
                .trim()
                .trim_matches('"');
            names.push(name.to_string());
        }
    }
    names
}

fn is_any_dependency_table(header: &str) -> bool {
    header.contains("dependencies")
}

fn is_runtime_dependency_table(header: &str) -> bool {
    header == "[dependencies]"
        || (header.starts_with("[target.") && header.ends_with(".dependencies]"))
}

#[test]
fn no_lower_crate_depends_on_the_language_layer() {
    for crate_name in LOWER_CRATES {
        let manifest = read_manifest(crate_name);
        let names = dependency_names(&manifest, is_any_dependency_table);
        assert!(
            !names.iter().any(|name| name == "plant-language"),
            "{crate_name} depends on plant-language; the language layer sits above every other \
             crate and nothing may depend on it (found dependencies {names:?})"
        );
        assert!(
            !manifest.contains("plant-language"),
            "{crate_name}'s manifest mentions plant-language"
        );
    }
}

#[test]
fn the_language_layer_depends_only_on_the_three_lower_crates() {
    let manifest = read_manifest("plant-language");
    let mut names = dependency_names(&manifest, is_runtime_dependency_table);
    names.sort();
    let mut expected: Vec<String> = LOWER_CRATES.iter().map(ToString::to_string).collect();
    expected.sort();
    assert_eq!(
        names, expected,
        "plant-language's runtime dependencies must be exactly the three lower PlanT crates"
    );
}

#[test]
fn the_dependency_reader_sees_a_planted_dependency() {
    // Guards the check itself: a manifest that does name the language layer must be caught.
    let planted =
        "[package]\nname = \"x\"\n\n[dev-dependencies]\nplant-language.workspace = true\n";
    assert_eq!(
        dependency_names(planted, is_any_dependency_table),
        vec!["plant-language".to_string()]
    );
}

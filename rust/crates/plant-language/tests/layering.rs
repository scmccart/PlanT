//! The workspace layering check (`docs/designs/language.md`, "A fourth layer";
//! `docs/designs/language-server.md`, "Place in the crate graph"; the `domain-language` spec's
//! "The language is a layer above the planner" and the `language-server` spec's "The server sits
//! above the language layer").
//!
//! Cargo already rejects a cycle among normal dependencies, but not one through a
//! `[dev-dependencies]` table, so a lower crate could still reach a higher layer from its tests.
//! This check reads every workspace member's manifest and fails when:
//!
//! - a library crate (every member except `plant-language-server`) names the server in any
//!   dependency table, or names it anywhere in its manifest;
//! - a library crate has a runtime dependency outside the `PlanT` crates, so the server stays
//!   the only crate with third-party runtime dependencies;
//! - a crate below the language layer names `plant-language`;
//! - `plant-language`'s runtime dependencies are not exactly the three lower `PlanT` crates;
//! - the server does not depend on `plant-language`, or is not marked `publish = false`.
//!
//! Each check is a pure function over manifest text, so the tests at the bottom prove it fails
//! on a synthetic manifest that breaks the rule, without touching a real one.

use std::path::{Path, PathBuf};

const SERVER_CRATE: &str = "plant-language-server";
const LANGUAGE_CRATE: &str = "plant-language";
const LOWER_CRATES: &[&str] = &["plant-unification", "plant-fact-store", "plant-planner"];

fn rust_dir() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("..").join("..")
}

fn read(path: &Path) -> String {
    std::fs::read_to_string(path)
        .unwrap_or_else(|err| panic!("cannot read '{}': {err}", path.display()))
}

fn read_manifest(crate_name: &str) -> String {
    read(
        &rust_dir()
            .join("crates")
            .join(crate_name)
            .join("Cargo.toml"),
    )
}

/// The crate directory names listed in the workspace's `members` array.
fn workspace_members(workspace_manifest: &str) -> Vec<String> {
    let start = workspace_manifest
        .find("members")
        .expect("the workspace manifest has a members array");
    let rest = &workspace_manifest[start..];
    let open = rest.find('[').expect("members opens an array");
    let close = rest.find(']').expect("members closes its array");
    rest[open + 1..close]
        .split(',')
        .map(|entry| entry.trim().trim_matches('"'))
        .filter(|entry| !entry.is_empty())
        .map(|entry| entry.rsplit('/').next().unwrap_or(entry).to_string())
        .collect()
}

/// One entry of a dependency table: the key it is listed under, and the crate it resolves to
/// (the key, unless a `package = "..."` rename says otherwise).
#[derive(Debug, Clone, PartialEq, Eq)]
struct Dependency {
    key: String,
    package: String,
    runtime: bool,
}

/// Splits a dotted TOML key, keeping quoted segments (which may contain dots) whole.
fn split_dotted(key: &str) -> Vec<String> {
    let mut segments = Vec::new();
    let mut current = String::new();
    let mut quote: Option<char> = None;
    for ch in key.chars() {
        match (quote, ch) {
            (Some(q), c) if c == q => quote = None,
            (None, '"' | '\'') => quote = Some(ch),
            (None, '.') => segments.push(std::mem::take(&mut current).trim().to_string()),
            (_, c) => current.push(c),
        }
    }
    segments.push(current.trim().to_string());
    segments
}

fn is_dependency_segment(segment: &str) -> bool {
    matches!(
        segment,
        "dependencies" | "dev-dependencies" | "build-dependencies"
    )
}

/// The first quoted string after `package =` in an inline table, if any.
fn package_override(value: &str) -> Option<String> {
    let mut search = value;
    while let Some(at) = search.find("package") {
        let before = search[..at].chars().next_back();
        let after = search[at + "package".len()..].trim_start();
        if matches!(before, None | Some('{' | ',' | ' ' | '\t')) {
            if let Some(rhs) = after.strip_prefix('=') {
                return quoted(rhs);
            }
        }
        search = &search[at + "package".len()..];
    }
    None
}

fn quoted(text: &str) -> Option<String> {
    let text = text.trim_start();
    let q = text.chars().next().filter(|c| *c == '"' || *c == '\'')?;
    let body = &text[1..];
    body.find(q).map(|end| body[..end].to_string())
}

/// Every dependency `manifest` declares, from `[dependencies]`, `[dev-dependencies]`,
/// `[build-dependencies]`, their `[target.<cfg>.…]` forms, and the `[dependencies.<name>]`
/// subtable form; a `package` rename resolves to the renamed crate.
fn dependencies(manifest: &str) -> Vec<Dependency> {
    enum Table {
        Other,
        /// A dependency table; each key is a dependency.
        List {
            runtime: bool,
        },
        /// A `[…dependencies.<name>]` subtable; its index into the result.
        Single(usize),
    }
    let mut found: Vec<Dependency> = Vec::new();
    let mut table = Table::Other;
    let mut table_start = 0;
    for line in manifest.lines() {
        let trimmed = line.trim();
        if trimmed.is_empty() || trimmed.starts_with('#') {
            continue;
        }
        if let Some(header) = trimmed.strip_prefix('[') {
            let header = header.trim_start_matches('[');
            let header = header.split(']').next().unwrap_or(header);
            let segments = split_dotted(header);
            table_start = found.len();
            table = match segments.iter().position(|s| is_dependency_segment(s)) {
                Some(at) if at + 1 == segments.len() => Table::List {
                    runtime: segments[at] == "dependencies",
                },
                Some(at) if at + 2 == segments.len() => {
                    found.push(Dependency {
                        key: segments[at + 1].clone(),
                        package: segments[at + 1].clone(),
                        runtime: segments[at] == "dependencies",
                    });
                    Table::Single(found.len() - 1)
                }
                _ => Table::Other,
            };
            continue;
        }
        let Some((key, value)) = trimmed.split_once('=') else {
            continue;
        };
        let key_segments = split_dotted(key);
        match table {
            Table::Other => {}
            Table::Single(index) => {
                if key_segments == ["package"] {
                    if let Some(package) = quoted(value) {
                        found[index].package = package;
                    }
                }
            }
            Table::List { runtime } => {
                let name = key_segments[0].clone();
                let renamed = if key_segments.len() == 2 && key_segments[1] == "package" {
                    quoted(value)
                } else {
                    package_override(value)
                };
                let existing = found[table_start..].iter().position(|d| d.key == name);
                let index = existing.map_or_else(
                    || {
                        found.push(Dependency {
                            key: name.clone(),
                            package: name.clone(),
                            runtime,
                        });
                        found.len() - 1
                    },
                    |offset| table_start + offset,
                );
                if let Some(package) = renamed {
                    found[index].package = package;
                }
            }
        }
    }
    found
}

fn runtime_packages(manifest: &str) -> Vec<String> {
    let mut names: Vec<String> = dependencies(manifest)
        .into_iter()
        .filter(|d| d.runtime)
        .map(|d| d.package)
        .collect();
    names.sort();
    names.dedup();
    names
}

/// The violations of a library crate's manifest: it names the server, or has a runtime
/// dependency outside `plant_crates`.
fn library_violations(crate_name: &str, manifest: &str, plant_crates: &[String]) -> Vec<String> {
    let mut violations = Vec::new();
    for dep in dependencies(manifest) {
        if dep.package == SERVER_CRATE || dep.key == SERVER_CRATE {
            violations.push(format!(
                "{crate_name} depends on {SERVER_CRATE} (as '{}'); nothing may depend on the server",
                dep.key
            ));
        } else if dep.runtime && !plant_crates.contains(&dep.package) {
            violations.push(format!(
                "{crate_name} has the runtime dependency '{}' outside the PlanT crates; only \
                 {SERVER_CRATE} may have third-party runtime dependencies",
                dep.package
            ));
        }
    }
    if violations.is_empty() && manifest.contains(SERVER_CRATE) {
        violations.push(format!("{crate_name}'s manifest mentions {SERVER_CRATE}"));
    }
    violations
}

/// The violations of a crate below the language layer: it names `plant-language`.
fn lower_violations(crate_name: &str, manifest: &str) -> Vec<String> {
    let mut violations = Vec::new();
    for dep in dependencies(manifest) {
        if dep.package == LANGUAGE_CRATE || dep.key == LANGUAGE_CRATE {
            violations.push(format!(
                "{crate_name} depends on {LANGUAGE_CRATE}; the language layer sits above every \
                 other library crate"
            ));
        }
    }
    if violations.is_empty() && manifest.contains(LANGUAGE_CRATE) {
        violations.push(format!("{crate_name}'s manifest mentions {LANGUAGE_CRATE}"));
    }
    violations
}

/// The violations of `plant-language`'s manifest: its runtime dependencies are not exactly the
/// three lower crates.
fn language_violations(manifest: &str) -> Vec<String> {
    let names = runtime_packages(manifest);
    let mut expected: Vec<String> = LOWER_CRATES.iter().map(ToString::to_string).collect();
    expected.sort();
    if names == expected {
        Vec::new()
    } else {
        vec![format!(
            "{LANGUAGE_CRATE}'s runtime dependencies must be exactly {expected:?}, found {names:?}"
        )]
    }
}

/// The violations of the server's manifest: it does not depend on the language layer, or it is
/// not marked unpublishable.
fn server_violations(manifest: &str) -> Vec<String> {
    let mut violations = Vec::new();
    if !runtime_packages(manifest)
        .iter()
        .any(|n| n == LANGUAGE_CRATE)
    {
        violations.push(format!(
            "{SERVER_CRATE} must have {LANGUAGE_CRATE} as a runtime dependency"
        ));
    }
    let publish_false = manifest.lines().any(|line| {
        line.split_once('=').is_some_and(|(key, value)| {
            key.trim() == "publish" && value.split('#').next().unwrap_or("").trim() == "false"
        })
    });
    if !publish_false {
        violations.push(format!("{SERVER_CRATE} must be marked `publish = false`"));
    }
    violations
}

fn members() -> Vec<String> {
    let members = workspace_members(&read(&rust_dir().join("Cargo.toml")));
    assert!(
        members.iter().any(|m| m == SERVER_CRATE) && members.iter().any(|m| m == LANGUAGE_CRATE),
        "the workspace members {members:?} must include {LANGUAGE_CRATE} and {SERVER_CRATE}"
    );
    members
}

fn library_crates() -> Vec<String> {
    members()
        .into_iter()
        .filter(|m| m != SERVER_CRATE)
        .collect()
}

fn assert_none(violations: &[String]) {
    assert!(violations.is_empty(), "{}", violations.join("\n"));
}

#[test]
fn no_library_crate_depends_on_the_server() {
    let libraries = library_crates();
    let violations: Vec<String> = libraries
        .iter()
        .flat_map(|name| library_violations(name, &read_manifest(name), &libraries))
        .filter(|v| v.contains("depends on") || v.contains("mentions"))
        .collect();
    assert_none(&violations);
}

#[test]
fn no_library_crate_has_a_runtime_dependency_outside_the_plant_crates() {
    let libraries = library_crates();
    let violations: Vec<String> = libraries
        .iter()
        .flat_map(|name| library_violations(name, &read_manifest(name), &libraries))
        .collect();
    assert_none(&violations);
}

#[test]
fn no_lower_crate_depends_on_the_language_layer() {
    let violations: Vec<String> = LOWER_CRATES
        .iter()
        .flat_map(|name| lower_violations(name, &read_manifest(name)))
        .collect();
    assert_none(&violations);
}

#[test]
fn the_language_layer_depends_only_on_the_three_lower_crates() {
    assert_none(&language_violations(&read_manifest(LANGUAGE_CRATE)));
}

#[test]
fn the_server_depends_on_the_language_layer_and_is_not_published() {
    assert_none(&server_violations(&read_manifest(SERVER_CRATE)));
}

// Guards on the checks themselves: each synthetic manifest breaks one rule and must be caught.

fn plant_crates() -> Vec<String> {
    LOWER_CRATES
        .iter()
        .chain(std::iter::once(&LANGUAGE_CRATE))
        .map(ToString::to_string)
        .collect()
}

const CLEAN_PLANNER: &str = "[package]\nname = \"plant-planner\"\n\n[dependencies]\n\
    plant-unification.workspace = true\nplant-fact-store = { workspace = true }\n\n\
    [dev-dependencies]\nserde.workspace = true\nproptest = \"1\"\n";

#[test]
fn a_clean_library_manifest_has_no_violation() {
    assert_none(&library_violations(
        "plant-planner",
        CLEAN_PLANNER,
        &plant_crates(),
    ));
    assert_none(&lower_violations("plant-planner", CLEAN_PLANNER));
}

#[test]
fn the_dependency_reader_sees_a_planted_dependency() {
    let planted =
        "[package]\nname = \"x\"\n\n[dev-dependencies]\nplant-language.workspace = true\n";
    assert_eq!(
        dependencies(planted),
        vec![Dependency {
            key: "plant-language".into(),
            package: "plant-language".into(),
            runtime: false,
        }]
    );
    assert_eq!(lower_violations("x", planted).len(), 1);
}

#[test]
fn a_library_naming_the_server_in_any_table_form_is_caught() {
    let forms = [
        "[dependencies]\nplant-language-server.workspace = true\n",
        "[dev-dependencies]\nplant-language-server = { path = \"../plant-language-server\" }\n",
        "[build-dependencies]\nplant-language-server = \"0.2\"\n",
        "[target.'cfg(unix)'.dev-dependencies]\nplant-language-server.workspace = true\n",
        "[dev-dependencies.plant-language-server]\nworkspace = true\n",
        "[dev-dependencies]\nlsp = { package = \"plant-language-server\", path = \"x\" }\n",
        "[dev-dependencies]\nlsp.package = \"plant-language-server\"\n",
        "[dependencies.lsp]\npackage = \"plant-language-server\"\n",
    ];
    for form in forms {
        let manifest = format!("{CLEAN_PLANNER}\n{form}");
        let violations = library_violations("plant-planner", &manifest, &plant_crates());
        assert!(
            violations.iter().any(|v| v.contains(SERVER_CRATE)),
            "not caught: {form:?} gave {violations:?}"
        );
    }
}

#[test]
fn a_library_with_a_third_party_runtime_dependency_is_caught() {
    let forms = [
        ("[dependencies]\nserde.workspace = true\n", "serde"),
        ("[dependencies]\nlsp-types = \"0.97\"\n", "lsp-types"),
        ("[dependencies.ec4rs]\nversion = \"1\"\n", "ec4rs"),
        (
            "[target.'cfg(windows)'.dependencies]\nwinapi = \"0.3\"\n",
            "winapi",
        ),
        // A rename that borrows a PlanT crate's name must not hide the real crate.
        (
            "[dependencies]\nplant-fact-store = { package = \"serde\", version = \"1\" }\n",
            "serde",
        ),
        (
            "[dependencies.plant-fact-store]\npackage = \"serde\"\n",
            "serde",
        ),
    ];
    for (form, culprit) in forms {
        // Appended as a second table: the reader must not merge it with the clean one.
        let manifest = format!("{CLEAN_PLANNER}\n{form}");
        let violations = library_violations("plant-planner", &manifest, &plant_crates());
        assert!(
            violations
                .iter()
                .any(|v| v.contains(&format!("'{culprit}'"))),
            "not caught: {form:?} gave {violations:?}"
        );
    }
}

#[test]
fn a_third_party_dev_dependency_is_allowed() {
    let manifest = format!("{CLEAN_PLANNER}\n[dev-dependencies.criterion]\nversion = \"0.5\"\n");
    assert_none(&library_violations(
        "plant-planner",
        &manifest,
        &plant_crates(),
    ));
}

#[test]
fn a_language_layer_with_an_extra_or_missing_dependency_is_caught() {
    let exact = "[dependencies]\nplant-unification.workspace = true\n\
        plant-fact-store.workspace = true\nplant-planner.workspace = true\n";
    assert_none(&language_violations(exact));
    assert_eq!(
        language_violations(&format!("{exact}serde.workspace = true\n")).len(),
        1
    );
    assert_eq!(
        language_violations(&exact.replace("plant-planner.workspace = true\n", "")).len(),
        1
    );
}

#[test]
fn a_server_without_the_language_layer_or_publish_false_is_caught() {
    let good = "[package]\nname = \"plant-language-server\"\npublish = false\n\n\
        [dependencies]\nplant-language.workspace = true\nlsp-types.workspace = true\n";
    assert_none(&server_violations(good));
    let no_language = good.replace("plant-language.workspace = true\n", "");
    assert_eq!(server_violations(&no_language).len(), 1);
    let only_dev = no_language.replace(
        "[dependencies]",
        "[dev-dependencies]\nplant-language.workspace = true\n\n[dependencies]",
    );
    assert_eq!(server_violations(&only_dev).len(), 1);
    assert_eq!(
        server_violations(&good.replace("publish = false\n", "")).len(),
        1
    );
    assert_eq!(
        server_violations(&good.replace("publish = false", "publish = true")).len(),
        1
    );
}

#[test]
fn the_workspace_members_are_read_by_crate_directory() {
    let manifest = "[workspace]\nresolver = \"3\"\nmembers = [\n    \"crates/a\",\n    \
        \"crates/plant-x\",\n]\n\n[workspace.package]\n";
    assert_eq!(workspace_members(manifest), vec!["a", "plant-x"]);
}

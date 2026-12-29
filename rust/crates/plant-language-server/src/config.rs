//! Lint configuration from `.editorconfig` properties: a pure mapping from property names and
//! values to a [`LintConfig`].
//!
//! Finding and reading the `.editorconfig` files that apply to a document is the shell's job
//! (`server`). This module only interprets the properties it is handed:
//!
//! - `plant_diagnostic.<ID>.severity`: `none`, `suggestion`, `warning`, or `error`;
//! - `plant_diagnostic.<ID>.excluded_predicates`: a comma-separated list of `name/arity`.
//!
//! Keys are case-insensitive, as `EditorConfig` keys are, so `PLANT001` and `plant001` are the
//! same ID. A malformed value is ignored, leaving the default, and returned as a
//! [`ConfigProblem`] for the shell to log. Load errors are never configurable.

use std::collections::BTreeSet;
use std::fmt;

/// A lint: one of the stable IDs `PLANT001` through `PLANT006`.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub enum Lint {
    /// `PLANT001`: a needed or queried predicate that nothing supplies.
    UnsuppliedPredicate,
    /// `PLANT002`: an added predicate that nothing reads.
    UnreadEffect,
    /// `PLANT003`: a dropped predicate that nothing supplies.
    PointlessDrop,
    /// `PLANT004`: a functor used with an arity other than its most frequent one.
    ArityMismatch,
    /// `PLANT005`: an initial fact that nothing reads.
    UnreadFact,
    /// `PLANT006`: a limit on a predicate that nothing supplies.
    PointlessLimit,
}

impl Lint {
    /// Every lint, in ID order.
    pub const ALL: [Self; 6] = [
        Self::UnsuppliedPredicate,
        Self::UnreadEffect,
        Self::PointlessDrop,
        Self::ArityMismatch,
        Self::UnreadFact,
        Self::PointlessLimit,
    ];

    /// The stable ID, such as `PLANT001`.
    #[must_use]
    pub const fn id(self) -> &'static str {
        match self {
            Self::UnsuppliedPredicate => "PLANT001",
            Self::UnreadEffect => "PLANT002",
            Self::PointlessDrop => "PLANT003",
            Self::ArityMismatch => "PLANT004",
            Self::UnreadFact => "PLANT005",
            Self::PointlessLimit => "PLANT006",
        }
    }

    /// The lint whose ID is `id`, compared case-insensitively.
    #[must_use]
    pub fn from_id(id: &str) -> Option<Self> {
        Self::ALL
            .into_iter()
            .find(|lint| lint.id().eq_ignore_ascii_case(id))
    }

    const fn index(self) -> usize {
        self as usize
    }
}

impl fmt::Display for Lint {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(self.id())
    }
}

/// How a reported diagnostic is shown.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum Severity {
    /// An error. Load errors always have this severity.
    Error,
    /// A warning: every lint's default.
    Warning,
    /// Information: the `suggestion` value.
    Information,
}

/// A predicate: a functor name and an arity.
pub type PredicateKey = (String, usize);

/// One lint's configuration.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct LintSetting {
    severity: Option<Severity>,
    excluded: BTreeSet<PredicateKey>,
}

impl LintSetting {
    /// The severity to report with, or `None` when the lint is turned off.
    #[must_use]
    pub fn severity(&self) -> Option<Severity> {
        self.severity
    }

    /// Whether the lint is never reported for `name/arity`.
    #[must_use]
    pub fn excludes(&self, name: &str, arity: usize) -> bool {
        self.excluded.contains(&(name.to_owned(), arity))
    }
}

impl Default for LintSetting {
    fn default() -> Self {
        Self {
            severity: Some(Severity::Warning),
            excluded: BTreeSet::new(),
        }
    }
}

/// Every lint's configuration. The default reports every lint as a warning, excluding nothing.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct LintConfig {
    settings: [LintSetting; Lint::ALL.len()],
}

/// A property value the configuration ignored.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ConfigProblem {
    /// The property's key, as given.
    pub key: String,
    /// The value, or the malformed part of it.
    pub value: String,
    /// Why it was ignored.
    pub reason: String,
}

impl fmt::Display for ConfigProblem {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(
            f,
            "ignored `{}` in `{} = …`: {}",
            self.value, self.key, self.reason
        )
    }
}

const PREFIX: &str = "plant_diagnostic.";

impl LintConfig {
    /// One lint's setting.
    #[must_use]
    pub fn setting(&self, lint: Lint) -> &LintSetting {
        &self.settings[lint.index()]
    }

    /// Builds the configuration from `.editorconfig` properties, in any order. Properties outside
    /// the `plant_diagnostic.` prefix are not this server's and are skipped. A malformed value is
    /// ignored and returned as a problem; the other properties, and the other entries of a list,
    /// still apply. The value `unset` (any case) leaves the default.
    pub fn from_properties<'a>(
        properties: impl IntoIterator<Item = (&'a str, &'a str)>,
    ) -> (Self, Vec<ConfigProblem>) {
        let mut config = Self::default();
        let mut problems = Vec::new();
        for (key, value) in properties {
            config.apply(key, value.trim(), &mut problems);
        }
        (config, problems)
    }

    fn apply(&mut self, key: &str, value: &str, problems: &mut Vec<ConfigProblem>) {
        let lowered = key.to_ascii_lowercase();
        let Some(rest) = lowered.strip_prefix(PREFIX) else {
            return;
        };
        let mut problem = |value: &str, reason: String| {
            problems.push(ConfigProblem {
                key: key.to_owned(),
                value: value.to_owned(),
                reason,
            });
        };
        let Some((id, property)) = rest.split_once('.') else {
            return;
        };
        let Some(lint) = Lint::from_id(id) else {
            problem(id, "not a lint ID (PLANT001 to PLANT006)".to_owned());
            return;
        };
        if value.eq_ignore_ascii_case("unset") {
            return;
        }
        let setting = &mut self.settings[lint.index()];
        match property {
            "severity" => match parse_severity(value) {
                Some(level) => setting.severity = level.severity(),
                None => problem(
                    value,
                    "not a severity (none, suggestion, warning, or error)".to_owned(),
                ),
            },
            "excluded_predicates" => {
                for entry in value.split(',').map(str::trim) {
                    if entry.is_empty() {
                        continue;
                    }
                    match parse_predicate(entry) {
                        Some(key) => {
                            setting.excluded.insert(key);
                        }
                        None => problem(entry, "not a `name/arity` entry".to_owned()),
                    }
                }
            }
            _ => problem(
                property,
                "not a lint property (severity or excluded_predicates)".to_owned(),
            ),
        }
    }
}

/// A recognized `severity` value: off (`none`) or reported with a severity.
enum Level {
    Off,
    On(Severity),
}

impl Level {
    fn severity(self) -> Option<Severity> {
        match self {
            Self::Off => None,
            Self::On(severity) => Some(severity),
        }
    }
}

/// The level `value` names, or `None` when it names none.
fn parse_severity(value: &str) -> Option<Level> {
    match value.to_ascii_lowercase().as_str() {
        "none" => Some(Level::Off),
        "suggestion" => Some(Level::On(Severity::Information)),
        "warning" => Some(Level::On(Severity::Warning)),
        "error" => Some(Level::On(Severity::Error)),
        _ => None,
    }
}

fn parse_predicate(entry: &str) -> Option<PredicateKey> {
    let (name, arity) = entry.rsplit_once('/')?;
    let valid_name = !name.is_empty()
        && !name
            .chars()
            .any(|character| character.is_whitespace() || character == '/');
    let valid_arity = !arity.is_empty() && arity.bytes().all(|byte| byte.is_ascii_digit());
    if !valid_name || !valid_arity {
        return None;
    }
    Some((name.to_owned(), arity.parse().ok()?))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn config(properties: &[(&str, &str)]) -> (LintConfig, Vec<ConfigProblem>) {
        LintConfig::from_properties(properties.iter().copied())
    }

    #[test]
    fn the_default_reports_every_lint_as_a_warning() {
        let (config, problems) = config(&[]);
        assert_eq!(problems, []);
        for lint in Lint::ALL {
            assert_eq!(config.setting(lint).severity(), Some(Severity::Warning));
        }
    }

    #[test]
    fn none_suppresses() {
        let (config, problems) = config(&[("plant_diagnostic.plant005.severity", "none")]);
        assert_eq!(problems, []);
        assert_eq!(config.setting(Lint::UnreadFact).severity(), None);
        assert_eq!(
            config.setting(Lint::UnreadEffect).severity(),
            Some(Severity::Warning)
        );
    }

    #[test]
    fn suggestion_maps_to_information_and_error_to_error() {
        let (config, _) = config(&[
            ("plant_diagnostic.plant001.severity", "suggestion"),
            ("PLANT_DIAGNOSTIC.PLANT002.SEVERITY", "Error"),
        ]);
        assert_eq!(
            config.setting(Lint::UnsuppliedPredicate).severity(),
            Some(Severity::Information)
        );
        assert_eq!(
            config.setting(Lint::UnreadEffect).severity(),
            Some(Severity::Error)
        );
    }

    #[test]
    fn an_unknown_value_keeps_the_default_and_is_reported() {
        let (config, problems) = config(&[("plant_diagnostic.plant003.severity", "silent")]);
        assert_eq!(
            config.setting(Lint::PointlessDrop).severity(),
            Some(Severity::Warning)
        );
        assert_eq!(problems.len(), 1);
        assert_eq!(problems[0].value, "silent");
    }

    #[test]
    fn unset_keeps_the_default_silently() {
        let (config, problems) = config(&[("plant_diagnostic.plant003.severity", "unset")]);
        assert_eq!(problems, []);
        assert_eq!(
            config.setting(Lint::PointlessDrop).severity(),
            Some(Severity::Warning)
        );
    }

    #[test]
    fn a_malformed_entry_is_skipped_while_the_others_apply() {
        let (config, problems) = config(&[(
            "plant_diagnostic.plant002.excluded_predicates",
            " felled/1 , broken, log / 1,, x/one, hasAxe/0",
        )]);
        let setting = config.setting(Lint::UnreadEffect);
        assert!(setting.excludes("felled", 1));
        assert!(!setting.excludes("log", 1));
        assert!(setting.excludes("hasAxe", 0));
        assert!(!setting.excludes("felled", 0));
        let skipped: Vec<_> = problems.iter().map(|p| p.value.as_str()).collect();
        // Whitespace around an entry is ignored, but not inside it.
        assert_eq!(skipped, ["broken", "log / 1", "x/one"]);
        // Exclusions belong to their lint only.
        assert!(!config.setting(Lint::UnreadFact).excludes("felled", 1));
    }

    #[test]
    fn other_properties_are_not_ours() {
        let (config, problems) = config(&[("indent_style", "space"), ("dotnet_x.y", "z")]);
        assert_eq!(problems, []);
        assert_eq!(config, LintConfig::default());
    }

    #[test]
    fn an_unknown_lint_id_is_reported() {
        let (config, problems) = config(&[("plant_diagnostic.plant999.severity", "none")]);
        assert_eq!(config, LintConfig::default());
        assert_eq!(problems.len(), 1);
    }
}

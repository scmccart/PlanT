//! Shared by the runner's own tests: made-up outcomes and worlds, and scratch copies of the
//! fixture held in memory. Nothing here writes a file.

use planter_planner::PlanningFailureKind;

use crate::fixture::{
    Answer, Bounds, Configuration, File, Measurement, Options, ReferenceGoal, Snapshot, TypeFolder,
    World, read_fixture,
};
use crate::planning::{Observation, Outcome};
use crate::run::SummarySink;
use crate::shell::{fixture_root, read_snapshot};

pub const BOUNDS: Bounds = Bounds {
    max_iterations: 1000,
    max_nodes_created: 100_000,
};

pub fn names(goal: &[&str]) -> Vec<String> {
    goal.iter().map(ToString::to_string).collect()
}

// `None` is what a goal that holds at the start has, so every made-up call is an `Option`.
#[allow(clippy::unnecessary_wraps)]
fn observed(outcome: Outcome, nodes_expanded: u64, nodes_created: u64) -> Option<Observation> {
    Some(Observation {
        outcome,
        nodes_expanded,
        nodes_created,
    })
}

pub fn solved_in(cost: u32, expanded: u64, created: u64) -> Option<Observation> {
    let cost = f64::from(cost);
    observed(Outcome::Solved { cost }, expanded, created)
}

pub fn solved(cost: u32) -> Option<Observation> {
    solved_in(cost, 1, 2)
}

pub fn failed_in(kind: PlanningFailureKind, expanded: u64, created: u64) -> Option<Observation> {
    observed(Outcome::Failed(kind), expanded, created)
}

pub fn failed(kind: PlanningFailureKind) -> Option<Observation> {
    failed_in(kind, 1, 2)
}

pub fn invalid_in(expanded: u64, created: u64) -> Option<Observation> {
    let detail = "preconditionsNotMet";
    observed(Outcome::InvalidPlan { detail }, expanded, created)
}

fn reference(goal: &[&str], answer: Answer) -> ReferenceGoal {
    ReferenceGoal {
        goal: names(goal),
        answer,
    }
}

pub fn can(goal: &[&str], least_cost: u64) -> ReferenceGoal {
    reference(goal, Answer::Solvable { least_cost })
}

pub fn cannot(goal: &[&str]) -> ReferenceGoal {
    reference(goal, Answer::Impossible)
}

pub fn at_start(goal: &[&str]) -> ReferenceGoal {
    reference(goal, Answer::HoldsAtStart)
}

/// A world with made-up reference goals; its text is never loaded.
pub fn world(kind: &str, problem: &str, model: &str, goals: &[ReferenceGoal]) -> World {
    World {
        world: format!("{problem}.{model}"),
        kind: kind.to_string(),
        problem: problem.to_string(),
        model: model.to_string(),
        text: String::new(),
        uses_numbers: false,
        goals: goals.to_vec(),
        baseline: None,
    }
}

/// A measurement of made-up worlds under one configuration for each of `configurations`.
pub fn measurement(configurations: &[&str], worlds: Vec<World>) -> Measurement {
    Measurement {
        bounds: BOUNDS,
        configurations: configurations
            .iter()
            .map(|name| Configuration {
                name: (*name).to_string(),
                options: Options::default(),
            })
            .collect(),
        worlds,
    }
}

pub fn file(name: &str, text: &str) -> File {
    File {
        name: name.to_string(),
        bytes: text.as_bytes().to_vec(),
    }
}

/// A copy of the real fixture that keeps only the named worlds.
pub fn scratch(worlds: &[&str]) -> Snapshot {
    let real = read_snapshot(&fixture_root());
    let belongs = |file: &File| {
        worlds
            .iter()
            .any(|name| file.name.starts_with(&format!("{name}.")))
    };
    let folders: Vec<TypeFolder> = real
        .folders
        .into_iter()
        .map(|mut folder| {
            folder.files.retain(belongs);
            folder
        })
        .filter(|folder| !folder.files.is_empty())
        .collect();
    Snapshot {
        files: real.files,
        folders,
    }
}

/// `snapshot` with the file at `path` replaced, added, or (with `None`) removed.
pub fn edit(snapshot: &Snapshot, path: &str, text: Option<&str>) -> Snapshot {
    let mut changed = snapshot.clone();
    let (files, name) = match path.split_once('/') {
        None => (&mut changed.files, path),
        Some((folder, name)) => {
            if !changed.folders.iter().any(|known| known.name == folder) {
                changed.folders.push(TypeFolder {
                    name: folder.to_string(),
                    files: Vec::new(),
                    folders: Vec::new(),
                });
            }
            let folder = changed
                .folders
                .iter_mut()
                .find(|known| known.name == folder)
                .expect("the folder was just added");
            (&mut folder.files, name)
        }
    };
    files.retain(|file| file.name != name);
    files.extend(text.map(|text| self::file(name, text)));
    changed
}

/// The text of the file at `path`, which must exist.
pub fn read(snapshot: &Snapshot, path: &str) -> String {
    let (files, name) = match path.split_once('/') {
        None => (&snapshot.files, path),
        Some((folder, name)) => {
            let folder = snapshot.folders.iter().find(|known| known.name == folder);
            (&folder.expect("the folder exists").files, name)
        }
    };
    let found = files.iter().find(|file| file.name == name);
    let bytes = found
        .unwrap_or_else(|| panic!("no file {path}"))
        .bytes
        .clone();
    String::from_utf8(bytes).expect("the fixture is UTF-8")
}

/// The measurement of a fixture that must be sound.
pub fn sound(snapshot: &Snapshot) -> Measurement {
    let reading = read_fixture(snapshot);
    assert!(reading.faults.is_empty(), "{:?}", reading.faults);
    reading
        .measurement
        .expect("a sound fixture can be measured")
}

/// A sink that keeps what it is given.
#[derive(Default)]
pub struct MemorySink {
    pub text: Option<String>,
}

impl SummarySink for MemorySink {
    fn clear(&mut self) -> std::io::Result<()> {
        self.text = None;
        Ok(())
    }

    fn write(&mut self, text: &str) -> std::io::Result<()> {
        self.text = Some(text.to_string());
        Ok(())
    }
}

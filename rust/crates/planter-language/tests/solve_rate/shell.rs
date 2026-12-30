//! The effects of the measurement: reading the fixture folder, planning on several threads, and
//! writing the summary.

use std::fs;
use std::io;
use std::path::{Path, PathBuf};
use std::thread::available_parallelism;

use crate::fixture::{File, Snapshot, TypeFolder};
use crate::planning::{Observation, Task, plan_task};
use crate::run::{SummarySink, in_lanes};

/// The most worlds planned at once.
const MAX_THREADS: usize = 4;

/// The shared fixture, read in place.
pub fn fixture_root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../fixtures/solve-rate")
}

/// Where this port writes its summary: under the workspace's build output.
fn summary_path() -> PathBuf {
    Path::new(env!("CARGO_TARGET_TMPDIR")).join("solve-rate/summary.json")
}

/// The files and the folder names directly in `folder`, each in name order.
fn entries(folder: &Path) -> (Vec<File>, Vec<String>) {
    let unreadable =
        |error: io::Error| -> ! { panic!("cannot read {}: {error}", folder.display()) };
    let mut files = Vec::new();
    let mut folders = Vec::new();
    for entry in fs::read_dir(folder).unwrap_or_else(|error| unreadable(error)) {
        let entry = entry.unwrap_or_else(|error| unreadable(error));
        let name = entry.file_name().to_string_lossy().into_owned();
        let path = entry.path();
        if path.is_dir() {
            folders.push(name);
        } else {
            let bytes = fs::read(&path).unwrap_or_else(|error| unreadable(error));
            files.push(File { name, bytes });
        }
    }
    files.sort_by(|a, b| a.name.cmp(&b.name));
    folders.sort();
    (files, folders)
}

/// Reads the fixture folder into a value.
pub fn read_snapshot(root: &Path) -> Snapshot {
    let (files, names) = entries(root);
    let folders = names
        .into_iter()
        .map(|name| {
            let (files, folders) = entries(&root.join(&name));
            TypeFolder {
                name,
                files,
                folders,
            }
        })
        .collect();
    Snapshot { files, folders }
}

/// Plans the tasks a few at a time, on no more threads than there are cores.
pub fn plan_in_threads(tasks: &[Task]) -> Vec<Vec<Observation>> {
    let cores = available_parallelism().map_or(1, std::num::NonZero::get);
    in_lanes(tasks, MAX_THREADS.min(cores), plan_task)
}

/// The summary file.
pub struct SummaryFile {
    path: PathBuf,
}

impl SummaryFile {
    pub fn new() -> Self {
        Self {
            path: summary_path(),
        }
    }
}

impl SummarySink for SummaryFile {
    fn clear(&mut self) -> io::Result<()> {
        match fs::remove_file(&self.path) {
            Err(error) if error.kind() != io::ErrorKind::NotFound => Err(error),
            _ => Ok(()),
        }
    }

    fn write(&mut self, text: &str) -> io::Result<()> {
        if let Some(folder) = self.path.parent() {
            fs::create_dir_all(folder)?;
        }
        fs::write(&self.path, text)
    }
}

//! Finding the shared corpus on disk.

use std::path::{Path, PathBuf};

/// Resolves the corpus root the same way every other test target in this crate does:
/// `{CARGO_MANIFEST_DIR}/../../../corpus`.
#[must_use]
pub fn corpus_root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../../corpus")
}

/// Walks `corpus_root` for `**/*.json`, pairing each file with its path relative to the root
/// (e.g. `Domains/firewood-basic.json`), sorted by ordinal (byte) ordering over that relative
/// path — matching `CorpusTests.ScenarioFiles`'s `StringComparer.Ordinal` sort.
#[must_use]
pub fn collect_scenario_files(corpus_root: &Path) -> Vec<(String, PathBuf)> {
    let mut files: Vec<(String, PathBuf)> = Vec::new();
    collect_scenario_files_into(corpus_root, corpus_root, &mut files);
    files.sort_by(|(a, _), (b, _)| a.as_bytes().cmp(b.as_bytes()));
    files
}

fn collect_scenario_files_into(root: &Path, dir: &Path, out: &mut Vec<(String, PathBuf)>) {
    let Ok(entries) = std::fs::read_dir(dir) else {
        return;
    };

    for entry in entries.flatten() {
        let path = entry.path();
        if path.is_dir() {
            collect_scenario_files_into(root, &path, out);
        } else if path.extension().is_some_and(|ext| ext == "json") {
            let relative = path
                .strip_prefix(root)
                .unwrap_or(&path)
                .to_string_lossy()
                .replace('\\', "/");
            out.push((relative, path));
        }
    }
}

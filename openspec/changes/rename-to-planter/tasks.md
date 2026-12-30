# Tasks

No behaviour changes, so no corpus case is added. The existing cases must pass with their data unchanged.

## 1. Rename

- [x] 1.1 Write the script and run it. Verify: `git diff` of `corpus/` and `fixtures/` shows changes only in prose, and no `.plant` file changes other than in comments.
- [x] 1.2 Regenerate what is generated: the plugin packages and marketplace, `Cargo.lock`, the npm lockfiles. Run each formatter.
- [x] 1.3 .NET: build without warnings, all tests, format, the examples run.
- [x] 1.4 Rust: workspace tests, clippy, format, and the installer's end-to-end test.
- [x] 1.5 TypeScript, the release tool, the solve-rate tool, the visualizer and the plugin tools: tests, checks, lint, format; `check` and `check-guide` pass with unchanged records.
- [x] 1.6 Search for the old name in every spelling. Verify: each remaining occurrence is of a kept kind; list the kinds with counts in the pull request.

## 2. By hand

- [x] 2.1 A test that a state saved before the rename loads. Verify: it uses the existing `plant-state` fixture, unchanged.
- [x] 2.2 The installers' message for versions below 0.4.0, with a test for each installer.
- [x] 2.3 `docs/guide/upgrading.md`: the tables of old and new names, what does not change, and how to replace the plugin.
- [x] 2.4 `docs/guide/releasing.md`: publishing an old version again. A sentence on the former name in `README.md`.
- [x] 2.5 Accept ADR-0023, and add it to the documentation map in `CLAUDE.md`.
- [ ] 2.6 Compare the .NET benchmarks with the code before the rename, with the namespace mapped, on a quiet machine. Verify: no breach of the regression threshold.

## 3. Merge

- [ ] 3.1 The owner renames the repository on GitHub and changes the nuget.org policy. Then merge, and point local clones at the new address.
- [ ] 3.2 Move the benchmark pin to the merge commit, in a pull request that explains why. Verify: a run of the benchmark workflow compares every benchmark.
- [ ] 3.3 Change `publish-to-nuget-org` (#63) to the new names.

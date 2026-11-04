# Spec Delta

## MODIFIED Requirements

### Requirement: Every corpus case runs in the normal test run
The corpus SHALL live at the repository root, outside any language folder, as the single source of behavioral truth for every implementation. Each implementation's test suite SHALL load and run every corpus case from that shared location without copying or transforming it, discover new files automatically, and fail with a message naming the case and the divergence on a mismatch.

#### Scenario: Mismatch fails the build
- **WHEN** a scenario's actual outcome diverges from its expectation
- **THEN** the test fails with a message naming the scenario and the divergence

#### Scenario: New file discovered
- **WHEN** a new corpus file is added
- **THEN** it is run without any runner code change

#### Scenario: Corpus lives outside any language folder
- **WHEN** the repository layout is inspected
- **THEN** the corpus data and its format documentation are at the repository root, not inside any language implementation's folder

#### Scenario: Relocation loses no coverage
- **WHEN** the corpus is moved to its shared location
- **THEN** the .NET scenario runner consumes it from there and the number of corpus files and executed tests equals the pre-move baseline

#### Scenario: Another implementation reuses the corpus
- **WHEN** a new language implementation points its runner at the shared corpus
- **THEN** it runs the same files without copying them into its own folder

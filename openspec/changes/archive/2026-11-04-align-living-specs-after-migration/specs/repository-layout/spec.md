## MODIFIED Requirements

### Requirement: CI validates each language independently
Each language SHALL have its own validation workflow, path-filtered to its own folder plus the shared inputs it depends on (`corpus/**`, `fixtures/**`, and the workflow file itself). A change confined to one language's folder SHALL trigger only that language's workflow, and a change to the shared corpus or fixtures SHALL trigger every language's workflow. The release tool SHALL have its own `release-tool-validation` workflow, path-filtered to `tools/release/**` and the version files it reads.

#### Scenario: Single-language change
- **WHEN** a change touches only files under one language folder
- **THEN** that language's validation workflow runs and no other language's validation workflow does

#### Scenario: Corpus change
- **WHEN** a change touches the shared scenario corpus or the shared fixtures
- **THEN** every language's validation workflow runs

#### Scenario: Documentation-only change
- **WHEN** a change touches only documentation
- **THEN** no language validation workflow runs

#### Scenario: Release-tool change
- **WHEN** a change touches only files under `tools/release/`
- **THEN** the `release-tool-validation` workflow runs and no language validation workflow runs

## ADDED Requirements

### Requirement: The Rust workspace is self-contained, buildable, and encodes the layering
The `rust/` folder SHALL contain a self-contained, buildable Cargo workspace whose crate dependency graph encodes the layering contract (unification engine depends on nothing; fact store only on unification; planner on both), with formatting and lint checks configured and passing and its full test suite running green.

#### Scenario: Workspace gates pass
- **WHEN** the workspace build, test, lint (warnings denied), and format checks run
- **THEN** all pass

#### Scenario: Crate graph encodes the layering
- **WHEN** the crate dependencies are inspected
- **THEN** the unification crate has no internal dependencies, the fact-store crate depends only on it, and the planner crate depends on both

### Requirement: The TypeScript project is self-contained, buildable, and encodes the layering
The `typescript/` folder SHALL contain a self-contained project that type-checks, formats, and lints cleanly under pinned toolchain configuration, with its full test suite running green and modules encoding the layering contract (unification imports nothing from the other layers; fact store only unification; planner both).

#### Scenario: Project gates pass
- **WHEN** the type-check, test, format-check, and lint commands run
- **THEN** all pass

## REMOVED Requirements

### Requirement: The Rust skeleton is buildable and encodes the layering
**Reason**: The Rust port is complete; a skeleton with placeholder tests no longer describes `rust/`.
**Migration**: See "The Rust workspace is self-contained, buildable, and encodes the layering", which keeps the gates and the crate-graph layering and requires the full test suite instead of placeholder tests.

### Requirement: The TypeScript skeleton is buildable
**Reason**: The TypeScript port is complete; a skeleton with placeholder tests no longer describes `typescript/`.
**Migration**: See "The TypeScript project is self-contained, buildable, and encodes the layering", which keeps the gates and module layering and requires the full test suite instead of placeholder tests.

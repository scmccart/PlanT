# repository-layout Specification

## Purpose
The multi-language repository layout: each implementation in its own self-contained root folder, a shared root contract of documentation, scenario corpus, and fixtures, each language folder a self-contained buildable workspace that encodes the layering, and per-language path-filtered validation.

## Requirements

### Requirement: Each language lives in its own self-contained folder
The repository root SHALL contain `dotnet/`, `rust/`, and `typescript/` implementation folders, and building or testing one language SHALL NOT require the toolchain of another. Nothing under one language folder SHALL reference another language folder.

#### Scenario: Build one language in isolation
- **WHEN** a developer builds and tests the Rust implementation on a machine without the .NET or TypeScript toolchains
- **THEN** the build and tests succeed

#### Scenario: No cross-language references
- **WHEN** the contents of any language folder are inspected
- **THEN** they reference neither of the other language folders; the only shared inputs are the root documentation and the shared corpus

### Requirement: The shared contract stays at the repository root
The language-agnostic contract (ADRs, design documents, scope records, reference documentation) and the scenario corpus SHALL remain at the repository root and SHALL NOT be duplicated into any language folder. The top-level README SHALL explain the multi-language layout and point to each implementation and to the shared documentation.

#### Scenario: Newcomer orientation
- **WHEN** a newcomer reads the top-level README
- **THEN** it explains the layout and links each implementation and the shared documentation

#### Scenario: No duplicated contract
- **WHEN** a language folder is inspected
- **THEN** it contains no copy of the shared ADRs, designs, or corpus

### Requirement: Relocating the .NET implementation causes no regression
Moving the .NET library into `dotnet/` SHALL leave the published package unchanged in content, identity, and versioning; the full build, test suite, formatting check, and packaging pipeline SHALL pass from the new location; and file history SHALL be preserved as renames.

#### Scenario: Gates pass after the move
- **WHEN** the .NET build, tests, and formatting check run from `dotnet/`
- **THEN** they pass and the executed test count equals the pre-move baseline

#### Scenario: History preserved
- **WHEN** the history of a moved source file is followed
- **THEN** it shows the commits from before the move

#### Scenario: Package unchanged
- **WHEN** the package is produced from the new location
- **THEN** its content, identity, and versioning are unchanged by the move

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

### Requirement: Development-process agents cover every language
Every implementation SHALL have an engineer/tester agent pair with the same division of responsibility (engineer writes production code, tester authors and runs tests), the agent definitions SHALL be tracked in the repository, and agent definitions and repository guidance SHALL describe the multi-language layout rather than a .NET-only repository.

#### Scenario: Agent pair per language
- **WHEN** the tracked agent definitions are listed
- **THEN** each of the three implementations has an engineer and a tester agent

#### Scenario: No stale paths
- **WHEN** an agent definition or repository guidance file is inspected
- **THEN** it references no pre-move path and does not describe Planter as .NET-only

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

### Requirement: The agent plugin is validated independently
The agent plugin SHALL have its own `plugins-validation` workflow, path-filtered to the plugin's sources and generated output, its tooling, the marketplace catalog, the TypeScript sources of the loader that checks its examples, and the workflow file itself. A change confined to the plugin SHALL trigger no language validation workflow.

#### Scenario: Plugin change
- **WHEN** a change touches only the agent plugin's sources, generated output, or tooling
- **THEN** the `plugins-validation` workflow runs and no language validation workflow runs

#### Scenario: TypeScript source change
- **WHEN** a change touches the TypeScript sources under `typescript/src/`
- **THEN** both the TypeScript validation workflow and the `plugins-validation` workflow run

### Requirement: The visualizer is validated independently
The planner visualizer SHALL have its own `visualizer-validation` workflow, path-filtered to its own folder, the TypeScript sources it runs, and the workflow file itself. A change confined to the visualizer SHALL trigger no language validation workflow.

#### Scenario: Visualizer change
- **WHEN** a change touches only files under `tools/visualizer/`
- **THEN** the `visualizer-validation` workflow runs and no language validation workflow runs

#### Scenario: TypeScript source change
- **WHEN** a change touches the TypeScript sources under `typescript/src/`
- **THEN** both the TypeScript validation workflow and the `visualizer-validation` workflow run

### Requirement: The solve-rate tool is validated independently
The solve-rate tool SHALL have its own `solve-rate-validation` workflow, path-filtered to the tool's folder, the solve-rate fixture, the TypeScript sources the tool runs, and the workflow file itself. The workflow SHALL run the tool's tests and the staleness check of the recorded reference answers. A change confined to the tool SHALL trigger no language validation workflow.

#### Scenario: Tool change
- **WHEN** a change touches only files under `tools/solve-rate/`
- **THEN** the `solve-rate-validation` workflow runs and no language validation workflow runs

#### Scenario: Fixture change
- **WHEN** a change touches a file under `fixtures/solve-rate/`
- **THEN** the `solve-rate-validation` workflow and every language's validation workflow run

#### Scenario: TypeScript source change
- **WHEN** a change touches the TypeScript sources under `typescript/src/`
- **THEN** both the TypeScript validation workflow and the `solve-rate-validation` workflow run

### Requirement: The project has one name
The project SHALL be named Planter in every implementation, package, tool, agent plugin and current document. The former name, PlanT, SHALL remain only in dated records: ADRs written before the rename, archived changes, investigations, changelog entries of released versions, existing tags and releases, and text that explains the rename.

#### Scenario: Current material uses the name
- **WHEN** the repository is searched for the former name outside the dated records and the text that explains the rename
- **THEN** nothing is found

### Requirement: The rename keeps what users have written
The `.plant` file extension, the language identifier `plant`, the lint identifiers `PLANT001` onward with their `plant_diagnostic` settings, and the `plant-state` marker of saved states SHALL NOT change with the project's name.

#### Scenario: Saved state still loads
- **WHEN** a state saved by a version under the former name is loaded
- **THEN** it loads as the same state

#### Scenario: Existing world and settings still work
- **WHEN** a `.plant` file and an `.editorconfig` written for the former name are used with the renamed tools
- **THEN** the file loads, and its lint settings apply

## ADDED Requirements

### Requirement: The agent plugin is validated independently
The agent plugin SHALL have its own `plugins-validation` workflow, path-filtered to the plugin's sources and generated output, its tooling, the marketplace catalog, the TypeScript sources of the loader that checks its examples, and the workflow file itself. A change confined to the plugin SHALL trigger no language validation workflow.

#### Scenario: Plugin change
- **WHEN** a change touches only the agent plugin's sources, generated output, or tooling
- **THEN** the `plugins-validation` workflow runs and no language validation workflow runs

#### Scenario: TypeScript source change
- **WHEN** a change touches the TypeScript sources under `typescript/src/`
- **THEN** both the TypeScript validation workflow and the `plugins-validation` workflow run

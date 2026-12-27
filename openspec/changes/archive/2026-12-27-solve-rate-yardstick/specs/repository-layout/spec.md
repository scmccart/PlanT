# Spec Delta

## ADDED Requirements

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

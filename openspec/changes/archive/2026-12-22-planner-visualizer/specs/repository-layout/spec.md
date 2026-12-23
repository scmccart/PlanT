# Spec Delta

## ADDED Requirements

### Requirement: The visualizer is validated independently
The planner visualizer SHALL have its own `visualizer-validation` workflow, path-filtered to its own folder, the TypeScript sources it runs, and the workflow file itself. A change confined to the visualizer SHALL trigger no language validation workflow.

#### Scenario: Visualizer change
- **WHEN** a change touches only files under `tools/visualizer/`
- **THEN** the `visualizer-validation` workflow runs and no language validation workflow runs

#### Scenario: TypeScript source change
- **WHEN** a change touches the TypeScript sources under `typescript/src/`
- **THEN** both the TypeScript validation workflow and the `visualizer-validation` workflow run

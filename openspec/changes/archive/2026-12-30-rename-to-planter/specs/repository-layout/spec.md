# Spec Delta

## ADDED Requirements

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

## MODIFIED Requirements

### Requirement: Development-process agents cover every language
Every implementation SHALL have an engineer/tester agent pair with the same division of responsibility (engineer writes production code, tester authors and runs tests), the agent definitions SHALL be tracked in the repository, and agent definitions and repository guidance SHALL describe the multi-language layout rather than a .NET-only repository.

#### Scenario: Agent pair per language
- **WHEN** the tracked agent definitions are listed
- **THEN** each of the three implementations has an engineer and a tester agent

#### Scenario: No stale paths
- **WHEN** an agent definition or repository guidance file is inspected
- **THEN** it references no pre-move path and does not describe Planter as .NET-only

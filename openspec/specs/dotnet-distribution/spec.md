# dotnet-distribution Specification

## Purpose
The installable .NET package with a deliberate public API surface, plus the quick-start, worked example domains, API reference, and tutorials that take a user from installation to modeling their own domain.

## Requirements

### Requirement: Package installs with no extra configuration
The system SHALL ship PlanT as NuGet packages (`PlanT`, `PlanT.Storage`, `PlanT.Storage.Files`) published to the repository's GitHub Packages NuGet feed at the .NET release version, and SHALL reach a working plan with only the package reference once the feed is configured, with minimal documented dependencies and declared target frameworks and platforms. The version SHALL be declared in exactly one place, and no package SHALL override it.

#### Scenario: First plan from a package reference
- **WHEN** a user adds the package reference to a .NET project from the GitHub Packages feed and follows the quick-start
- **THEN** they obtain a working plan without further configuration

#### Scenario: Dependencies and targets documented
- **WHEN** a user inspects the package
- **THEN** its dependencies, supported target frameworks, and platforms are declared

#### Scenario: Version declared once
- **WHEN** a project under the .NET source tree declares its own version
- **THEN** the validation workflow fails, naming the file, because the single shared declaration is authoritative

#### Scenario: Release only through the release pull request
- **WHEN** a .NET release is published
- **THEN** it results from merging the release pull request, and no tag push alone triggers a release

### Requirement: Public API surface is intentional
The package SHALL expose only types meant for consumers, tracked by an API-surface analyzer, and SHALL carry a documented versioning policy.

#### Scenario: Unintended exposure is caught
- **WHEN** a change adds or removes a public member
- **THEN** the API analyzer flags it until the surface files are updated

#### Scenario: Versioning policy available
- **WHEN** a user reads the versioning guide
- **THEN** it states the compatibility policy for future releases

### Requirement: Quick-start reaches a first plan on one page
The documentation SHALL provide a quick-start that defines a small world, a few operators, and a goal, and produces a plan end to end.

#### Scenario: Quick-start produces a plan
- **WHEN** a user follows the quick-start
- **THEN** it ends with a plan for the stated goal

### Requirement: Worked domains teach modeling
The documentation SHALL provide complete worked domains (firewood, kettle boiling, blocks world) demonstrating states, operators, costs, and goals, including the failure paths: an unsolvable goal, a tripped bound, and a schema validation error.

#### Scenario: Failure paths shown
- **WHEN** a user studies the worked examples
- **THEN** they see what an unsolvable goal, a tripped bound, and a schema validation error look like and how to respond

### Requirement: Examples cannot rot
Example code SHALL compile and run as part of the build.

#### Scenario: Broken example fails the build
- **WHEN** an API change breaks an example
- **THEN** the build fails

### Requirement: Public API is documented and tutorials progress
Every public type and method SHALL have reference documentation with parameter descriptions and return semantics, and a tutorial progression SHALL cover a basic planning call, costs, candidate ordering, performance controls, and the simulate/validate execution loop.

#### Scenario: Undocumented public member rejected
- **WHEN** a public member lacks reference documentation
- **THEN** the build reports an error

#### Scenario: Conceptual model explained
- **WHEN** a user reads the concepts guide
- **THEN** facts, unification, and regression are explained well enough to model a new domain without reading the source

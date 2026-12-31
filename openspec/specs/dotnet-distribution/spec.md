# dotnet-distribution Specification

## Purpose
The installable .NET package with a deliberate public API surface, plus the quick-start, worked example domains, API reference, and tutorials that take a user from installation to modeling their own domain.

## Requirements

### Requirement: Package installs with no extra configuration
The system SHALL ship Planter as NuGet packages (`Planter`, `Planter.Storage`, `Planter.Storage.Files`) published to nuget.org and to the repository's GitHub Packages NuGet feed at the .NET release version. It SHALL reach a working plan with only the package reference, from nuget.org without any feed configuration or token, with minimal documented dependencies and declared target frameworks and platforms. The version SHALL be declared in exactly one place, and no package SHALL override it.

#### Scenario: First plan from a package reference
- **WHEN** a user adds the package reference to a new .NET project from nuget.org and follows the quick-start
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
The documentation SHALL provide a quick-start that defines a small world, a few operators, and a goal, and produces a plan end to end, and its first planning call SHALL set a wall-clock timeout and say that the default iteration cap bounds nodes, not time.

#### Scenario: Quick-start produces a plan
- **WHEN** a user follows the quick-start
- **THEN** it ends with a plan for the stated goal

#### Scenario: Quick-start shows a timeout
- **WHEN** a user reads the quick-start's first planning call
- **THEN** it passes a timeout option and the surrounding text says the default cap counts nodes expanded rather than elapsed time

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
Every public type and method SHALL have reference documentation with parameter descriptions and return semantics, and a tutorial progression SHALL cover a basic planning call, costs, candidate ordering, performance controls, and the simulate/validate execution loop. The tutorials SHALL describe every failure kind, and SHALL state cheapest plans and proof by exhaustion only for the strategies and settings that guarantee them.

#### Scenario: Undocumented public member rejected
- **WHEN** a public member lacks reference documentation
- **THEN** the build reports an error

#### Scenario: Conceptual model explained
- **WHEN** a user reads the concepts guide
- **THEN** facts, unification, the planning strategies and regression are explained well enough to model a new domain without reading the source

#### Scenario: Failure table is complete
- **WHEN** a user reads the performance-controls tutorial's failure table
- **THEN** it lists every planning failure kind, says which strategy each strategy-specific kind comes from, and says that exhaustion means no plan exists within the plan-length limit except under `backward` with selection revisits limited, with a pointer to the stated completeness boundary

#### Scenario: Cost tutorial does not promise optimality
- **WHEN** a user reads the costs tutorial
- **THEN** it promises the cheapest plan for no strategy that does not guarantee it: it says that `forward` returns the cheapest plan and that `forwardFast` and `backward` can return a dearer one, states the non-negative-cost requirement, and says that the estimate a cost function gives `backward` for an argument not yet known steers the search and must not be too high

#### Scenario: Example comments match the contract
- **WHEN** a user reads the failure-paths example
- **THEN** its comments say what exhaustion means under the strategy the example runs

### Requirement: Package READMEs work outside the repository
Each .NET package SHALL carry a README written for a reader of that package, and every link in it SHALL be absolute, so that it works on a package registry's page.

#### Scenario: README on nuget.org
- **WHEN** a user opens a package's page on nuget.org and follows a link of its README
- **THEN** the link leads to the page it names

#### Scenario: Relative link is caught
- **WHEN** a change puts a relative link in a package README
- **THEN** a test fails, naming the file and the link

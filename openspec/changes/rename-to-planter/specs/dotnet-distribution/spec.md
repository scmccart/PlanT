# Spec Delta

## MODIFIED Requirements

### Requirement: Package installs with no extra configuration
The system SHALL ship Planter as NuGet packages (`Planter`, `Planter.Storage`, `Planter.Storage.Files`) published to the repository's GitHub Packages NuGet feed at the .NET release version, and SHALL reach a working plan with only the package reference once the feed is configured, with minimal documented dependencies and declared target frameworks and platforms. The version SHALL be declared in exactly one place, and no package SHALL override it.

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

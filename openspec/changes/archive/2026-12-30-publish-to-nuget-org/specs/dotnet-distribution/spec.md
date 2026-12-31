# Spec Delta

## ADDED Requirements

### Requirement: Package READMEs work outside the repository
Each .NET package SHALL carry a README written for a reader of that package, and every link in it SHALL be absolute, so that it works on a package registry's page.

#### Scenario: README on nuget.org
- **WHEN** a user opens a package's page on nuget.org and follows a link of its README
- **THEN** the link leads to the page it names

#### Scenario: Relative link is caught
- **WHEN** a change puts a relative link in a package README
- **THEN** a test fails, naming the file and the link

## MODIFIED Requirements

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

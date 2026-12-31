# Spec Delta

## MODIFIED Requirements

### Requirement: .NET release publishes three NuGet packages
A .NET release SHALL publish `Planter`, `Planter.Storage`, and `Planter.Storage.Files` and their symbol packages to the repository's GitHub Packages NuGet feed and attach them to its GitHub Release, and publishing SHALL NOT start until the release's build and tests pass and a smoke test confirms the packed packages install and compile standalone against the documented quick-start.

#### Scenario: Install from feed
- **WHEN** a user installs any of the three packages from the feed
- **THEN** it is available at the .NET release version

#### Scenario: Gates precede publishing
- **WHEN** the build, tests, or smoke test fail
- **THEN** nothing is published

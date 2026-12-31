# Spec Delta

## ADDED Requirements

### Requirement: nuget.org publishing is a separate last step
Publishing to nuget.org SHALL run in a job of its own that starts only after the .NET release's tag, GitHub Release and GitHub Packages publish have succeeded. The job SHALL publish the packages that the release built and tested, without building or checking out anything. When the publishing account is not configured, the job SHALL be skipped and the rest of the release SHALL be unaffected.

#### Scenario: The tested packages are published
- **WHEN** the publish is approved
- **THEN** nuget.org receives the same package files that are attached to the GitHub Release of that run

#### Scenario: Publishing account not configured
- **WHEN** a .NET release runs in a repository without the publishing account's name
- **THEN** the nuget.org job is skipped and the release succeeds

#### Scenario: Publish is repeated
- **WHEN** the nuget.org job failed or was rejected, and is run again for the same version
- **THEN** the packages missing on nuget.org are published, those already there cause no failure, and no tag or version is created

### Requirement: nuget.org publishing is approved and stores no key
The nuget.org job SHALL run in a deployment environment that allows only the main branch and requires the owner's approval. It SHALL obtain a short-lived key through trusted publishing and SHALL be the only job able to do so. No nuget.org key SHALL be stored in the repository or its settings.

#### Scenario: Release waits for approval
- **WHEN** the .NET release job has succeeded and the approval has not been given
- **THEN** the version is tagged and on GitHub Packages, and nothing of it is on nuget.org

#### Scenario: Another branch cannot publish
- **WHEN** the release workflow is started from a branch other than main
- **THEN** the environment refuses the job, and nothing is published to nuget.org

### Requirement: nuget.org publishing is documented
The releasing guide SHALL explain how a nuget.org publish is approved, which settings outside the repository it depends on, and how to repeat one that failed. The .NET documentation SHALL explain how to install the packages from nuget.org.

#### Scenario: Maintainer recovers a nuget.org publish
- **WHEN** a maintainer reads the releasing guide after the nuget.org job failed
- **THEN** it says when to re-run the failed job and when to use the manual entry point

#### Scenario: Consumer installs without a token
- **WHEN** a .NET user reads the install steps
- **THEN** they give nuget.org first, with no feed or token to set up

## MODIFIED Requirements

### Requirement: .NET release publishes three NuGet packages
A .NET release SHALL publish `Planter`, `Planter.Storage`, and `Planter.Storage.Files` and their symbol packages to the repository's GitHub Packages NuGet feed and to nuget.org, and attach them to its GitHub Release, and publishing SHALL NOT start until the release's build and tests pass and a smoke test confirms the packed packages install and compile standalone against the documented quick-start. Prerelease packages of pull requests SHALL NOT be published to nuget.org.

#### Scenario: Install from feed
- **WHEN** a user installs any of the three packages from GitHub Packages, or from nuget.org once the publish there is approved
- **THEN** it is available at the .NET release version

#### Scenario: Gates precede publishing
- **WHEN** the build, tests, or smoke test fail
- **THEN** nothing is published

#### Scenario: Pull request packages stay off nuget.org
- **WHEN** a pull request publishes its prerelease packages
- **THEN** they are on GitHub Packages only

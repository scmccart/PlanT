# Proposal

## Why

`PlanT` cannot be used on nuget.org, because `plant` belongs to somebody else there. The name also promises a type parameter that the library never got. The version is below 1.0 and nothing is on a public registry yet, so this is the cheapest time to change it.

## What Changes

- **BREAKING**: PlanT becomes **Planter** in all three languages, the tools, the agent plugin and the current documents.

| Area | Old | New |
|---|---|---|
| .NET packages, assemblies, namespaces | `PlanT`, `PlanT.Storage`, `PlanT.Storage.Files` | `Planter`, `Planter.Storage`, `Planter.Storage.Files` |
| Rust crates and binary | `plant-unification`, `plant-fact-store`, `plant-planner`, `plant-language`, `plant-language-server` | the same with `planter-` |
| npm package | `@scmccart/plant` | `@scmccart/planter` |
| Plugin, its skills, its marketplace | `plant`, `plant-language`, `plant-embedding`, `plant-lsp`, `plant-plugins` | `planter`, `planter-language`, `planter-embedding`, `planter-lsp`, `planter-plugins` |
| Environment variables | `PLANT_…` | `PLANTER_…` |
| Repository | `scmccart/PlanT` | `scmccart/Planter` |

- Not changed, so that existing files keep working: the `.plant` extension, the language identifier `plant`, the lints `PLANT001` onward and `plant_diagnostic` settings, and the `plant-state` marker of saved states.
- Dated records keep the old name (ADR-0023, decision 4).
- No behaviour changes: the corpus, the fixtures and the recorded baselines stay as they are, apart from the name in their prose.

The new names were looked up on 2026-12-30. None of the three packages exists on nuget.org, `@scmccart/planter` does not exist on npm, and none of the five crate names exists on crates.io.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `repository-layout`: the project has one name, and the rename keeps what users have written.
- `dotnet-distribution`, `release-automation`: the package names.
- `agent-plugin`: the plugin's and the skills' names.
- `domain-language`, `language-server`, `modelling-guidance`, `planner-visualizer`, `scenario-corpus`, `solve-rate-measurement`: the name in the text of a requirement, with no change of meaning.

The Purpose of some specs also names the project. A delta cannot change a Purpose, so those lines are edited when this change is archived.

## Impact

- **ADRs**: ADR-0023, new. It supersedes none.
- **Code**: about 530 files, nearly all by a scripted replacement.
- **Solve-rate baselines**: no effect on any world type, and no goal lost.
- **The open pull request #63** (`publish-to-nuget-org`) is changed to the new names after this one is merged, and is merged after it.
- **By the owner, outside the repository**: rename the repository on GitHub, and change the nuget.org policy to the new repository name.

## Out of Scope

- Forwarding packages under the old names.
- Any change of API other than the names.
- Renaming the owner's local folder, which other tools on that machine refer to.

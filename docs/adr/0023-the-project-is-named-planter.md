# 23. The project is named Planter

Date: 2026-12-30

## Status

Accepted

## Context

The project was named PlanT for two reasons: a plan or a planner was expected to have a generic type
parameter `T`, and a search that fans out into a tree resembles a plant. The type parameter never came.

The .NET packages are about to be published to nuget.org, where the name `plant` belongs to somebody else.
Package names there ignore case, so `PlanT` cannot be used.

The version is below 1.0, and no package is on a public registry yet. A rename gets dearer with every
release after that.

## Decision

1. **The project is named Planter.** It drops the type parameter, keeps the tree, and is still a pun on
   "plan".
2. **The name changes everywhere at once**: the .NET packages and namespaces (`Planter`, `Planter.Storage`,
   `Planter.Storage.Files`), the Rust crates and the language server (`planter-*`), the npm package
   (`@scmccart/planter`), the agent plugin and its skills, the tools, the environment variables, the
   repository, and the current documents.
3. **What users have written keeps working.** The `.plant` extension, the language identifier `plant`, the
   lints `PLANT001` onward and their `plant_diagnostic` settings, and the `plant-state` marker in saved
   states do not change. A planter holds plants. The language is called the Planter language.
4. **Dated records keep the old name**: ADRs up to 0021, archived changes, investigations, changelog entries
   of released versions, and existing tags and releases. PlanT there means Planter.
5. **There are no packages under the old names** that forward to the new ones.

## Alternatives considered

- **An owner prefix, `ScMcCart.PlanT`.** It needs no change to the code. The owner does not like prefixed
  names, and the package and the namespace would differ.
- **A longer name, such as `PlanT.Planner`.** It would look like a part of the other owner's package.
- **Rename only the .NET packages.** The three implementations are meant to be one library, and would then
  have two names.

## Consequences

- Every user must change package references and imports. `docs/guide/upgrading.md` lists the changes.
- `Planter` and `Planner` differ by one letter, and both occur in `Planter.Planning.Planner`.
- Versions released before the rename can be published again only with the workflow at their own tag.
- GitHub redirects links to the old repository name, as long as no new repository takes that name.
- The trusted publishing policy on nuget.org names the repository, and must be changed with it.

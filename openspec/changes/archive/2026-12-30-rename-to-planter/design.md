# Design

## Context

The name occurs in several spellings: `PlanT`, `plant-…`, `plant_…`, `PLANT_…` and `@scmccart/plant`. Some of them must not change, and some words only look like it, such as `PlanTests`, `PlanTuned`, `planted` and `plantuml`, or `Plant`, an operator in a test world.

## Goals / Non-Goals

**Goals:**

- One pull request after which the old name is only where ADR-0023 keeps it.
- Evidence that nothing but names changed.

**Non-Goals:**

- Improving code or text on the way.

## Decisions

**1. A script with explicit rules.** It holds an ordered list of replacements, a list of paths to leave alone, and a list of tokens to keep. It moves files with `git mv`, so history follows. It is run once and not committed; the pull request holds its rules. Editing about 4,400 lines by hand would add mistakes.

**2. Rules name what changes, not what stays.** `PlanT` is replaced only where no lower-case letter follows, which leaves `PlanTests` and `PlanTuned` alone. Lower-case `plant` is replaced only in the names of the table in the proposal. A search afterwards lists every remaining occurrence, and each must belong to a kept kind.

**3. Two commits, script first.** The first holds the script's output, the second the changes made by hand. A reviewer can then read the second and sample the first.

**4. The benchmark comparison needs a new pinned commit.** The weekly workflow builds a pinned older commit by the project's new name, and matches results by namespace, so with the present pin it would fail. A pin must be a commit on `main`, so it moves in a small pull request after the merge. Before that, the renamed code is compared once with the code before it, with the namespace mapped, to show that the move hides nothing.

**5. Installers refuse versions from before the rename.** The language server's file has another name in those releases. A request for a version below 0.4.0 fails with a message that points to the installer at that version's tag. Until 0.4.0 is released, installing the newest version gives the same message.

**6. Publishing an old version again** uses the workflow at that version's tag, as the guide already says for the 0.2.0 releases.

**7. The repository is renamed just before the merge**, so that no link in `main` is dead. GitHub redirects the old name.

**8. The commit is titled `feat!:`**, so every language releases at the next minor, together with the other changes waiting for it.

## Risks / Trade-offs

- **A replaced token that is stored or sent somewhere** → the kept list; the corpus, the conformance cases, the saved-state fixture and the language server's session tests must pass with their data unchanged.
- **A missed occurrence** → the search of decision 2 is a task, and its result goes in the pull request.
- **Conflicts with other work** → nothing else is merged while the pull request is open.
- **`Planter` next to `Planner` is easy to misread** → accepted by the owner.
- **Plugin users keep the old plugin** → the upgrade guide says to remove `plant` and install `planter`.

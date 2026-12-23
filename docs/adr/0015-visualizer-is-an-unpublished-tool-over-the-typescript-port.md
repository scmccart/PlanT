# 15. The visualizer is an unpublished tool over the TypeScript port

Date: 2026-12-22

## Status

Accepted

## Context

PlanT's language and planner are hard to reason about from text. A plan is a list of steps, and a
failure is one word. The `planner-visualizer` change adds a page that loads a world, plans a goal,
and plays the plan out in a picture. Its next part shows the search.

The forces in play:

- **It must show the real planner.** A second implementation of any planning rule would teach
  something untrue as soon as the two differ.
- **A picture needs a user interface**, and so a tree of packages: a component library, a bundler,
  and a DOM for tests. The TypeScript port has no runtime dependencies, which its users rely on.
- **It is for understanding PlanT**, not for hosts to build on. Nobody needs a version of it.
- **`tools/` has held code that reads more than one language folder**, because no language folder
  may do that. This tool reads only one.

The alternatives considered:

1. **A folder under `typescript/`.** Closest to the code it runs, but it brings the interface's
   packages, and their upkeep, into a package that has none. The port's checks and its packaging
   test would also run with every change to a button.
2. **A separate repository.** It would run a published version of the port, so a planner change
   could not be looked at before release, and nothing would say when one broke the tool.
3. **A server over the .NET or Rust implementation.** Either would do, but the page would then need
   a process beside it, where the TypeScript port runs in the page itself.

## Decision

We will build the visualizer as an unpublished tool in `tools/visualizer/`.

1. **It stands alone.** It has its own `package.json`, lockfile, `.nvmrc`, and validation workflow.
   Nothing depends on it, and it is never published or released.
2. **It runs the TypeScript port from source, through the public barrel only.** A test enforces
   that. What it needs and cannot get there is a change to the shared design first, as the search
   observer was ([ADR-0014](0014-search-observer-reports-the-real-search.md)).
3. **`tools/` holds code that belongs to no library.** That covers code reading several language
   folders, as before, and tools that sit outside every library.
4. **It exists once.** The .NET and Rust implementations get no visualizer, and that is not a parity
   gap: all three plan alike, which the shared corpus checks.
5. **Movement belongs to its scene, not to its world**, as [`planner.md`](../designs/planner.md)
   assigns movement to the host.

## Consequences

- The published packages stay as they are, and a visualizer change releases nothing.
- A change under `typescript/src/` runs the visualizer's checks, so a planner change that alters a
  preset's outcome is noticed in the same pull request.
- The interface packages need updating from time to time. They are pinned and used by this tool
  alone.
- The tool shows one implementation. A fault in only the .NET or Rust planner would not show here.

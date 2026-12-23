# Proposal

## Why

PlanT's language and planner are hard to reason about from text alone. A plan is a list of steps, a failure is a word such as `searchExhausted`, and the backward search between them is invisible. A tool that shows a world, plans a typed goal, plays the plan out, and shows the search makes both the model and its documented limits something a person can watch.

## What Changes

- Add a local browser tool, the planner visualizer, under `tools/visualizer/`. It runs the TypeScript port in the page, with no server-side planning.
- **World and goal**: edit a `.plant` world, see load errors at their positions, type a goal or pick a preset, and plan.
- **Playback**: watch the plan in an animated scene. Play, pause, step, and scrub. Each step shows what it needed, added, and dropped, and the full fact set.
- **Search view**: inspect the backward search as a tree: the open conditions, cost, and estimate at each node, the operator or fact that led to it, and why a branch ended. It is built from the planner's own search events (change `search-observation`).
- Ship a lumberjack world with presets for ordinary goals and for documented planner limits: a plan that is not the cheapest, a solvable goal that exhausts, and a walking variant that hits the iteration cap.
- A scene binding connects a world's facts and operators to the picture. Movement belongs to the scene, not the world, as `docs/designs/planner.md` assigns it to the host.
- Use shadcn/ui for all interface elements except the visualizations themselves (the scene and the search-tree drawing).
- Add a `visualizer-validation` workflow, a guide page, and ADR-0015.

## Capabilities

### New Capabilities
- `planner-visualizer`: the local tool that loads a world, plans a goal, plays the plan out in a scene, and shows the search that produced the outcome.

### Modified Capabilities
- `repository-layout`: adds a requirement that the visualizer has its own path-filtered validation workflow.

## Impact

- New: `tools/visualizer/`, `.github/workflows/visualizer-validation.yml`, `docs/adr/0015-*.md`, `docs/guide/visualizer.md`.
- Changed: README and CLAUDE.md (layout, documentation map, capability list, agent routing) and CONTRIBUTING.md (commands).
- New development dependencies, confined to `tools/visualizer/`: React, Vite, Tailwind CSS, shadcn/ui and the packages its components use, and Vitest. The published libraries stay dependency-free.
- No change to any library, the language, the corpus, or the fixtures, and no release.
- Depends on the change `search-observation` for the search view only. The world, goal, and playback parts use the API that exists today. The tool uses only the TypeScript port's public API, from source, so changes under `typescript/src/` run its workflow.
- ADRs: relies on ADR-0001 (the search being shown), ADR-0002 (failures are values), ADR-0004 (repository layout), ADR-0008 and ADR-0009 (step reuse and the clobber check), ADR-0010 (Node tooling), and ADR-0011 (the language). It also relies on ADR-0014, the search observer, which `search-observation` adds. ADR-0015 records the visualizer as an unpublished tool outside the libraries. None is superseded.

## Out of Scope

- Changing the planner, including lifting the selection-commitment boundary the presets demonstrate.
- The search observer itself, which `search-observation` specifies for all three languages.
- Hosting or publishing the tool. It runs from a clone.
- Editing scene bindings in the page, and scenes for other worlds. Any world still plans and plays through the fallback presentation.
- Replanning during playback, multiple agents, and saving worlds to disk.

# Design

## Context

See proposal.md for motivation. What shapes the approach:

- The TypeScript port has no runtime dependencies and no Node imports, so it can be bundled for a browser from source.
- `Plan.simulate` returns every state a plan passes through, which is all playback needs.
- The search observer from the change `search-observation` reports every node, move, selection, and rejection as the search runs. The search view depends on it. Nothing else here does.
- `docs/designs/planner.md` assigns execution and movement to the host, and lists fetch-and-return movement under "Completeness Boundary", class 3.

A throwaway spike on 2026-12-22 established:

| Finding | Result |
|---|---|
| Lumberjack with `Walk` and locations, `firewood(oak1)` | no plan within 12 to 15 s, in three modellings |
| Location-free lumberjack, 14 goals | each returned in 6 ms or less |
| `fed, cabinRepaired` | planner returns cost 22; a hand-written plan is valid at cost 19 |
| `fed, cabinRepaired, firewood(?t)` | `searchExhausted`; a hand-written plan is valid at cost 25 |

## Goals / Non-Goals

**Goals:**
- Show the real planner. No second implementation of any planning rule.
- Keep the logic (loading, planning, tracing, scene state) pure and testable without a browser.

**Non-Goals:**
- A general scene editor or game engine.
- Explaining anything about the search that the planner does not report.

## Decisions

### 1. An unpublished tool under `tools/visualizer/`

It has its own `package.json`, lockfile, and `.nvmrc`, like `tools/release/`. Putting it under `typescript/` would bring a UI dependency tree into a package that has no runtime dependencies. `tools/` is described today as code that reads more than one language folder; the wording in CLAUDE.md and the README widens to cover tools that sit outside any library. ADR-0015 records this.

### 2. React, Vite, Tailwind CSS, and shadcn/ui

shadcn/ui supplies every interface element: editor field, goal input, buttons, tabs, slider, tables, badges, alerts, tooltips, and scroll areas. Its components are copied into `src/components/ui/` by its CLI and committed. They are left as generated except for theme variables, and custom interface code composes them. The scene and the search-tree drawing are the visualizations, so they are custom SVG rendered by React. SVG over canvas: it is inspectable, testable in a DOM, scales cleanly, and the scene has few objects.

Fonts and icons are bundled, so the tool works offline.

### 3. The search view is recorded by the search observer

`src/planner/trace.ts` supplies an observer to the one `plan` call and turns its events into a tree of plain data. The tool imports only the port's public barrel, and a test enforces that. No planning rule, loop, or selection is repeated, so the view cannot disagree with the planner.

An earlier draft drove the planner's test-only internals with a copy of its loop. It was rejected because the copy could drift from the real search.

An already-satisfied goal produces no events, and the view says that no search was needed.

### 4. Dead ends come from the planner's reasons

An expanded node with no children is explained by its events. A selected condition with neither a child nor a rejection had no supplier. Otherwise each rejection is shown with its reported reason, worded for a reader: "`Chop` would remove `tree(oak1)`, which is still needed". Repeated rejections of one candidate for the same reason are grouped with a count. An unknown reason is shown by name.

A button goes to each dead end in turn, because after a failure they are what the user is looking for.

Events name a rejected operator without bindings, so the wording uses the operator's name and the reported fact only.

### 5. Planning runs in a Web Worker

The worker receives text and options and returns plain data: load errors, the outcome, the steps, the states, and the trace. Library values with private fields and class identity do not survive structured cloning, so they never cross. Cancelling terminates the worker and starts a new one. Each request carries an id, and late replies are dropped.

The default iteration limit is the library's own 20,000. The worker keeps every reported node, then sends at most 2,000: the solution path, then the earliest created nodes whose parents are included, plus the total. The iteration limit bounds the worker's memory.

The planner numbers renamed variables from a counter that never restarts, so the same search would read differently each time. The trace renames them by first appearance: `?t`, then `?t2`, `?t3`.

### 6. The goal is loaded as its own document

The goal field's text is wrapped as `?- <text>.` and loaded separately. Appending it to the world would clash with the goal-naming rule when the world already has goals. The resulting document must hold exactly one goal, no facts, and no operators. Error columns on the first line are shifted back by the length of the wrapper. An empty field is rejected in the interface. Goals named in the world text are offered beside the presets.

### 7. The scene is a function of state plus progress

`sceneAt(state, step, progress)` is pure. At a step boundary the picture depends only on the facts and on where the last bound step left the lumberjack, which is derived from the plan prefix rather than accumulated. Jumping and playing therefore agree. The playback clock is a small reducer driven by animation frames.

### 8. A scene binding is typed data per world

`src/worlds/lumberjack/` holds `world.plant`, `walking.plant`, `presets.ts`, and `scene.ts`. The binding maps a fact's functor to a drawing and an operator's name to a destination and an action:

```ts
operators: {
  TakeAxe: { at: "shed", action: "pickUp" },
  Chop: { at: { argument: 0 }, action: "swing" },
  RepairCabin: { fetch: { argument: 0 }, at: "cabin", action: "repair" },
}
```

`fetch` names somewhere to go first. The lumberjack collects what the step drops there and carries it to `at`.

A destination is a fixed place or an operator argument. Trees get positions from a deterministic layout of their names, so a tree the user adds appears without a binding change. An unbound operator plays a generic labelled action in place, and unbound facts are listed beside the scene.

### 9. The lumberjack world

`TakeAxe`, `Chop`, `Split`, `SawPlanks`, `RepairCabin`, `GatherSticks`, `LightFireWithWood`, `LightFireWithSticks`, and `Toast`, over three trees, an axe in a shed, and a loaf. There are no locations. `walking.plant` is the contrasting version with places, paths, and `Walk`.

Choosing a preset fills in its goal, switches to its world, and plans at once. Each world keeps its own edits. A preset's notes are shown only while its world is unedited and the options are the defaults, because its claims hold only then.

Preset claims about better or existing plans are stored as step lists, and tests check them with the port's `Plan.simulate` and the goal.

### 10. Layout

```
tools/visualizer/src/
  planner/     run.ts, trace.ts, worker.ts, view types
  playback/    clock reducer, scene state
  scene/       SVG scene and actors
  search/      tree layout, viewport, SVG tree, and the wording of moves and rejections
  worlds/      lumberjack/
  components/  panels; ui/ holds the shadcn/ui components
  hooks/       the planner client, clock, and theme, as React state
```

`planner/` and `playback/` import nothing from React. Tests run under Vitest, which handles the TSX components and the bundler aliases that `node:test` does not.

The tree runs from the goal at the top down, which suits the long, narrow searches of the presets. A large search is far wider than any screen (the walking preset's recorded part is about 270,000 pixels), so it opens at a readable size on the goal, zooming out stops while nodes can still be seen, and only the nodes in view are drawn.

## Risks / Trade-offs

- [The search view waits on a change to three libraries] → Groups 1 to 3 do not need it and can proceed in parallel.
- [A large search floods the page] → Only 2,000 nodes leave the worker.
- [A planner improvement changes the limit presets] → Their tests fail, which is the prompt to update the presets and the planner design's completeness section together.
- [UI dependencies need upkeep] → They are pinned, private to the tool, and shipped to nobody.
- [The scene suggests PlanT models movement] → The walking preset and the guide address this directly.

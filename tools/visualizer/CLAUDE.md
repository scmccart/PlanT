# Visualizer build, test, format

Run from `tools/visualizer/` (Node, version pinned in `.nvmrc`; `npm ci` first):

```bash
npm run dev        # the tool, on a local address
npm run check      # tsc over src/, tests/, and the TypeScript port's sources
npm run test       # Vitest
npm run fmt:check  # Biome format
npm run lint       # Biome lint
npm run build      # Vite into dist/ (git-ignored)
```

- The port is imported as `planter`, an alias for `typescript/src/mod.ts`. Use nothing else from
  `typescript/`, and nothing from React in `src/planner/` or `src/playback/`.
  `tests/imports_test.ts` checks both.
- Never repeat a planning rule here. Show what the port returns or reports.
- `src/components/ui/` holds shadcn/ui components as its CLI generated them. Add one with
  `npx shadcn@4.24.1 add <name>`, pin the versions it adds, and leave the files unedited. Biome
  skips them. The theme is in `src/index.css`.
- Use shadcn/ui for every interface element. The scene and the drawing of the search tree are the
  exceptions.
- The search view is built in `src/planner/trace.ts` from the port's observer events, and from nothing
  else. Ignore event kinds and show reasons by name when you do not know them.
- Each preset states its outcome in `src/worlds/lumberjack/presets.ts`, and the tests pin it. When a
  planner change breaks one, update the preset, the guide, and the planner design's "Completeness
  Boundary" together.

The contract is the `planner-visualizer` spec, and ADR-0015 records why the tool lives here.

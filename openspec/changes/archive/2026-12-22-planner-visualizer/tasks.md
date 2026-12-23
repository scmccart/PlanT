# Tasks

No corpus or conformance case changes, because this change adds no planner or language behaviour. Group 4 depends on the change `search-observation`. Groups 1 to 3 do not.

"The gates" below means `npm run check`, `test`, `fmt:check`, `lint`, and `build` from `tools/visualizer/`. Every task ends with them green.

## 1. Scaffold

- [x] 1.1 Create `tools/visualizer/` with Vite, React, TypeScript, Tailwind CSS, Vitest, and Biome at pinned versions, plus `.nvmrc` and a lockfile, and scripts matching the other Node folders. Import the port from `../../typescript/src/` through an alias, using only its public barrel. Verify: the gates pass, a test rejects any other import from `typescript/`, and a test loads and plans a two-line world through the alias.
- [x] 1.2 Initialise shadcn/ui and add the components the panels need. Bundle fonts and icons, and support light and dark themes. Verify: the built output contains no external URL that the page requests, and a page using a Button renders in both themes.
- [x] 1.3 Add `.github/workflows/visualizer-validation.yml` with read-only permissions and path filters for `tools/visualizer/**`, `typescript/src/**`, and itself. Verify: `actionlint` passes and each step runs green locally in order.
- [x] 1.4 Write ADR-0015 (design decision 1), and update CLAUDE.md, the README, and CONTRIBUTING.md for the new folder, commands, capability, ADR, and agent routing. Verify: every relative link resolves.

## 2. World, goal, and planning

- [x] 2.1 Write the pure run function (design decisions 5 and 6): world text, goal text, and options in; load errors or outcome, steps, and states out, as plain data. Verify: tests cover a valid run, errors with positions in the world and in the goal, extra clauses in the goal, an already-satisfied goal, each reachable failure kind, and that the result survives `structuredClone`.
- [x] 2.2 Add `world.plant` and `walking.plant` with their presets (design decision 9). Verify: tests pin each preset's outcome and cost, prove the 19-cost and 25-cost plans valid by simulation, and confirm that the walking preset reaches the iteration limit.
- [x] 2.3 Run planning in a Web Worker with cancellation and request ids. Verify: tests cover a completed run, cancel then plan again, and a late reply being dropped.
- [x] 2.4 Build the world, goal, options, and outcome panels from shadcn/ui components. Verify: component tests cover the load-error display, the disabled plan button, the out-of-date mark, preset selection, and the no-plan wording.

## 3. Playback

- [x] 3.1 Write the playback clock reducer and `sceneAt` (design decision 7), with the lumberjack binding (design decision 8). Verify: tests show that playing and jumping to every boundary of every successful preset give equal scenes, that an unbound operator plays to the end, and that an added tree gets a position.
- [x] 3.2 Draw the SVG scene: ground, shed, cabin, trees, logs, firewood, planks, fire, and the lumberjack with walk, pick-up, swing, saw, repair, light, and eat actions, and a generic action. Honour reduced motion. Verify: component tests check the drawn objects at each boundary of the `cabinRepaired` and `fed` plans and the reduced-motion path. Then watch both plans in a browser and record what was seen.
  - Seen on 2026-12-22 in headless Chromium, in frames about 0.6 s apart. `cabinRepaired` (10.9 s): he walks to the shed and takes the axe, walks to `oak1`, fells it, saws the log where it lies, carries the planks to the cabin, and the holes in the roof and wall are boarded over. `fed` (12.1 s): the same as far as the felled tree, then he splits the log, carries the firewood to the fire pit and lights it, fetches the loaf from the table, and eats by the fire. One fault was found and fixed: what he carried trailed behind him when he walked left.
- [x] 3.3 Build the playback controls, step list, and step details with the fact set and its changes. Verify: component tests cover play, pause, step, jump, and speed by keyboard, and the `Chop(oak1)` details in the spec.
- [x] 3.4 Write `docs/guide/visualizer.md` for the world, goal, and playback features, including why movement belongs to the scene, and link it from the README. Verify: the documented commands run as written from a clean install, and links resolve.

## 4. Search view

- [x] 4.1 Record the search with the observer (design decision 3) and select the nodes to send (design decision 5). Verify: tests show that each preset is planned by one call, that the tree's expanded count equals the outcome's, that every node's parent is present, and that truncation keeps the solution path and reports the total.
- [x] 4.2 Explain dead ends from the reported reasons (design decision 4). Verify: tests cover `fish(jack)` as having no supplier, `log(oak1), firewood(oak1)` as rejected with the operator and fact named, a run cut by the plan-length limit, grouping, and an unknown reason.
- [x] 4.3 Draw the search tree with zoom, pan, keyboard selection, expansion order, and the highlighted solution path, and a shadcn/ui details panel for the selected node. Verify: component tests cover each item, plus the truncation and no-search-needed notices. Then open the 2,000-node walking trace in a browser and confirm that it stays usable.
  - Seen on 2026-12-22 in headless Chromium, with 2,000 of 50,421 nodes. Dragging drew frames 17 ms apart, and 40 arrow-key moves took 0.1 s. Faults found and fixed: fitting the whole tree made its nodes too small to see, and nothing led to a dead end that was out of view.
- [x] 4.4 Link the two views: selecting a plan step selects the search node that introduced it. Extend the guide with how to read the search and the limit presets. Verify: a component test covers the link, and the guide's quoted outcomes match the preset tests.

## 5. Integration

- [x] 5.1 From a clean clone, install, build, and serve the tool with the network off, and go through every scenario in `specs/planner-visualizer/spec.md` in a browser. Verify: each scenario is recorded as passed, or fixed and rerun. The `typescript/` gates still pass, `openspec validate planner-visualizer --strict` passes, and no file under a language folder, `corpus/`, or `fixtures/` has changed.
  - Done on 2026-12-22 from a clean clone with these changes applied. All 28 scenarios passed in headless Chromium, with every request beyond the local server blocked (none was made) and "Offline use" run with the browser offline. "One call" is also pinned by a test that counts the planning calls. The gates here and in `typescript/` passed. Firefox and Safari were not tried.

## Workflow follow-up

- Groups 1 to 3 form a usable first pull request. Group 4 is a second, after `search-observation` merges. Use titles without a scope.
- Verify and archive the change after both merge.

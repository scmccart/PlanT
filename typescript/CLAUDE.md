# TypeScript build, test, format

Run from `typescript/` (Node, version pinned in `.nvmrc`; `npm ci` first):

```bash
npm run check      # tsc on src/, scripts/, tests/; tsc --noEmit on the build config; and TypeDoc doc lint
npm run test       # all tests, including the shared corpus
npm run fmt:check  # Biome format
npm run lint       # Biome lint
npm run build      # tsc into dist/ (git-ignored)
```

Run `test` through `npm run`, not bare `node --test`: the script carries the `--permission` read
grants (the package, `../corpus/`, `../fixtures/`) and `--test-isolation=none`, which the permission
model needs because it denies spawning the per-file child processes. To run a subset, pass the
pattern through `NODE_OPTIONS`, for example
`NODE_OPTIONS=--test-name-pattern=manifest/declares npm run test` (arguments after `npm run test --`
do not filter, and break the script).

`test` is two `node --test` runs, and both always run; it fails when either does. The first is
every `tests/**/*_test.ts`. The second is the solve-rate measurement,
`tests/language/solve_rate/measure.ts` (ADR-0018): it plans every measured goal of
`../fixtures/solve-rate/` in at most 4 worker threads, compares what was solved with the recorded
baselines, and writes `solve-rate-out/summary.json` (git-ignored) before it reports a failure. It
has its own process so that only it gets `--allow-worker` and the one write grant,
`solve-rate-out/`. Keep both out of the first run. A worker started with an `execArgv` option does
not inherit the permission flags, so never give it one.

`NODE_OPTIONS=--test-name-pattern=solve-rate/ npm run test` runs the measurement and the runner's
own tests. A change to the search updates the baselines with the tool (`tools/solve-rate/CLAUDE.md`,
`baseline`), never by hand.

`tests/manifest_test.ts` checks that every `exports` target exists in `dist/`; that check is skipped
(with a logged reason) until `npm run build` has produced `dist/`.

The design contract is `docs/designs/planner.md` and the shared `corpus/`; idioms are in
`docs/reference/typescript-immutable-value-libraries.md`. Layering is machine-checked by
`tests/layering_test.ts`, and the public surface by `tests/surface_test.ts`.

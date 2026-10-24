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
are appended after the script's file glob and do not filter).

`tests/manifest_test.ts` checks that every `exports` target exists in `dist/`; that check is skipped
(with a logged reason) until `npm run build` has produced `dist/`.

The design contract is `docs/designs/planner.md` and the shared `corpus/`; idioms are in
`docs/reference/typescript-immutable-value-libraries.md`. Layering is machine-checked by
`tests/layering_test.ts`, and the public surface by `tests/surface_test.ts`.

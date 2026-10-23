# TypeScript build, test, format

Run from `typescript/` (Deno 2.9.8, pinned in `.github/workflows/typescript-validation.yml`):

```bash
deno task check          # type-check src/, tests/, build_npm.ts, and `deno doc --lint src/`
deno task test           # all tests, including the shared corpus; read access is scoped by the task
deno fmt --check
deno lint
deno run -A build_npm.ts # the dnt build into npm/ (git-ignored); fails on a runtime `dependencies` entry
```

Use the `deno task` forms, not bare `deno check` / `deno test`: the tasks carry the file scope and
the `--allow-read` permissions the tests need.

The design contract is `docs/designs/planner.md` and the shared `corpus/`; idioms are in
`docs/reference/typescript-immutable-value-libraries.md`. Layering is machine-checked by
`tests/layering_test.ts`, and the public surface by `tests/surface_test.ts`.

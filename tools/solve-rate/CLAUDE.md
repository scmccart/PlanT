# Solve-rate tool: commands

Run everything from the repository root, on the Node pinned in `typescript/.nvmrc`. The tool has no
dependencies of its own: it is type-checked, formatted, and linted with the TypeScript project's
tooling, so run `npm ci` in `typescript/` first.

```bash
# check: regenerate every reference in memory and compare. Writes nothing, and has no write grant.
node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
  --allow-fs-read=fixtures/solve-rate/ tools/solve-rate/main.ts check

# reference: rewrite every world's reference file. The only command with a write grant.
node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
  --allow-fs-read=fixtures/solve-rate/ --allow-fs-write=fixtures/solve-rate/ \
  tools/solve-rate/main.ts reference

# type-check, format, lint
typescript/node_modules/.bin/tsc -p tools/solve-rate/tsconfig.json
(cd tools/solve-rate && ../../typescript/node_modules/.bin/biome format && ../../typescript/node_modules/.bin/biome lint)

# tests
node --test "tools/solve-rate/tests/*_test.ts"
```

Both commands take the fixture folder as an optional last argument (default `fixtures/solve-rate`);
grant read, and for `reference` write, on that folder instead. Exit codes: 0 when no rule is broken,
1 when one is, 2 on a usage error. Each broken rule is one line that names the world, type, problem,
or file and states the rule.

- `reference` writes a file for every world that keeps the pool rules and the three world rules, and
  nothing for a world that breaks one. It deletes nothing: remove a reference with no world by hand.
- `main.ts` is the shell: it reads the fixture folder into a value, and writes and prints. Everything
  under `src/` is a pure function of values. Keep file access out of `src/`.
- A broken rule is a value (`src/violation.ts`), never an exception.
- Import `typescript/src/mod.ts` and nothing else from `typescript/`.
- `src/oracle.ts` is the exhaustive forward search. It uses the unification and fact store layers
  only and never calls the planner. It is a test oracle for tiny worlds, and it stays out of every
  library.
- The `baseline` command is not built yet. It is the one command that plans, and it joins the
  command table in `main.ts`.

The contract is the `solve-rate-measurement` spec. The file formats and the rules are in
`fixtures/solve-rate/README.md`.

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

# baseline: plan every measured goal with the TypeScript port under bounds.json, once for each
# configuration in configurations.json, and rewrite every world's baseline file. The one command
# that plans; it has a write grant like reference.
node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
  --allow-fs-read=fixtures/solve-rate/ --allow-fs-write=fixtures/solve-rate/ \
  tools/solve-rate/main.ts baseline

# type-check, format, lint
typescript/node_modules/.bin/tsc -p tools/solve-rate/tsconfig.json
(cd tools/solve-rate && ../../typescript/node_modules/.bin/biome format && ../../typescript/node_modules/.bin/biome lint)

# tests
node --test "tools/solve-rate/tests/*_test.ts"
```

Every command takes the fixture folder as an optional last argument (default `fixtures/solve-rate`);
grant read, and for `reference` and `baseline` write, on that folder instead. Exit codes: 0 when no
rule is broken, 1 when one is, 2 on a usage error. Each broken rule is one line that names the
world, type, problem, configuration, or file and states the rule.

- `reference` writes a file for every world that keeps the pool rules and the three world rules, and
  nothing for a world that breaks one. It deletes nothing: remove a reference with no world by hand.
- `main.ts` is the shell: it reads the fixture folder into a value, and writes and prints. Everything
  under `src/` is a pure function of values. Keep file access out of `src/`.
- A broken rule is a value (`src/violation.ts`), never an exception.
- Import `typescript/src/mod.ts` and nothing else from `typescript/`.
- `src/oracle.ts` is the exhaustive forward search. It uses the unification and fact store layers
  only and never calls the planner. It is a test oracle for tiny worlds, and it stays out of every
  library.
- `baseline` is the one command that plans, and `src/baseline.ts` the one module that calls the
  planner. It reads `bounds.json` and `configurations.json` (`src/configuration.ts`), sets exactly
  the two bounds and the configuration's options (no timeout, no cancellation, no candidate
  ordering), prints how many goals each configuration solved of those planned in each world, and
  writes a world's baseline file only when no returned plan is invalid or contradicts the
  reference. It plans nothing when the bounds or the configurations break a rule. `check` does not
  read the bounds, the configurations, or the baselines' content.

The contract is the `solve-rate-measurement` spec. The file formats and the rules are in
`fixtures/solve-rate/README.md`.

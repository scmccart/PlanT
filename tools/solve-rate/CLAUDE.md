# Solve-rate tool: commands

Run everything from the repository root, on the Node pinned in `typescript/.nvmrc`. The tool has no
dependencies of its own: it is type-checked, formatted, and linted with the TypeScript project's
tooling, so run `npm ci` in `typescript/` first.

```bash
# check: regenerate every reference in memory and compare. Writes nothing, and has no write grant.
node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
  --allow-fs-read=fixtures/solve-rate/ tools/solve-rate/main.ts check

# reference: rewrite every world's reference file.
node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
  --allow-fs-read=fixtures/solve-rate/ --allow-fs-write=fixtures/solve-rate/ \
  tools/solve-rate/main.ts reference

# baseline: plan every measured goal with the TypeScript port under bounds.json, once for each
# configuration in configurations.json, and rewrite every world's baseline file.
node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
  --allow-fs-read=fixtures/solve-rate/ --allow-fs-write=fixtures/solve-rate/ \
  tools/solve-rate/main.ts baseline

# strategies: try every measured goal of every plain world with each host strategy, and rewrite the
# <problem>.plain.strategies.json files, and the figures of each configuration on every with-limits
# and levels-as-facts world in <problem>.<model>.strategies.json. Takes a few minutes.
node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
  --allow-fs-read=fixtures/solve-rate/ --allow-fs-write=fixtures/solve-rate/ \
  tools/solve-rate/main.ts strategies

# guide: rewrite the generated tables of the modelling guide from the recorded files. Plans nothing.
node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
  --allow-fs-read=fixtures/solve-rate/ --allow-fs-read=docs/guide/ \
  --allow-fs-write=docs/guide/modelling.md tools/solve-rate/main.ts guide

# check-guide: measure the host strategies again and check the recorded results, the guide, and the
# plugin's modelling reference. Writes nothing. Takes as long as strategies.
node --permission --allow-fs-read=tools/solve-rate/ --allow-fs-read=typescript/src/ \
  --allow-fs-read=fixtures/solve-rate/ --allow-fs-read=docs/guide/ --allow-fs-read=plugins/src/ \
  tools/solve-rate/main.ts check-guide

# type-check, format, lint
typescript/node_modules/.bin/tsc -p tools/solve-rate/tsconfig.json
(cd tools/solve-rate && ../../typescript/node_modules/.bin/biome format && ../../typescript/node_modules/.bin/biome lint)

# tests
node --test "tools/solve-rate/tests/*_test.ts"
```

Every command takes the fixture folder as an optional argument (default `fixtures/solve-rate`);
grant read, and for `reference`, `baseline`, and `strategies` write, on that folder instead. `guide`
and `check-guide` take two more: the guide and the plugin's modelling reference. After a change to
the search or the bounds, run `baseline`, `strategies`, and `guide`, in that order. Exit codes: 0 when no
rule is broken, 1 when one is, 2 on a usage error. Each broken rule is one line that names the
world, type, problem, configuration, or file and states the rule.

- `reference` writes a file for every world that keeps the pool rules and the four world rules, and
  nothing for a world that breaks one. It deletes nothing: remove a reference with no world by hand.
- `main.ts` is the shell: it reads the fixture folder into a value, and writes and prints. Everything
  under `src/` is a pure function of values. Keep file access out of `src/`.
- A broken rule is a value (`src/violation.ts`), never an exception.
- Import `typescript/src/mod.ts` and nothing else from `typescript/`.
- `src/oracle.ts` is the exhaustive forward search. It uses the unification and fact store layers
  only and never calls the planner. It is a test oracle for tiny worlds, and it stays out of every
  library.
- `src/baseline.ts` and `src/strategies.ts` are the two modules that call the planner, and
  `baseline`, `strategies`, and `check-guide` the commands that plan. `tests/imports_test.ts` holds
  every other module to that.
- `src/strategies.ts` defines the host strategies. The fixture's README defines them in words: change
  both together.
- `src/guide.ts` writes the guide's tables and holds the rules of its structure, which its module
  comment lists. A strategy sits under "Measured: helps" exactly when its table says it does. When a
  change moves one, move its entry in the guide, and add it to or drop it from the plugin's
  `references/modeling.md`, then rebuild the plugin.
- `baseline` reads `bounds.json` and `configurations.json` (`src/configuration.ts`), sets exactly
  the two bounds and the configuration's options (no timeout, no cancellation, no candidate
  ordering), prints how many goals each configuration solved of those planned in each world, and
  writes a world's baseline file only when no returned plan is invalid or contradicts the
  reference. It plans nothing when the bounds or the configurations break a rule. `check` does not
  read the bounds, the configurations, or the baselines' content.

The contract is the `solve-rate-measurement` spec. The file formats and the rules are in
`fixtures/solve-rate/README.md`.

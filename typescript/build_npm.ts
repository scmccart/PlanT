/**
 * Builds the npm package `@scmccart/plant` from this Deno source tree with dnt.
 *
 * Run with `deno run -A build_npm.ts`. The output lands in `npm/` (git-ignored): ESM only, no
 * shims, type-checked. The version is read from `deno.json`, which is TypeScript's single version
 * declaration (see `docs/designs/15-automated-releases-design.md`).
 */

import { build, emptyDir } from "jsr:@deno/dnt@0.43.2";

// Every relative path below — and dnt's discovery of deno.json and deno.lock — resolves from this
// directory, so the build behaves the same whatever the caller's working directory is.
const root = import.meta.dirname;
if (root === undefined) {
  throw new Error("build_npm.ts must be run from a local file");
}

const denoJson = JSON.parse(await Deno.readTextFile(`${root}/deno.json`));
const version: unknown = denoJson.version;
if (typeof version !== "string" || version === "") {
  throw new Error('deno.json declares no "version"');
}

await emptyDir(`${root}/npm`);

await build({
  cwd: root,
  entryPoints: ["./src/mod.ts"],
  outDir: "./npm",
  shims: {},
  scriptModule: false,
  typeCheck: "single",
  // The Deno test suite is not part of the published package, and running it under Node would
  // need the shims this build deliberately does without.
  test: false,
  package: {
    name: "@scmccart/plant",
    version,
    description:
      "A lifted backward (regressive) A* planner over a Prolog-style fact store — TypeScript.",
    license: "MIT",
    repository: {
      type: "git",
      url: "git+https://github.com/scmccart/PlanT.git",
    },
    bugs: {
      url: "https://github.com/scmccart/PlanT/issues",
    },
    publishConfig: {
      registry: "https://npm.pkg.github.com",
    },
  },
});

// The package must stay dependency-free at runtime (docs/designs/17-typescript-port-design.md);
// test-only imports such as fast-check must never leak into the published manifest.
const manifest = JSON.parse(await Deno.readTextFile(`${root}/npm/package.json`));
if ("dependencies" in manifest) {
  throw new Error(
    `npm/package.json must have no "dependencies" entry, found: ${
      JSON.stringify(manifest.dependencies)
    }`,
  );
}

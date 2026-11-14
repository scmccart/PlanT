import { test } from "node:test";
import assert from "node:assert/strict";
import { readdir, readFile } from "node:fs/promises";
import { dirname, join, relative, resolve, sep as SEPARATOR } from "node:path";
import { fileURLToPath } from "node:url";

const srcRoot = resolve(dirname(fileURLToPath(import.meta.url)), "..", "src");

/** A layer: its directory under `src/` and the layers it may import from. */
interface Layer {
  readonly name: string;
  readonly dir: string;
  readonly allowed: ReadonlyArray<string>;
}

const layers: ReadonlyArray<Layer> = [
  { name: "unification", dir: "unification", allowed: ["unification"] },
  { name: "fact_store", dir: "fact_store", allowed: ["fact_store", "unification"] },
  {
    name: "planner",
    dir: "planner",
    allowed: ["planner", "fact_store", "unification"],
  },
  // The language layer sits above the planner (ADR-0011): it may import all three lower layers,
  // and none of them may import it.
  {
    name: "language",
    dir: "language",
    allowed: ["language", "planner", "fact_store", "unification"],
  },
];

/** The package root module, which may only reach the layers' entry points. */
const rootFile = "mod.ts";
const layerEntryPoints = layers.map((l) => join(srcRoot, l.dir, "mod.ts"));

/** Finer-grained rules within a layer; each returns a violation message or undefined. */
type FileRule = (file: string, target: string) => string | undefined;
const fileRules: ReadonlyArray<FileRule> = [
  // Operators/Goals peer rule: goal.ts and schema.ts must not depend on each other.
  (file: string, target: string): string | undefined => {
    const peers: ReadonlyArray<[string, string]> = [
      ["goal.ts", "schema.ts"],
      ["schema.ts", "goal.ts"],
    ];
    for (const [from, to] of peers) {
      if (file === join(srcRoot, "planner", from) && target === join(srcRoot, "planner", to)) {
        return `${from} must not import ${to} (Operators/Goals peer rule)`;
      }
    }
    return undefined;
  },
];

const staticSpecifier =
  /(?:^|[\s;{}])(?:import|export)\b(?:\s*[^"'`;]*?from)?\s*(["'])([^"'\n]+)\1/g;
const dynamicImport = /\bimport\s*\(/g;

/** Blanks out `//` and block comments (keeping newlines), leaving string literals untouched. */
function stripComments(source: string): string {
  let out = "";
  let i = 0;
  while (i < source.length) {
    const ch = source[i];
    const next = source[i + 1];
    if (ch === '"' || ch === "'" || ch === "`") {
      let j = i + 1;
      while (j < source.length && source[j] !== ch) j += source[j] === "\\" ? 2 : 1;
      out += source.slice(i, j + 1);
      i = j + 1;
    } else if (ch === "/" && next === "/") {
      while (i < source.length && source[i] !== "\n") i++;
    } else if (ch === "/" && next === "*") {
      const end = source.indexOf("*/", i + 2);
      const stop = end === -1 ? source.length : end + 2;
      out += source.slice(i, stop).replace(/[^\n]/g, " ");
      i = stop;
    } else {
      out += ch;
      i++;
    }
  }
  return out;
}

/** Every module specifier in a source text; `dynamic` flags `import(...)` calls. */
export function findSpecifiers(source: string): { specifiers: string[]; dynamicCount: number } {
  const code = stripComments(source);
  const specifiers = [...code.matchAll(staticSpecifier)].map((m) => m[2]);
  const dynamicCount = [...code.matchAll(dynamicImport)].length;
  return { specifiers, dynamicCount };
}

function layerOf(path: string): Layer | undefined {
  return layers.find((l) => path.startsWith(join(srcRoot, l.dir) + SEPARATOR));
}

function violationsFor(file: string, source: string): string[] {
  const rel = relative(srcRoot, file);
  const { specifiers, dynamicCount } = findSpecifiers(source);
  const out: string[] = [];
  if (dynamicCount > 0) {
    out.push(`${rel}: dynamic import() is not allowed under src/`);
  }
  const owner = layerOf(file);
  for (const spec of specifiers) {
    if (!spec.startsWith("./") && !spec.startsWith("../")) {
      out.push(`${rel}: non-relative import specifier "${spec}"`);
      continue;
    }
    const target = resolve(dirname(file), spec);
    if (owner === undefined) {
      if (rel === rootFile) {
        if (!layerEntryPoints.includes(target)) {
          out.push(`${rel}: root module may only import layer mod.ts files, found "${spec}"`);
        }
      } else {
        out.push(`${rel}: file outside any layer imports "${spec}"`);
      }
      continue;
    }
    const targetLayer = layerOf(target);
    if (targetLayer === undefined || !owner.allowed.includes(targetLayer.name)) {
      out.push(
        `${rel}: layer "${owner.name}" must not import "${spec}" (` +
          `${targetLayer?.name ?? "outside src layers"})`,
      );
      continue;
    }
    for (const rule of fileRules) {
      const message = rule(file, target);
      if (message !== undefined) out.push(`${rel}: ${message} ("${spec}")`);
    }
  }
  return out;
}

async function* walk(dir: string): AsyncGenerator<string> {
  for (const entry of await readdir(dir, { withFileTypes: true })) {
    const path = join(dir, entry.name);
    if (entry.isDirectory()) yield* walk(path);
    else if (entry.isFile() && path.endsWith(".ts")) yield path;
  }
}

test("source files respect the layer rules and use only relative specifiers", async () => {
  const violations: string[] = [];
  for await (const file of walk(srcRoot)) {
    violations.push(...violationsFor(file, await readFile(file, "utf8")));
  }
  assert.deepEqual(violations, []);
});

test("specifier scanner handles every import and export form", () => {
  const source = `
    import { a } from "./a.ts";
    import {
      b,
      c,
    } from "../b/b.ts";
    import type { T } from "./t.ts";
    import "./side.ts";
    export * from "./star.ts";
    export * as ns from "./ns.ts";
    export { x } from "./x.ts";
    export type { Y } from "./y.ts";
    // import { no } from "./commented.ts";
    /* import { no } from "./block.ts"; */
    const lazy = await import("./lazy.ts");
  `;
  const { specifiers, dynamicCount } = findSpecifiers(source);
  assert.deepEqual(specifiers, [
    "./a.ts",
    "../b/b.ts",
    "./t.ts",
    "./side.ts",
    "./star.ts",
    "./ns.ts",
    "./x.ts",
    "./y.ts",
  ]);
  assert.equal(dynamicCount, 1);
});

test("violations are reported with the file and specifier", () => {
  const up = violationsFor(join(srcRoot, "unification", "x.ts"), 'import "../planner/mod.ts";');
  assert.equal(up.length, 1);
  assert.match(up[0], /unification[/\\]x\.ts.*"\.\.\/planner\/mod\.ts"/);
  const side = violationsFor(
    join(srcRoot, "fact_store", "x.ts"),
    'export * from "../planner/mod.ts";',
  );
  assert.equal(side.length, 1);
  const bare = violationsFor(join(srcRoot, "planner", "x.ts"), 'import "npm:fast-check";');
  assert.match(bare[0], /non-relative.*npm:fast-check/);
  assert.deepEqual(
    violationsFor(join(srcRoot, "planner", "x.ts"), 'import { a } from "../unification/a.ts";'),
    [],
  );
});

test("no lower layer may import the language layer, which may import all three", () => {
  for (const lower of ["unification", "fact_store", "planner"]) {
    const up = violationsFor(join(srcRoot, lower, "x.ts"), 'import "../language/mod.ts";');
    assert.equal(up.length, 1, `${lower} importing language must be a violation`);
    assert.match(up[0], /must not import "\.\.\/language\/mod\.ts" \(language\)/);
  }
  for (const lower of ["unification", "fact_store", "planner"]) {
    assert.deepEqual(
      violationsFor(join(srcRoot, "language", "x.ts"), `import "../${lower}/mod.ts";`),
      [],
    );
  }
  assert.deepEqual(
    violationsFor(join(srcRoot, "mod.ts"), 'export * as language from "./language/mod.ts";'),
    [],
  );
});

test("comment markers inside string literals do not hide later imports", () => {
  const slashes = findSpecifiers(`const u = "a//b"; import "../planner/a.ts";`);
  assert.deepEqual(slashes.specifiers, ["../planner/a.ts"]);
  const block = findSpecifiers(
    `const u = '/*'; import "../planner/b.ts"; const v = \`*/\`; import "./c.ts";`,
  );
  assert.deepEqual(block.specifiers, ["../planner/b.ts", "./c.ts"]);
  const escaped = findSpecifiers(`const u = "q\\"//"; import "./d.ts";`);
  assert.deepEqual(escaped.specifiers, ["./d.ts"]);
});

test("compact import and export syntax is scanned", () => {
  const { specifiers } = findSpecifiers(
    `import{d}from"./x.ts";\nexport*from"./y.ts";\nexport*as n from'./z.ts';`,
  );
  assert.deepEqual(specifiers, ["./x.ts", "./y.ts", "./z.ts"]);
});

test("goal.ts and schema.ts may not import each other", () => {
  const goal = join(srcRoot, "planner", "goal.ts");
  const schema = join(srcRoot, "planner", "schema.ts");
  const goalToSchema = violationsFor(goal, 'import { Schema } from "./schema.ts";');
  assert.equal(goalToSchema.length, 1);
  assert.match(goalToSchema[0], /goal\.ts must not import schema\.ts/);
  const schemaToGoal = violationsFor(schema, 'import { Goal } from "./goal.ts";');
  assert.equal(schemaToGoal.length, 1);
  assert.match(schemaToGoal[0], /schema\.ts must not import goal\.ts/);
  assert.deepEqual(violationsFor(goal, 'import type { State } from "../fact_store/state.ts";'), []);
  assert.deepEqual(
    violationsFor(join(srcRoot, "planner", "planner.ts"), 'import "./goal.ts";'),
    [],
  );
});

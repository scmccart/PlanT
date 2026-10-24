// Package-manifest invariants (design 18, "Manifest test"): the published package has no runtime
// dependencies and ships only `dist/` and the README, and every `exports` target exists in `dist/`.

import assert from "node:assert/strict";
import { existsSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { test } from "node:test";

const packageRoot = resolve(import.meta.dirname ?? ".", "..");
const manifest = JSON.parse(readFileSync(resolve(packageRoot, "package.json"), "utf8")) as {
  readonly dependencies?: unknown;
  readonly files?: ReadonlyArray<string>;
  readonly exports?: unknown;
};

/** Collects every string target in an `exports` value, however deeply it is nested. */
function exportTargets(value: unknown): string[] {
  if (typeof value === "string") return [value];
  if (value !== null && typeof value === "object") {
    return Object.values(value).flatMap(exportTargets);
  }
  return [];
}

test("manifest/declares no runtime dependencies", () => {
  assert.equal("dependencies" in manifest, false);
});

test("manifest/files excludes src and tests and includes dist", () => {
  const files = manifest.files ?? [];
  const norm = (f: string): string => f.replace(/^\.\//, "").replace(/\/+$/, "");
  assert.ok(files.map(norm).includes("dist"), "files must include dist/");
  for (const f of files) {
    const n = norm(f);
    assert.ok(n !== "src" && n !== "tests", `files must not include '${f}'`);
    assert.ok(!n.startsWith("src/") && !n.startsWith("tests/"), `files must not include '${f}'`);
  }
});

test("manifest/every exports target exists under dist", (t) => {
  const distRoot = resolve(packageRoot, "dist");
  if (!existsSync(distRoot)) {
    const reason = "dist/ is absent; run npm run build";
    console.log(`manifest exports check skipped: ${reason}`);
    t.skip(reason);
    return;
  }
  const targets = exportTargets(manifest.exports);
  assert.ok(targets.length > 0, "exports must declare at least one target");
  for (const target of targets) {
    assert.ok(target.startsWith("./dist/"), `export target '${target}' must be under ./dist/`);
    assert.ok(existsSync(resolve(packageRoot, target)), `export target '${target}' is missing`);
  }
});

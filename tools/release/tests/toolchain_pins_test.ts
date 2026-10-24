import { deepStrictEqual, ok } from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

/**
 * The release tool and the TypeScript port are two packages with one toolchain. Nothing but this
 * test makes them agree, so a bump in one folder that forgets the other fails here, by name.
 */

const repoRoot = fileURLToPath(new URL("../../..", import.meta.url));

const FOLDERS = ["typescript", "tools/release"] as const;

/** A version with no range operator: `6.0.3`, never `^6.0.3` or `~6.0.3`. */
const EXACT = /^\d+\.\d+\.\d+$/;

async function text(path: string): Promise<string> {
  return await readFile(`${repoRoot}${path}`, "utf8");
}

/** The `devDependencies` pin of `name` in `folder`'s package.json, or `undefined` when absent. */
async function pin(folder: string, name: string): Promise<string | undefined> {
  const manifest = JSON.parse(await text(`${folder}/package.json`));
  return manifest.devDependencies?.[name];
}

test("the .nvmrc files of typescript/ and tools/release/ are identical", async () => {
  const [typescript, release] = await Promise.all(FOLDERS.map((f) => text(`${f}/.nvmrc`)));

  deepStrictEqual(
    release,
    typescript,
    `tools/release/.nvmrc (${JSON.stringify(release)}) must equal typescript/.nvmrc (${JSON.stringify(
      typescript,
    )})`,
  );
});

for (const name of ["typescript", "@biomejs/biome", "@types/node"]) {
  test(`the ${name} pin is the same exact version in typescript/ and tools/release/`, async () => {
    const [typescript, release] = await Promise.all(FOLDERS.map((f) => pin(f, name)));

    ok(typescript !== undefined, `typescript/package.json does not pin ${name}`);
    ok(release !== undefined, `tools/release/package.json does not pin ${name}`);
    ok(
      EXACT.test(typescript),
      `typescript/package.json pins ${name} at "${typescript}", not exact`,
    );
    ok(EXACT.test(release), `tools/release/package.json pins ${name} at "${release}", not exact`);
    deepStrictEqual(
      release,
      typescript,
      `${name}: tools/release pins ${release} but typescript pins ${typescript}`,
    );
  });
}

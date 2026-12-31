// @vitest-environment node
import { readdirSync, readFileSync } from "node:fs";
import { dirname, join, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { language, planner } from "planter";
import { expect, test } from "vitest";

const root = fileURLToPath(new URL("..", import.meta.url));
const port = resolve(root, "../../typescript");
const files = ["src", "tests"].flatMap((folder) =>
  readdirSync(join(root, folder), { recursive: true, encoding: "utf8" })
    .filter((file) => /\.tsx?$/.test(file))
    .map((file) => join(root, folder, file)),
);

const IMPORT = /(?:from|import|import\()\s*["']([^"']+)["']/g;

function importsOf(source: string): string[] {
  return [...source.matchAll(IMPORT)].map((match) => match[1]);
}

/** Whether an import reaches the port other than through the `planter` alias. */
function bypassesBarrel(file: string, specifier: string): boolean {
  if (specifier.startsWith("planter/") || specifier.startsWith("@scmccart/planter")) return true;
  if (!specifier.startsWith(".")) return specifier.includes("typescript/src");
  return !relative(port, resolve(dirname(file), specifier)).startsWith("..");
}

test("imports/the check recognises a way around the barrel", () => {
  const file = join(root, "src/planner/run.ts");
  expect(bypassesBarrel(file, "../../../../typescript/src/planner/planner.ts")).toBe(true);
  expect(bypassesBarrel(file, "planter/planner")).toBe(true);
  expect(bypassesBarrel(file, "planter")).toBe(false);
  expect(bypassesBarrel(file, "./load.ts")).toBe(false);
});

test("imports/the port is used only through its public barrel", () => {
  expect(files.length).toBeGreaterThan(20);
  const offending = files.flatMap((file) =>
    importsOf(readFileSync(file, "utf8"))
      .filter((specifier) => bypassesBarrel(file, specifier))
      .map((specifier) => `${relative(root, file)}: ${specifier}`),
  );
  expect(offending).toEqual([]);
});

test("imports/planner and playback do not depend on React", () => {
  const offending = files
    .filter((file) => /src\/(planner|playback)\//.test(file))
    .filter((file) =>
      importsOf(readFileSync(file, "utf8")).some((name) => /react|components|scene\//.test(name)),
    );
  expect(offending).toEqual([]);
});

test("imports/a two-line world loads and plans through the alias", () => {
  const loaded = language.load(
    "axeAvailable.\noperator GetAxe needs axeAvailable adds hasAxe. ?- hasAxe.",
  );
  if (!loaded.ok) throw new Error(String(loaded.error));
  const { state, schemas, goals } = loaded.value;
  const outcome = planner.plan(state, schemas, goals[0].goal);
  expect(outcome.kind === "success" && outcome.plan.toString()).toBe("GetAxe");
});

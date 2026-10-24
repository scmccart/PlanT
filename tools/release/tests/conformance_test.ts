import { deepStrictEqual, ok } from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import {
  readDotnetVersion,
  readRustVersion,
  readTypescriptVersion,
  TYPESCRIPT_LOCK_FILE,
} from "../src/core/declarations.ts";
import { type Language, LANGUAGE_INFO, LANGUAGES } from "../src/core/language.ts";
import { format, sameMinor, type Version } from "../src/core/version.ts";
import type { Result } from "../src/core/result.ts";

const repoRoot: string = new URL("../../..", import.meta.url).pathname;

const readers: Readonly<Record<Language, (text: string) => Result<Version>>> = {
  dotnet: readDotnetVersion,
  rust: readRustVersion,
  typescript: readTypescriptVersion,
};

/** Reads what each language declares today, from the real files this tool will rewrite. */
async function declaredVersions(): Promise<Record<Language, Version>> {
  const declared = {} as Record<Language, Version>;
  for (const language of LANGUAGES) {
    const path = `${repoRoot}${LANGUAGE_INFO[language].declarationFile}`;
    const result = readers[language](await readFile(path, "utf8"));
    ok(result.ok, `${path} should declare a plain X.Y.Z version`);
    declared[language] = result.value;
  }
  return declared;
}

test("every language's real declaration parses", async () => {
  const declared = await declaredVersions();

  deepStrictEqual(Object.keys(declared).length, 3);
});

// ADR-0007: the three languages always share MAJOR.MINOR; only PATCH may differ.
test("the three real declarations share MAJOR.MINOR", async () => {
  const declared = await declaredVersions();

  for (const language of LANGUAGES) {
    ok(
      sameMinor(declared.dotnet, declared[language]),
      `dotnet declares ${JSON.stringify(declared.dotnet)} but ${language} declares ${JSON.stringify(
        declared[language],
      )}`,
    );
  }
});

// The lockfile mirrors package.json's version, and `npm ci` does not notice when the two drift.
test("typescript's lockfile carries package.json's version in both places", async () => {
  const declared = (await declaredVersions()).typescript;
  const lock = JSON.parse(await readFile(`${repoRoot}${TYPESCRIPT_LOCK_FILE}`, "utf8"));
  const expected = format(declared);

  deepStrictEqual(lock.version, expected, `${TYPESCRIPT_LOCK_FILE} top-level version`);
  deepStrictEqual(
    lock.packages[""].version,
    expected,
    `${TYPESCRIPT_LOCK_FILE} packages[""] version`,
  );
});

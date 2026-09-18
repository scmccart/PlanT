import { assert, assertEquals } from "@std/assert";
import { readDenoVersion, readDotnetVersion, readRustVersion } from "../src/core/declarations.ts";
import { type Language, LANGUAGE_INFO, LANGUAGES } from "../src/core/language.ts";
import { sameMinor, type Version } from "../src/core/version.ts";
import type { Result } from "../src/core/result.ts";

const repoRoot = new URL("../../..", import.meta.url).pathname;

const readers: Readonly<Record<Language, (text: string) => Result<Version>>> = {
  dotnet: readDotnetVersion,
  rust: readRustVersion,
  typescript: readDenoVersion,
};

/** Reads what each language declares today, from the real files this tool will rewrite. */
async function declaredVersions(): Promise<Record<Language, Version>> {
  const declared = {} as Record<Language, Version>;
  for (const language of LANGUAGES) {
    const path = `${repoRoot}${LANGUAGE_INFO[language].declarationFile}`;
    const result = readers[language](await Deno.readTextFile(path));
    assert(result.ok, `${path} should declare a plain X.Y.Z version`);
    declared[language] = result.value;
  }
  return declared;
}

Deno.test("every language's real declaration parses", async () => {
  const declared = await declaredVersions();

  assertEquals(Object.keys(declared).length, 3);
});

// ADR-0007: the three languages always share MAJOR.MINOR; only PATCH may differ.
Deno.test("the three real declarations share MAJOR.MINOR", async () => {
  const declared = await declaredVersions();

  for (const language of LANGUAGES) {
    assert(
      sameMinor(declared.dotnet, declared[language]),
      `dotnet declares ${JSON.stringify(declared.dotnet)} but ${language} declares ${
        JSON.stringify(declared[language])
      }`,
    );
  }
});

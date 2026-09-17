import { assert } from "@std/assert";
import { LANGUAGE_INFO, LANGUAGES } from "../src/core/language.ts";

const repoRoot = new URL("../../..", import.meta.url).pathname;

Deno.test("every language's declaration file exists in the repository", async () => {
  for (const language of LANGUAGES) {
    const path = `${repoRoot}${LANGUAGE_INFO[language].declarationFile}`;
    const stat = await Deno.stat(path);
    assert(stat.isFile, `${path} should be a file`);
  }
});

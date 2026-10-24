import { ok } from "node:assert/strict";
import { stat } from "node:fs/promises";
import { test } from "node:test";
import { LANGUAGE_INFO, LANGUAGES } from "../src/core/language.ts";

const repoRoot: string = new URL("../../..", import.meta.url).pathname;

test("every language's declaration file exists in the repository", async () => {
  for (const language of LANGUAGES) {
    const path = `${repoRoot}${LANGUAGE_INFO[language].declarationFile}`;
    const info = await stat(path);
    ok(info.isFile, `${path} should be a file`);
  }
});

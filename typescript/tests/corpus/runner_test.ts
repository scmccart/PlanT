// The corpus conformance run: one `test` per `corpus/**/*.json` file, named
// `corpus/<Area>/<case>`, plus two meta-tests. Any load failure fails that file's test.

import { test } from "node:test";
import assert from "node:assert/strict";
import { resolve } from "node:path";
import { checkLoaded, collectScenarioFiles, REQUIRED_AREAS, testName } from "./check.ts";
import { loadScenarioFile } from "./validate.ts";

const dirname: string | undefined = import.meta.dirname;
if (dirname === undefined) throw new Error("import.meta.dirname is unavailable");
const corpusRoot = resolve(dirname, "../../../corpus");
const files = collectScenarioFiles(corpusRoot);

test("corpus/meta/corpus-is-not-empty", () => {
  assert.ok(files.length > 0, `expected at least one scenario file under '${corpusRoot}'`);
});

test("corpus/meta/required-areas-populated", () => {
  const missing = REQUIRED_AREAS.filter(
    (area) => !files.some((f) => f.relative.startsWith(`${area}/`)),
  );
  assert.deepEqual(missing, [], `no scenario files under required areas in '${corpusRoot}'`);
});

for (const file of files) {
  test(testName(file.relative), () => {
    const failure = checkLoaded(file.relative, loadScenarioFile(file.path));
    if (failure !== undefined) throw new Error(failure);
  });
}

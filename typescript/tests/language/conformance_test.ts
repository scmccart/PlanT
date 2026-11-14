// The language conformance run: one `test` per case under the root-level `fixtures/language/`,
// named `language/load/<name>` or `language/write/<name>`, one failing test per file the runner
// cannot pair into a case (`language/malformed/<file>`), and a meta-test that cases exist. It
// reads within the test script's existing `--allow-fs-read=../fixtures/` grant.

import { test } from "node:test";
import { resolve } from "node:path";
import { checkLoadCase, checkWriteCase, discover } from "./conformance.ts";

const dirname: string | undefined = import.meta.dirname;
if (dirname === undefined) throw new Error("import.meta.dirname is unavailable");
const root = resolve(dirname, "../../../fixtures/language");
const { loadCases, writeCases, problems } = discover(root);

test("language/meta/cases-exist", (t) => {
  if (loadCases.length === 0 || writeCases.length === 0) {
    throw new Error(
      `expected load and write cases under '${root}', found ${loadCases.length} load and ` +
        `${writeCases.length} write cases`,
    );
  }
  t.diagnostic(
    `${loadCases.length + writeCases.length} conformance cases: ${loadCases.length} load, ` +
      `${writeCases.length} write`,
  );
});

for (const problem of problems) {
  test(`language/malformed/${problem.file}`, () => {
    throw new Error(`malformed case file '${problem.file}': ${problem.detail}`);
  });
}

for (const files of loadCases) {
  test(`language/load/${files.name}`, () => {
    const failure = checkLoadCase(files);
    if (failure !== undefined) throw new Error(failure);
  });
}

for (const file of writeCases) {
  test(`language/write/${file.name}`, () => {
    const failure = checkWriteCase(file);
    if (failure !== undefined) throw new Error(failure);
  });
}

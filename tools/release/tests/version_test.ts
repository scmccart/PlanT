import { deepStrictEqual, ok } from "node:assert/strict";
import { test } from "node:test";
import {
  bumpMajor,
  bumpMinor,
  bumpPatch,
  parse,
  sameMinor,
  type Version,
} from "../src/core/version.ts";

test("parse accepts plain X.Y.Z", () => {
  const cases: readonly { readonly text: string; readonly expected: Version }[] = [
    { text: "0.1.0", expected: { major: 0, minor: 1, patch: 0 } },
    { text: "1.2.3", expected: { major: 1, minor: 2, patch: 3 } },
    { text: "0.0.0", expected: { major: 0, minor: 0, patch: 0 } },
    { text: "10.20.30", expected: { major: 10, minor: 20, patch: 30 } },
  ];

  for (const { text, expected } of cases) {
    const result = parse(text);
    ok(result.ok, `expected ${text} to parse`);
    deepStrictEqual(result.value, expected, text);
  }
});

test("parse rejects anything that is not plain X.Y.Z", () => {
  const cases: readonly string[] = [
    "1.2.3-alpha.1",
    "1.2.3-rc1",
    "1.2.3+meta",
    "1.2.3-alpha.1+meta",
    "1.2",
    "1.2.3.4",
    "v1.2.3",
    "01.2.3",
    "1.2.3 ",
    "",
  ];

  for (const text of cases) {
    const result = parse(text);
    ok(!result.ok, `expected ${JSON.stringify(text)} to be rejected`);
    deepStrictEqual(result.error, { kind: "InvalidVersion", text });
  }
});

test("bumps reset the lower components", () => {
  const version: Version = { major: 1, minor: 2, patch: 3 };

  deepStrictEqual(bumpPatch(version), { major: 1, minor: 2, patch: 4 });
  deepStrictEqual(bumpMinor(version), { major: 1, minor: 3, patch: 0 });
  deepStrictEqual(bumpMajor(version), { major: 2, minor: 0, patch: 0 });
});

test("sameMinor compares MAJOR.MINOR only", () => {
  const cases: readonly {
    readonly left: Version;
    readonly right: Version;
    readonly expected: boolean;
  }[] = [
    {
      left: { major: 0, minor: 3, patch: 0 },
      right: { major: 0, minor: 3, patch: 7 },
      expected: true,
    },
    {
      left: { major: 0, minor: 3, patch: 0 },
      right: { major: 0, minor: 4, patch: 0 },
      expected: false,
    },
    {
      left: { major: 0, minor: 3, patch: 0 },
      right: { major: 1, minor: 3, patch: 0 },
      expected: false,
    },
  ];

  for (const { left, right, expected } of cases) {
    deepStrictEqual(
      sameMinor(left, right),
      expected,
      `${JSON.stringify(left)} vs ${JSON.stringify(right)}`,
    );
  }
});

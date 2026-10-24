import { test } from "node:test";
import assert from "node:assert/strict";
import { compareCodePoints, renderDouble } from "../../src/unification/render.ts";

// Pinned against .NET's double.ToString(InvariantCulture); mirrors the Rust fmt_double table.
const cases: ReadonlyArray<readonly [number, string]> = [
  [1e16, "10000000000000000"],
  [9.999999999999998e16, "99999999999999980"],
  [1e17, "1E+17"],
  [1.5e20, "1.5E+20"],
  [1.2345678901234568e20, "1.2345678901234568E+20"],
  [Number.MAX_VALUE, "1.7976931348623157E+308"],
  [0.001, "0.001"],
  [0.0001, "0.0001"],
  [0.00012, "0.00012"],
  [9.99e-5, "9.99E-05"],
  [1e-5, "1E-05"],
  [1.234e-5, "1.234E-05"],
  [1e-7, "1E-07"],
  [2.2250738585072014e-308, "2.2250738585072014E-308"],
  [5e-324, "5E-324"],
  [0, "0"],
  [-0, "0"],
  [-1e17, "-1E+17"],
  [-1e-5, "-1E-05"],
  [-0.5, "-0.5"],
  [123.456, "123.456"],
  [4.5, "4.5"],
  [0.1 + 0.2, "0.30000000000000004"],
  [1 / 3, "0.3333333333333333"],
  [123456789012345.67, "123456789012345.67"],
  [9007199254740992, "9007199254740992"],
  [100, "100"],
  [1e22, "1E+22"],
  [1e23, "1E+23"],
  [NaN, "NaN"],
  [Infinity, "Infinity"],
  [-Infinity, "-Infinity"],
  // Exact decimal ties: .NET (and ECMAScript) round to even.
  [Number("1750923475895.15625"), "1750923475895.1562"],
  [Number("-1750923475895.15625"), "-1750923475895.1562"],
  [Number("209501324577037.125"), "209501324577037.12"],
  [Number("34621547989664.5625"), "34621547989664.562"],
  [Number("239151396479516.875"), "239151396479516.88"],
  // Binade boundary: the round-tripping digits stand.
  [2 ** -24, "5.960464477539063E-08"],
  [-(2 ** -24), "-5.960464477539063E-08"],
  // Residuals: the round-tripping digits stand (identical to the Rust port's output).
  [2 ** -25, "2.9802322387695312E-08"],
  [2 ** -958, "4.1045368012983762E-289"],
  // Design examples.
  [0.00001, "1E-05"],
  [1, "1"],
  [10, "10"],
  [1.5, "1.5"],
];

test("renderDouble matches the .NET rendering table", () => {
  for (const [value, expected] of cases) {
    assert.equal(renderDouble(value), expected, `renderDouble(${value})`);
  }
});

test("renderDouble keeps round-tripping digits at the 2^-25 and 2^-958 residuals", () => {
  for (const exponent of [-25, -958]) {
    const value = 2 ** exponent;
    const rendered = renderDouble(value);
    assert.equal(Number(rendered.replace("E", "e")), value, rendered);
    assert.match(rendered, /^\d(\.\d+)?E-\d\d+$/);
  }
});

test("compareCodePoints orders by scalar value, opposite to < for astral vs BMP", () => {
  const astral = "\u{1F600}"; // surrogate pair 0xD83D 0xDE00
  const bmp = "～"; // above surrogates, below astral in scalar order
  assert.ok(astral < bmp, "UTF-16 unit order puts astral first");
  assert.ok(compareCodePoints(astral, bmp) > 0);
  assert.ok(compareCodePoints(bmp, astral) < 0);
});

test("compareCodePoints handles equality, prefixes and ASCII", () => {
  assert.equal(compareCodePoints("abc", "abc"), 0);
  assert.ok(compareCodePoints("ab", "abc") < 0);
  assert.ok(compareCodePoints("abc", "ab") > 0);
  assert.ok(compareCodePoints("a", "b") < 0);
  assert.equal(compareCodePoints("", ""), 0);
});

/**
 * Renders `value` exactly as .NET's `double.ToString(CultureInfo.InvariantCulture)` does, per the
 * planner design's rendering rule: shortest round-trip decimal for zero and magnitudes in
 * `[1e-4, 1e17)`, otherwise `1.5E+20` / `1E-05` style; `NaN`, `Infinity`, `-Infinity` when
 * non-finite.
 *
 * `Number.prototype.toExponential()` without an argument already yields the shortest round-trip
 * digits with exact decimal ties rounded to even, so no tie correction is applied.
 */
export function renderDouble(value: number): string {
  if (Number.isNaN(value)) return "NaN";
  if (value === Infinity) return "Infinity";
  if (value === -Infinity) return "-Infinity";
  if (value === 0) return "0";
  const [mantissa, exp] = Math.abs(value).toExponential().split("e");
  const digits = mantissa.replace(".", "");
  const exponent = Number(exp);
  const sign = value < 0 ? "-" : "";
  const head = digits.slice(0, 1);
  const tail = digits.slice(1);
  if (exponent >= 17 || exponent <= -5) {
    const expSign = exponent < 0 ? "-" : "+";
    const expDigits = String(Math.abs(exponent)).padStart(2, "0");
    return `${sign}${head}${tail === "" ? "" : "."}${tail}E${expSign}${expDigits}`;
  }
  if (exponent < 0) return `${sign}0.${"0".repeat(-exponent - 1)}${digits}`;
  const point = exponent + 1;
  if (point < digits.length) return `${sign}${digits.slice(0, point)}.${digits.slice(point)}`;
  return `${sign}${digits}${"0".repeat(point - digits.length)}`;
}

/**
 * Compares two strings by Unicode scalar value, returning a negative, zero, or positive number.
 * JavaScript's `<` compares UTF-16 code units, which orders astral-plane characters before
 * U+E000..U+FFFF; this does not.
 */
export function compareCodePoints(a: string, b: string): number {
  let i = 0;
  let j = 0;
  while (i < a.length && j < b.length) {
    const x = a.codePointAt(i) as number;
    const y = b.codePointAt(j) as number;
    if (x !== y) return x < y ? -1 : 1;
    i += x > 0xffff ? 2 : 1;
    j += y > 0xffff ? 2 : 1;
  }
  if (i < a.length) return 1;
  if (j < b.length) return -1;
  return 0;
}

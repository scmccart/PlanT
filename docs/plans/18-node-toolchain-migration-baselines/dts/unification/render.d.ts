/**
 * Renders `value` exactly as .NET's `double.ToString(CultureInfo.InvariantCulture)` does, per the
 * planner design's rendering rule: shortest round-trip decimal for zero and magnitudes in
 * `[1e-4, 1e17)`, otherwise `1.5E+20` / `1E-05` style; `NaN`, `Infinity`, `-Infinity` when
 * non-finite.
 *
 * `Number.prototype.toExponential()` without an argument already yields the shortest round-trip
 * digits with exact decimal ties rounded to even, so no tie correction is applied.
 */
export declare function renderDouble(value: number): string;
/**
 * Compares two strings by Unicode scalar value, returning a negative, zero, or positive number.
 * JavaScript's `<` compares UTF-16 code units, which orders astral-plane characters before
 * U+E000..U+FFFF; this does not.
 */
export declare function compareCodePoints(a: string, b: string): number;

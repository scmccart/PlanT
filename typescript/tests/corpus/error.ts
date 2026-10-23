/**
 * A term string did not match the grammar in `corpus/FORMAT.md`. Carries the full offending
 * input, the 0-based code-point position where parsing failed, and what was expected there.
 * A value, not an exception, so it deliberately does not extend `Error`.
 */
export class TermParseError {
  /** The full term string that failed to parse. */
  readonly input: string;
  /** The 0-based code-point position within `input` where parsing failed. */
  readonly position: number;
  /** What the parser expected to find at `position`. */
  readonly expected: string;

  constructor(input: string, position: number, expected: string) {
    this.input = input;
    this.position = position;
    this.expected = expected;
    Object.freeze(this);
  }

  toString(): string {
    return `cannot parse term '${this.input}' at position ${this.position}: expected ${this.expected}.`;
  }
}

/**
 * A scenario file failed to parse or failed validation. Names the offending file (or a synthetic
 * identifier from unit tests) and the violated rule. A malformed scenario is a failing test,
 * never a skipped one (`corpus/FORMAT.md`, "Malformed files always fail").
 */
export class ScenarioLoadError {
  /** The path (or synthetic identifier) of the offending scenario file. */
  readonly file: string;
  /** What rule was violated, and any offending value. */
  readonly detail: string;

  constructor(file: string, detail: string) {
    this.file = file;
    this.detail = detail;
    Object.freeze(this);
  }

  toString(): string {
    return `scenario '${this.file}': ${this.detail}`;
  }
}

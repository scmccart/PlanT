// Shared helpers for the language layer's unit tests.

import assert from "node:assert/strict";
import { type Document, type LoadPhase, load } from "../../src/language/mod.ts";

/** Loads `text`, failing the test with the errors if it does not load. */
export function loaded(text: string): Document {
  const result = load(text);
  if (!result.ok) assert.fail(`${JSON.stringify(text)} failed to load: ${result.error}`);
  return result.value;
}

/** Every error `text` reports, as `[kind, line, column]`, after checking the phase. */
export function loadErrors(text: string, phase: LoadPhase): Array<[string, number, number]> {
  const result = load(text);
  if (result.ok) assert.fail(`${JSON.stringify(text)} loaded`);
  assert.equal(result.error.phase, phase, String(result.error));
  return result.error.errors.map((e) => [e.kind, e.line, e.column]);
}

/** The single syntax error `text` reports, as `[kind, line, column]`. */
export function syntaxError(text: string): [string, number, number] {
  const errors = loadErrors(text, "syntax");
  assert.equal(errors.length, 1, JSON.stringify(errors));
  return errors[0];
}

/** Every semantic error `text` reports, as `[kind, line, column]`. */
export function semanticErrors(text: string): Array<[string, number, number]> {
  return loadErrors(text, "semantic");
}

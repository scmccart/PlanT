/**
 * The railway type every fallible core function returns (see
 * `docs/reference/railway-oriented-programming.md`).
 */

import type { ReleaseError } from "./errors.ts";

/** Either a computed value or the expected failure that stopped it. */
export type Result<T> =
  | { readonly ok: true; readonly value: T }
  | { readonly ok: false; readonly error: ReleaseError };

/** Wraps a successful value. */
export function ok<T>(value: T): Result<T> {
  return { ok: true, value };
}

/** Wraps an expected failure. */
export function err<T>(error: ReleaseError): Result<T> {
  return { ok: false, error };
}

/** The success branch of a {@link Result}. */
export interface Ok<T> {
  /** Discriminant: always `true`. */
  readonly ok: true;
  /** The produced value. */
  readonly value: T;
}

/** The failure branch of a {@link Result}. */
export interface Err<E> {
  /** Discriminant: always `false`. */
  readonly ok: false;
  /** The diagnostic describing the expected failure. */
  readonly error: E;
}

/** An expected outcome that may fail: failures are values, never exceptions. */
export type Result<T, E> = Ok<T> | Err<E>;

/** Wraps `value` as a successful {@link Result}. */
export function ok<T>(value: T): Ok<T> {
  return Object.freeze({ ok: true, value });
}

/** Wraps `error` as a failed {@link Result}. */
export function err<E>(error: E): Err<E> {
  return Object.freeze({ ok: false, error });
}

/**
 * Exhaustiveness guard for `switch` statements over tagged unions. Reaching it is an internal
 * invariant break, so it throws.
 */
export function assertNever(value: never): never {
  throw new Error(`Planner bug: unexpected value ${String(value)}`);
}

import { ok } from "node:assert/strict";

/**
 * Awaits a rejection and returns the error: it must be an instance of `type`, and its message must
 * contain `fragment`. (`node:assert`'s own `rejects` returns nothing, and several tests go on to
 * inspect the error they got.)
 */
export async function rejectsWith<E extends Error>(
  fn: () => Promise<unknown>,
  type: new (...args: never[]) => E,
  fragment: string,
): Promise<E> {
  let error: unknown;
  try {
    await fn();
  } catch (caught) {
    error = caught;
  }
  ok(error !== undefined, "expected the promise to reject");
  ok(error instanceof type, `expected a ${type.name}, got ${String(error)}`);
  ok(
    error.message.includes(fragment),
    `expected the message to include "${fragment}", got "${error.message}"`,
  );
  return error;
}

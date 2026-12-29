// The call's clock, cancellation and timeout, which both searches check the same way.

import type { PlannerOptions } from "./options.ts";

/**
 * The part of {@link PlannerOptions} a checkpoint reads.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export type CheckpointOptions = Pick<PlannerOptions, "clock" | "signal" | "timeoutMs">;

/**
 * Milliseconds since `start` on the call's clock, saturating at zero like Rust's
 * `Instant::duration_since`: a host clock that runs backwards or returns NaN reads as no time.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function elapsedSince(options: CheckpointOptions, start: number): number {
  const elapsed = options.clock() - start;
  return Math.max(elapsed || 0, 0);
}

/**
 * The checkpoint inside an expansion and inside setup: cancellation, then the timeout, with the
 * clock read only when a timeout is set.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function checkCandidate(
  options: CheckpointOptions,
  start: number,
): "cancelled" | "timeoutReached" | undefined {
  if (options.signal?.aborted) return "cancelled";
  if (options.timeoutMs !== undefined && elapsedSince(options, start) >= options.timeoutMs) {
    return "timeoutReached";
  }
  return undefined;
}

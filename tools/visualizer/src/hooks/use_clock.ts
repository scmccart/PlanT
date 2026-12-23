import { type Dispatch, useEffect, useReducer } from "react";
import { type Clock, type ClockAction, clockReducer, newClock } from "../playback/clock.ts";

/** The longest gap one frame may cover, so a hidden tab does not skip ahead when it returns. */
const MAX_FRAME_MS = 250;

/** The playback clock, driven by animation frames while it plays. */
export function useClock(
  durations: readonly number[],
  speed: number,
): readonly [Clock, Dispatch<ClockAction>] {
  const [clock, dispatch] = useReducer(clockReducer, undefined, () => newClock(durations, speed));
  const { playing } = clock;
  useEffect(() => {
    if (!playing) return;
    let last: number | undefined;
    let frame = requestAnimationFrame(function onFrame(now: number): void {
      if (last !== undefined) {
        dispatch({ type: "tick", elapsedMs: Math.min(now - last, MAX_FRAME_MS) });
      }
      last = now;
      frame = requestAnimationFrame(onFrame);
    });
    return (): void => cancelAnimationFrame(frame);
  }, [playing]);
  return [clock, dispatch];
}

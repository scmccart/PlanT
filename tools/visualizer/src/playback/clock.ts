/**
 * The playback clock. It knows how many steps there are and how long each takes, and nothing about
 * what they show. A position is a step index plus how far into that step playback has got, so
 * `step: 1, progress: 0` is the moment before the second step, and `step: durations.length` is the
 * end.
 */
export interface Clock {
  /** Each step's length in milliseconds at normal speed. */
  readonly durations: readonly number[];
  readonly step: number;
  /** From 0 up to, but not including, 1. */
  readonly progress: number;
  readonly playing: boolean;
  readonly speed: number;
}

/** What can happen to the clock. */
export type ClockAction =
  | { readonly type: "play" }
  | { readonly type: "pause" }
  | { readonly type: "tick"; readonly elapsedMs: number }
  | { readonly type: "next" }
  | { readonly type: "previous" }
  | { readonly type: "seek"; readonly position: number }
  | { readonly type: "speed"; readonly speed: number };

/** The speeds the interface offers. */
export const SPEEDS: readonly number[] = [0.5, 1, 2, 4];

/** A stopped clock at the start of a plan. */
export function newClock(durations: readonly number[], speed = 1): Clock {
  return { durations, step: 0, progress: 0, playing: false, speed };
}

/** Where the clock is, as one number: 1.5 is halfway through the second step. */
export function positionOf(clock: Clock): number {
  return clock.step + clock.progress;
}

/** The clock's reducer. */
export function clockReducer(clock: Clock, action: ClockAction): Clock {
  const end = clock.durations.length;
  switch (action.type) {
    case "play":
      if (end === 0) return clock;
      // Playing from the end starts over.
      return clock.step >= end
        ? { ...clock, step: 0, progress: 0, playing: true }
        : { ...clock, playing: true };
    case "pause":
      return { ...clock, playing: false };
    case "tick":
      return clock.playing ? advance(clock, action.elapsedMs * clock.speed) : clock;
    case "next":
      return at(clock, Math.min(clock.step + 1, end));
    case "previous":
      return at(clock, clock.progress > 0 ? clock.step : Math.max(clock.step - 1, 0));
    case "seek":
      return at(clock, Math.min(Math.max(action.position, 0), end));
    case "speed":
      return { ...clock, speed: action.speed };
  }
}

function at(clock: Clock, position: number): Clock {
  const step = Math.floor(position);
  return { ...clock, step, progress: position - step, playing: false };
}

function advance(clock: Clock, elapsedMs: number): Clock {
  let { step, progress } = clock;
  let left = elapsedMs;
  while (step < clock.durations.length) {
    const duration = clock.durations[step];
    const remaining = (1 - progress) * duration;
    if (left < remaining) {
      return { ...clock, step, progress: progress + left / duration };
    }
    left -= remaining;
    step++;
    progress = 0;
  }
  return { ...clock, step, progress: 0, playing: false };
}

import { DEFAULT_MAX_ITERATIONS } from "../planner/run.ts";
import type { OptionsView } from "../planner/views.ts";

/** The planner options as the user is typing them. */
export interface OptionsDraft {
  readonly maxIterations: string;
  /** Empty for no limit. */
  readonly maxPlanLength: string;
  readonly branchOverTiedConditions: boolean;
}

/** The library's own defaults. */
export const DEFAULT_OPTIONS: OptionsDraft = {
  maxIterations: String(DEFAULT_MAX_ITERATIONS),
  maxPlanLength: "",
  branchOverTiedConditions: false,
};

/** Options ready for the planner, or what is wrong with each field. */
export type OptionsReading =
  | { readonly ok: true; readonly options: OptionsView }
  | {
      readonly ok: false;
      readonly problems: { readonly maxIterations?: string; readonly maxPlanLength?: string };
    };

/** Reads the fields. An iteration limit is required, so that every run is bounded. */
export function readOptions(draft: OptionsDraft): OptionsReading {
  const maxIterations = wholeNumber(draft.maxIterations);
  const maxPlanLength = draft.maxPlanLength.trim() === "" ? null : wholeNumber(draft.maxPlanLength);
  if (maxIterations === undefined || maxPlanLength === undefined) {
    const problem = "Enter a whole number, 1 or more.";
    return {
      ok: false,
      problems: {
        ...(maxIterations === undefined ? { maxIterations: problem } : {}),
        ...(maxPlanLength === undefined ? { maxPlanLength: problem } : {}),
      },
    };
  }
  const { branchOverTiedConditions } = draft;
  return { ok: true, options: { maxIterations, maxPlanLength, branchOverTiedConditions } };
}

function wholeNumber(text: string): number | undefined {
  const trimmed = text.trim();
  const value = Number(trimmed);
  return /^\d+$/.test(trimmed) && value >= 1 && Number.isSafeInteger(value) ? value : undefined;
}

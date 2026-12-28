import { DEFAULT_MAX_ITERATIONS } from "../planner/run.ts";
import type { OptionsView } from "../planner/views.ts";

/** The planner options as the user is typing them. */
export interface OptionsDraft {
  readonly maxIterations: string;
  /** Empty for no limit. */
  readonly maxPlanLength: string;
  /** Empty for no limit. */
  readonly maxSelectionRevisits: string;
  readonly branchOverTiedConditions: boolean;
}

/** The library's own defaults. */
export const DEFAULT_OPTIONS: OptionsDraft = {
  maxIterations: String(DEFAULT_MAX_ITERATIONS),
  maxPlanLength: "",
  maxSelectionRevisits: "",
  branchOverTiedConditions: false,
};

/** Options ready for the planner, or what is wrong with each field. */
export type OptionsReading =
  | { readonly ok: true; readonly options: OptionsView }
  | {
      readonly ok: false;
      readonly problems: {
        readonly maxIterations?: string;
        readonly maxPlanLength?: string;
        readonly maxSelectionRevisits?: string;
      };
    };

/** Reads the fields. An iteration limit is required, so that every run is bounded. */
export function readOptions(draft: OptionsDraft): OptionsReading {
  const maxIterations = wholeNumber(draft.maxIterations, 1);
  const maxPlanLength = limit(draft.maxPlanLength, 1);
  const maxSelectionRevisits = limit(draft.maxSelectionRevisits, 0);
  if (
    maxIterations === undefined ||
    maxPlanLength === undefined ||
    maxSelectionRevisits === undefined
  ) {
    const problem = "Enter a whole number, 1 or more.";
    return {
      ok: false,
      problems: {
        ...(maxIterations === undefined ? { maxIterations: problem } : {}),
        ...(maxPlanLength === undefined ? { maxPlanLength: problem } : {}),
        ...(maxSelectionRevisits === undefined
          ? { maxSelectionRevisits: "Enter a whole number, 0 or more." }
          : {}),
      },
    };
  }
  const { branchOverTiedConditions } = draft;
  return {
    ok: true,
    options: { maxIterations, maxPlanLength, maxSelectionRevisits, branchOverTiedConditions },
  };
}

/** A limit that may be left empty: `null` for none, `undefined` if the text is not one. */
function limit(text: string, least: number): number | null | undefined {
  return text.trim() === "" ? null : wholeNumber(text, least);
}

function wholeNumber(text: string, least: number): number | undefined {
  const trimmed = text.trim();
  const value = Number(trimmed);
  return /^\d+$/.test(trimmed) && value >= least && Number.isSafeInteger(value) ? value : undefined;
}

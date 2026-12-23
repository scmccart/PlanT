import { run } from "./run.ts";
import type { RunInput, RunResult } from "./views.ts";

/** A planning request as the worker receives it. */
export interface PlanRequest {
  readonly id: number;
  readonly input: RunInput;
}

/** The worker's reply, carrying the id of the request it answers. */
export type PlanReply =
  | { readonly id: number; readonly ok: true; readonly result: RunResult }
  | { readonly id: number; readonly ok: false; readonly message: string };

/** Answers one request. A throw is a bug in the tool or the port, and is reported as one. */
export function answer(request: PlanRequest): PlanReply {
  try {
    return { id: request.id, ok: true, result: run(request.input) };
  } catch (error) {
    return { id: request.id, ok: false, message: String(error) };
  }
}

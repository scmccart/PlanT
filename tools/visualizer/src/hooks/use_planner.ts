import { useCallback, useEffect, useRef, useState } from "react";
import type { PlannerClient, Settled } from "../planner/client.ts";
import type { RunInput } from "../planner/views.ts";

/** A finished run beside the inputs it was computed from. */
export interface FinishedRun {
  /** Distinguishes runs, even two with the same input. */
  readonly id: number;
  readonly input: RunInput;
  readonly settled: Exclude<Settled, { readonly kind: "cancelled" }>;
}

/** The planning state the page shows. */
export interface PlannerState {
  /** The last run that finished, or `null`. */
  readonly run: FinishedRun | null;
  readonly running: boolean;
  /** Whether the most recent request was cancelled. */
  readonly cancelled: boolean;
  readonly plan: (input: RunInput) => void;
  readonly cancel: () => void;
}

/** Drives a planner client from React. `createClient` must be stable. */
export function usePlanner(createClient: () => PlannerClient): PlannerState {
  const client = useRef<PlannerClient | null>(null);
  const latest = useRef(0);
  const [run, setRun] = useState<FinishedRun | null>(null);
  const [status, setStatus] = useState<"idle" | "running" | "cancelled">("idle");

  useEffect(() => {
    const created = createClient();
    client.current = created;
    return (): void => {
      client.current = null;
      created.dispose();
    };
  }, [createClient]);

  const plan = useCallback((input: RunInput): void => {
    if (client.current === null) return;
    const id = ++latest.current;
    setStatus("running");
    void client.current.plan(input).then((settled) => {
      // A newer request has taken over, and it reports for itself.
      if (id !== latest.current) return;
      if (settled.kind === "cancelled") {
        setStatus("cancelled");
        return;
      }
      setStatus("idle");
      setRun({ id, input, settled });
    });
  }, []);

  const cancel = useCallback((): void => client.current?.cancel(), []);
  return { run, running: status === "running", cancelled: status === "cancelled", plan, cancel };
}

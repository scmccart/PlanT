import type { PlanReply, PlanRequest } from "./protocol.ts";
import type { RunInput, RunResult } from "./views.ts";

/** The part of a Web Worker the client uses. */
export interface WorkerPort {
  onmessage: ((event: MessageEvent<PlanReply>) => void) | null;
  onerror: ((event: ErrorEvent) => void) | null;
  postMessage(request: PlanRequest): void;
  terminate(): void;
}

/** How a request ended. */
export type Settled =
  | { readonly kind: "finished"; readonly result: RunResult }
  | { readonly kind: "cancelled" }
  | { readonly kind: "crashed"; readonly message: string };

/** Runs planning off the main thread, one request at a time. */
export interface PlannerClient {
  /** Plans `input`. A request still running is cancelled first. */
  plan(input: RunInput): Promise<Settled>;
  /** Stops the running request, if there is one. */
  cancel(): void;
  /** Cancels, and releases the worker. */
  dispose(): void;
}

/**
 * Builds a client over workers made by `createWorker`. The planner runs synchronously inside the
 * worker and cannot hear a message while it searches, so cancelling terminates the worker and the
 * next request starts a new one.
 */
export function createPlannerClient(createWorker: () => WorkerPort): PlannerClient {
  let worker: WorkerPort | undefined;
  let lastId = 0;
  let pending: { readonly id: number; readonly settle: (settled: Settled) => void } | undefined;

  function settle(settled: Settled): void {
    const settling = pending;
    pending = undefined;
    settling?.settle(settled);
  }

  function discardWorker(): void {
    worker?.terminate();
    worker = undefined;
  }

  function start(): WorkerPort {
    const started = createWorker();
    started.onmessage = (event: MessageEvent<PlanReply>): void => {
      const reply = event.data;
      // A reply can already be queued when its request is cancelled; nothing waits for it.
      if (reply.id !== pending?.id) return;
      settle(
        reply.ok
          ? { kind: "finished", result: reply.result }
          : { kind: "crashed", message: reply.message },
      );
    };
    started.onerror = (event: ErrorEvent): void => {
      if (started !== worker) return;
      discardWorker();
      settle({ kind: "crashed", message: event.message || "the planning worker stopped" });
    };
    return started;
  }

  function cancel(): void {
    if (pending === undefined) return;
    discardWorker();
    settle({ kind: "cancelled" });
  }

  return {
    plan(input: RunInput): Promise<Settled> {
      cancel();
      worker ??= start();
      const id = ++lastId;
      const settled = new Promise<Settled>((resolve) => {
        pending = { id, settle: resolve };
      });
      worker.postMessage({ id, input });
      return settled;
    },
    cancel,
    dispose(): void {
      cancel();
      discardWorker();
    },
  };
}

/** The client the page uses, over the real worker. */
export function createBrowserClient(): PlannerClient {
  return createPlannerClient(
    () =>
      new Worker(new URL("./worker.ts", import.meta.url), {
        type: "module",
      }) as unknown as WorkerPort,
  );
}

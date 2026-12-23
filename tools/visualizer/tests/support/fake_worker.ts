import {
  createPlannerClient,
  type PlannerClient,
  type WorkerPort,
} from "../../src/planner/client.ts";
import { answer, type PlanReply, type PlanRequest } from "../../src/planner/protocol.ts";

/** A worker the test answers by hand. */
export class FakeWorker implements WorkerPort {
  onmessage: ((event: MessageEvent<PlanReply>) => void) | null = null;
  onerror: ((event: ErrorEvent) => void) | null = null;
  readonly requests: PlanRequest[] = [];
  terminated = false;

  postMessage(request: PlanRequest): void {
    this.requests.push(structuredClone(request));
  }

  terminate(): void {
    this.terminated = true;
  }

  /** Delivers a reply, even after termination, as a message already queued would be. */
  reply(reply: PlanReply): void {
    this.onmessage?.({ data: structuredClone(reply) } as MessageEvent<PlanReply>);
  }

  /** Plans request `index` for real and delivers the answer. */
  answer(index = 0): void {
    this.reply(answer(this.requests[index]));
  }
}

/** A client over fake workers, and every worker it has started. */
export function fakeClient(): { readonly client: PlannerClient; readonly workers: FakeWorker[] } {
  const workers: FakeWorker[] = [];
  const client = createPlannerClient(() => {
    const worker = new FakeWorker();
    workers.push(worker);
    return worker;
  });
  return { client, workers };
}

/** A client that plans at once, on the calling thread. */
export function instantClient(): PlannerClient {
  return createPlannerClient(() => {
    const worker = new FakeWorker();
    worker.postMessage = (request: PlanRequest): void => {
      queueMicrotask(() => worker.reply(answer(structuredClone(request))));
    };
    return worker;
  });
}

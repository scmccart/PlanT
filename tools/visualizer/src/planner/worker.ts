import { answer, type PlanReply, type PlanRequest } from "./protocol.ts";

// The project compiles against the DOM library, whose `self` is a window; this is the part of a
// worker's global scope used here.
interface WorkerScope {
  onmessage: ((event: MessageEvent<PlanRequest>) => void) | null;
  postMessage(reply: PlanReply): void;
}

const scope = self as unknown as WorkerScope;
scope.onmessage = (event: MessageEvent<PlanRequest>): void => {
  scope.postMessage(answer(event.data));
};

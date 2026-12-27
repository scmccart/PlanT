// The entry point of a planning worker: one task in, its observations out.

import { parentPort, workerData } from "node:worker_threads";
import { type PlanningTask, planTask } from "./planning.ts";

parentPort?.postMessage(planTask(workerData as PlanningTask));

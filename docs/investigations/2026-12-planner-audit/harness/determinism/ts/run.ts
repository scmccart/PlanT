// Determinism audit (scratch only): load a .plant file, plan its first goal, print the outcome.
// usage: node run.ts <file.plant> [maxIterations] [maxPlanLength]
import { readFileSync } from "node:fs";
import { language, planner } from "<repo>/typescript/src/mod.ts";

const [file, maxit, len] = process.argv.slice(2);
const loaded = language.load(readFileSync(file, "utf8"));
if (!loaded.ok) throw new Error(`load failed: ${JSON.stringify(loaded.error)}`);
const doc = loaded.value;
const init: Record<string, unknown> = {};
if (maxit) init.maxIterations = Number(maxit);
if (len) init.maxPlanLength = Number(len);
const options = planner.PlannerOptions.create(init);
if (!options.ok) throw new Error("bad options");
const out = planner.plan(doc.state, doc.schemas, doc.goals[0].goal, options.value);
const strip = (s: string) => s.replace(/#[0-9]+/g, "#N");
if (out.kind === "success") {
  console.log(`OUT ok cost=${out.plan.totalCost.value} nodes=${out.diagnostics.nodesExpanded} plan=[${out.plan.steps.map((s) => s.toString()).join("; ")}]`);
} else {
  console.log(strip(`OUT FAIL ${out.failureKind} nodes=${out.diagnostics.nodesExpanded} closest=[${out.diagnostics.closestGoalSet.map((f) => f.toString()).join(", ")}] partial_len=${out.diagnostics.closestPartialPlanLength}`));
}

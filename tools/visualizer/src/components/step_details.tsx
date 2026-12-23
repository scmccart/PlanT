import type { ReactElement, ReactNode } from "react";
import { Button } from "@/components/ui/button";
import type { FactView, StepView } from "../planner/views.ts";
import { FactList } from "./fact_list.tsx";

/** One step explained: what it needed, added, and dropped, and every fact before and after. */
export function StepDetails({
  step,
  before,
  after,
  onShowInSearch,
}: {
  readonly step: StepView;
  readonly before: readonly FactView[];
  readonly after: readonly FactView[];
  readonly onShowInSearch: () => void;
}): ReactElement {
  const textsBefore = new Set(before.map((fact) => fact.text));
  const textsAfter = new Set(after.map((fact) => fact.text));
  // What changed is read from the two states. Adding a fact that was already there changes nothing.
  const gained = new Set([...textsAfter].filter((text) => !textsBefore.has(text)));
  const lost = new Set([...textsBefore].filter((text) => !textsAfter.has(text)));
  return (
    <section aria-label={`Details of ${step.text}`} className="space-y-3">
      <div>
        <h3 className="font-mono text-base font-semibold">{step.text}</h3>
        <p className="text-muted-foreground">
          Operator {step.operator}
          {step.args.length === 0 ? " with no arguments" : ` with ${step.args.join(", ")}`}, cost{" "}
          {step.cost}
        </p>
        <Button type="button" variant="link" className="h-auto p-0" onClick={onShowInSearch}>
          Show where the search found this step
        </Button>
      </div>
      <dl className="grid grid-cols-[auto_1fr] items-baseline gap-x-4 gap-y-2">
        <Row name="Needed">
          <FactList facts={step.needs} label="Needed" />
        </Row>
        <Row name="Added">
          <FactList facts={step.adds} label="Added" added={textsOf(step.adds)} />
        </Row>
        <Row name="Dropped">
          <FactList facts={step.drops} label="Dropped" dropped={textsOf(step.drops)} />
        </Row>
        <Row name="Before">
          <FactList facts={before} label="Facts before" dropped={lost} />
        </Row>
        <Row name="After">
          <FactList facts={after} label="Facts after" added={gained} />
        </Row>
      </dl>
    </section>
  );
}

function textsOf(facts: readonly FactView[]): ReadonlySet<string> {
  return new Set(facts.map((fact) => fact.text));
}

function Row({
  name,
  children,
}: {
  readonly name: string;
  readonly children: ReactNode;
}): ReactElement {
  return (
    <>
      <dt className="font-medium">{name}</dt>
      <dd>{children}</dd>
    </>
  );
}

import type { ReactElement, ReactNode } from "react";
import type { ChosenCondition, SearchNode } from "../planner/views.ts";
import {
  describeFate,
  describeMove,
  describeNoSupplier,
  describeRejection,
  isDeadEnd,
  moveName,
} from "../search/explain.ts";
import { FactList } from "./fact_list.tsx";

/** One search node explained: how it was reached, what was open, and what came of it. */
export function SearchDetails({
  node,
  step,
}: {
  readonly node: SearchNode;
  /** The number of the plan step this node introduced, if it did. */
  readonly step: number | null;
}): ReactElement {
  const total = node.cost + node.estimate;
  const alternatives = node.chosen.filter((each) => each.alternative);
  return (
    <section aria-label="Selected node" className="space-y-3">
      <div>
        <h3 className="font-mono text-base font-semibold break-words">{moveName(node)}</h3>
        <p className="text-muted-foreground">{describeMove(node)}</p>
        {step === null ? null : <p>This is step {step} of the plan.</p>}
      </div>
      <dl className="grid grid-cols-[auto_1fr] items-baseline gap-x-4 gap-y-2">
        <Row name="Still open">
          <FactList facts={node.open} label="Open conditions" />
        </Row>
        <Row name="Cost so far">{node.cost}</Row>
        <Row name="Estimate">
          {node.estimate} to go, so {total} in all. The planner expands the lowest total first.
        </Row>
        <Row name="Expanded">
          {node.expanded === null ? "Never" : `Number ${node.expanded.toLocaleString("en")}`}
        </Row>
        {node.chosen.length === 0 ? null : (
          <Row name="Worked on">
            <FactList
              facts={node.chosen.filter((each) => !each.alternative).map((each) => each.condition)}
              label="Conditions worked on"
            />
          </Row>
        )}
        {alternatives.length === 0 ? null : (
          <Row name="Then tried">
            <FactList
              facts={alternatives.map((each) => each.condition)}
              label="Alternative conditions"
            />
          </Row>
        )}
      </dl>
      <p className={isDeadEnd(node) ? "font-medium text-dropped" : "font-medium"}>
        {describeFate(node)}
      </p>
      {node.chosen.map((each, index) => (
        // biome-ignore lint/suspicious/noArrayIndexKey: a node's conditions never change order
        <Tried key={index} chosen={each} />
      ))}
    </section>
  );
}

/** What became of the candidates that did not make it into the tree. */
function Tried({ chosen }: { readonly chosen: ChosenCondition }): ReactElement | null {
  const noSupplier = describeNoSupplier(chosen);
  if (noSupplier !== null) return <p>{noSupplier}</p>;
  if (chosen.rejections.length === 0) return null;
  return (
    <div>
      <h4 className="font-medium">Rejected for {chosen.condition.text}</h4>
      <ul aria-label={`Rejected for ${chosen.condition.text}`} className="list-disc pl-5">
        {chosen.rejections.map((rejection) => {
          const text = describeRejection(rejection);
          return <li key={text}>{text}</li>;
        })}
      </ul>
    </div>
  );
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

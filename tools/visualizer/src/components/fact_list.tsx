import type { ReactElement } from "react";
import { Badge } from "@/components/ui/badge";
import { cn } from "@/lib/utils";
import type { FactView } from "../planner/views.ts";

/** A set of facts. Facts in `added` and `dropped` are marked in words as well as in colour. */
export function FactList({
  facts,
  label,
  added,
  dropped,
}: {
  readonly facts: readonly FactView[];
  readonly label: string;
  readonly added?: ReadonlySet<string>;
  readonly dropped?: ReadonlySet<string>;
}): ReactElement {
  if (facts.length === 0) return <p className="text-muted-foreground">None</p>;
  return (
    <ul aria-label={label} className="flex flex-wrap gap-1">
      {facts.map((fact, index) => {
        const isAdded = added?.has(fact.text) === true;
        const isDropped = dropped?.has(fact.text) === true;
        return (
          // biome-ignore lint/suspicious/noArrayIndexKey: a search node may hold one condition twice
          <li key={`${index}:${fact.text}`}>
            <Badge
              variant="outline"
              className={cn(
                "bg-background font-mono font-normal",
                isAdded && "border-added text-added",
                isDropped && "border-dropped text-dropped line-through",
              )}
            >
              {fact.text}
              {isAdded ? <span className="sr-only">, added</span> : null}
              {isDropped ? <span className="sr-only">, dropped</span> : null}
            </Badge>
          </li>
        );
      })}
    </ul>
  );
}

import type { ReactElement } from "react";
import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";
import type { StepView } from "../planner/views.ts";

/** The plan's steps in order with their costs. Choosing one jumps to the moment before it. */
export function StepList({
  steps,
  selected,
  done,
  onSelect,
}: {
  readonly steps: readonly StepView[];
  /** The step whose details are shown. */
  readonly selected: number;
  /** How many steps have finished at the current point. */
  readonly done: number;
  readonly onSelect: (index: number) => void;
}): ReactElement {
  return (
    <ol aria-label="Plan steps" className="space-y-0.5">
      {steps.map((step, index) => (
        // biome-ignore lint/suspicious/noArrayIndexKey: a plan may repeat a step, and its position is its identity
        <li key={`${index}:${step.text}`}>
          <Button
            type="button"
            variant="ghost"
            aria-current={index === selected ? "step" : undefined}
            className={cn(
              "h-auto w-full justify-start gap-3 border-l-4 border-l-transparent py-1.5 text-left font-normal",
              index === selected && "border-l-marker bg-accent",
            )}
            onClick={() => onSelect(index)}
          >
            <span className="w-5 text-right text-muted-foreground tabular-nums">{index + 1}</span>
            <span
              className={cn(
                "min-w-0 flex-1 truncate font-mono",
                index < done && "text-muted-foreground",
              )}
            >
              {step.text}
            </span>
            {index < done ? <span className="text-muted-foreground">done</span> : null}
            <span className="tabular-nums">cost {step.cost}</span>
          </Button>
        </li>
      ))}
    </ol>
  );
}

import {
  ChevronLeftIcon,
  ChevronRightIcon,
  MaximizeIcon,
  ZoomInIcon,
  ZoomOutIcon,
} from "lucide-react";
import { type ReactElement, type Ref, useMemo, useState } from "react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";
import type { SearchTrace } from "../planner/views.ts";
import { isDeadEnd } from "../search/explain.ts";
import { layoutTree } from "../search/layout.ts";
import { SearchTree, type ZoomRequest } from "../search/search_tree.tsx";
import { SearchDetails } from "./search_details.tsx";

/** The search behind the outcome. Mount it with a new `key` for each run. */
export function SearchPanel({
  search,
  selected,
  stale,
  onSelect,
  ref,
}: {
  readonly search: SearchTrace;
  /** The selected node's `id`. */
  readonly selected: number;
  readonly stale: boolean;
  readonly onSelect: (id: number) => void;
  readonly ref?: Ref<HTMLElement>;
}): ReactElement {
  return (
    <section ref={ref} aria-label="Search" className="scroll-mt-4 space-y-3">
      <h2 className="flex items-center gap-2 font-heading text-base font-medium">
        How the planner searched
        {stale ? <Badge variant="outline">Out of date</Badge> : null}
      </h2>
      {search.nodes.length === 0 ? (
        <p>No search was needed. The goal is already true in this world.</p>
      ) : (
        <Search search={search} selected={selected} stale={stale} onSelect={onSelect} />
      )}
    </section>
  );
}

function Search({
  search,
  selected,
  stale,
  onSelect,
}: {
  readonly search: SearchTrace;
  readonly selected: number;
  readonly stale: boolean;
  readonly onSelect: (id: number) => void;
}): ReactElement {
  const layout = useMemo(() => layoutTree(search.nodes), [search]);
  const path = useMemo(() => new Set(search.solutionPath), [search]);
  const order = useMemo(
    () =>
      search.nodes
        .filter((node) => node.expanded !== null)
        .sort((a, b) => (a.expanded ?? 0) - (b.expanded ?? 0)),
    [search],
  );
  const [zoom, setZoom] = useState<ZoomRequest | null>(null);
  const placed = layout.byId.get(selected) ?? layout.placed[0];
  const { node } = placed;
  // From a node that was never expanded, both buttons start from the beginning of the order.
  const position = node.expanded ?? 0;
  const earlier = [...order].reverse().find((each) => (each.expanded ?? 0) < position);
  const later = order.find((each) => (each.expanded ?? 0) > position);
  const deadEnds = order.filter(isDeadEnd);
  // After the last dead end comes the first one again.
  const deadEnd = deadEnds.find((each) => (each.expanded ?? 0) > position) ?? deadEnds[0];
  const step = search.stepNodes.indexOf(node.id);

  function request(kind: ZoomRequest["kind"]): void {
    setZoom({ id: (zoom?.id ?? 0) + 1, kind });
  }

  return (
    <>
      <p className="max-w-prose">
        The planner starts from the goal, at the top, and works backward. Each box shows the step or
        fact that led to it, then what is still to be supplied. The number in its corner is the
        order in which the planner took it up.
      </p>
      {search.nodes.length === search.created ? null : (
        <Alert>
          <AlertTitle>
            Showing {search.nodes.length.toLocaleString("en")} of{" "}
            {search.created.toLocaleString("en")} nodes
          </AlertTitle>
          <AlertDescription>
            These are the first ones the search created
            {search.solutionPath.length === 0 ? "" : ", and all of those on the way to the plan"}.
            The rest are left out of the picture only. The search itself covered them.
          </AlertDescription>
        </Alert>
      )}
      <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,5fr)_minmax(0,3fr)]">
        <div className="overflow-hidden rounded-xl bg-card ring-1 ring-foreground/10">
          <div className="flex flex-wrap items-center gap-x-4 gap-y-2 border-b px-3 py-2">
            {/* biome-ignore lint/a11y/useSemanticElements: a fieldset is for form fields */}
            <div role="group" aria-label="Order of expansion" className="flex flex-wrap gap-1">
              <Button
                type="button"
                variant="outline"
                size="sm"
                disabled={earlier === undefined}
                onClick={() => earlier && onSelect(earlier.id)}
              >
                <ChevronLeftIcon aria-hidden="true" />
                Previous expanded
              </Button>
              <Button
                type="button"
                variant="outline"
                size="sm"
                disabled={later === undefined}
                onClick={() => later && onSelect(later.id)}
              >
                Next expanded
                <ChevronRightIcon aria-hidden="true" />
              </Button>
              {deadEnd === undefined ? null : (
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={() => onSelect(deadEnd.id)}
                >
                  Next dead end
                </Button>
              )}
            </div>
            {/* biome-ignore lint/a11y/useSemanticElements: a fieldset is for form fields */}
            <div role="group" aria-label="Zoom" className="flex flex-wrap gap-1">
              <Button type="button" variant="outline" size="sm" onClick={() => request("out")}>
                <ZoomOutIcon aria-hidden="true" />
                Zoom out
              </Button>
              <Button type="button" variant="outline" size="sm" onClick={() => request("in")}>
                <ZoomInIcon aria-hidden="true" />
                Zoom in
              </Button>
              <Button type="button" variant="outline" size="sm" onClick={() => request("fit")}>
                <MaximizeIcon aria-hidden="true" />
                Zoom to fit
              </Button>
            </div>
          </div>
          <div className={cn(stale && "opacity-60 saturate-50")}>
            <SearchTree
              layout={layout}
              path={path}
              selected={placed}
              zoom={zoom}
              onSelect={onSelect}
            />
          </div>
          <Legend withPath={path.size > 0} />
        </div>
        <SearchDetails node={node} step={step === -1 ? null : step + 1} />
      </div>
    </>
  );
}

function Legend({ withPath }: { readonly withPath: boolean }): ReactElement {
  return (
    <div className="flex flex-wrap items-center gap-x-5 gap-y-1 border-t px-3 py-2 text-muted-foreground">
      <ul aria-label="Key" className="flex flex-wrap gap-x-5 gap-y-1">
        {withPath ? <Key name="On the way to the plan" swatch="border-marker bg-accent" /> : null}
        <Key name="Dead end" swatch="border-dropped" />
        <Key name="Never expanded" swatch="border-dashed border-input" />
      </ul>
      <p>Drag to move. Arrow keys go from node to node.</p>
    </div>
  );
}

function Key({ name, swatch }: { readonly name: string; readonly swatch: string }): ReactElement {
  return (
    <li className="flex items-center gap-1.5">
      <span aria-hidden="true" className={cn("h-3.5 w-5 rounded-sm border-2", swatch)} />
      {name}
    </li>
  );
}

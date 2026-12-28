import {
  type KeyboardEvent,
  memo,
  type PointerEvent,
  type ReactElement,
  useEffect,
  useId,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import { cn } from "@/lib/utils";
import type { SearchNode } from "../planner/views.ts";
import { isDeadEnd, moveName } from "./explain.ts";
import {
  type Direction,
  NODE_HEIGHT,
  NODE_WIDTH,
  neighbour,
  type PlacedNode,
  type TreeLayout,
} from "./layout.ts";
import {
  fitTree,
  isVisible,
  openingView,
  reveal,
  type Size,
  type Viewport,
  zoomAt,
} from "./viewport.ts";

const KEYS: Readonly<Record<string, Direction>> = {
  ArrowUp: "parent",
  ArrowDown: "child",
  ArrowLeft: "left",
  ArrowRight: "right",
  Home: "root",
};
const ZOOM_STEP = 1.3;
/** Trees up to this size are drawn whole, and larger ones only where they show. */
const DRAWN_WHOLE = 300;
/** Below this scale a node's text cannot be read, so it is left out. */
const TEXT_SCALE = 0.35;
/** How far the pointer moves before a press is a drag and not a click. */
const DRAG_THRESHOLD = 4;

/** What the zoom buttons ask of the tree. A new `id` makes the same request again. */
export interface ZoomRequest {
  readonly id: number;
  readonly kind: "in" | "out" | "fit";
}

/** One pass as a tree, with the goal at the top. Mount it with a new `key` for each pass. */
export function SearchTree({
  layout,
  path,
  selected,
  zoom,
  onSelect,
}: {
  readonly layout: TreeLayout;
  /** The nodes on the way to the returned plan. */
  readonly path: ReadonlySet<number>;
  readonly selected: PlacedNode;
  readonly zoom: ZoomRequest | null;
  readonly onSelect: (id: number) => void;
}): ReactElement {
  const area = useRef<HTMLDivElement>(null);
  const [size, setSize] = useState<Size>({ width: 800, height: 480 });
  // Until the user moves the view, it follows the size of the area.
  const [moved, setMoved] = useState<Viewport | null>(null);
  const view = moved ?? openingView(layout, size);
  const press = useRef<{ x: number; y: number; from: Viewport; dragging: boolean } | null>(null);
  const dragged = useRef(false);
  const prefix = useId();

  // The wheel listener and the effects below outlive a render, so they read the current values.
  const current = useRef({ view, size });
  current.current = { view, size };

  useLayoutEffect(() => {
    const element = area.current;
    if (element === null) return;
    const measure = (): void => {
      const { clientWidth: width, clientHeight: height } = element;
      if (width > 0 && height > 0) setSize({ width, height });
    };
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(element);
    return (): void => observer.disconnect();
  }, []);

  useEffect(() => {
    const now = current.current;
    const next = reveal(now.view, selected, now.size);
    if (next !== now.view) setMoved(next);
  }, [selected]);

  function zoomBy(factor: number): void {
    const now = current.current;
    const { width, height } = now.size;
    setMoved(zoomAt(now.view, factor, width / 2, height / 2));
  }

  function apply(kind: ZoomRequest["kind"]): void {
    if (kind === "fit") setMoved(fitTree(layout, current.current.size, selected));
    else zoomBy(kind === "in" ? ZOOM_STEP : 1 / ZOOM_STEP);
  }

  // A request made before this tree was mounted was meant for the tree of another pass.
  const carriedOut = useRef(zoom);
  // biome-ignore lint/correctness/useExhaustiveDependencies: a request is carried out once, when it arrives
  useEffect(() => {
    if (zoom === null || zoom === carriedOut.current) return;
    carriedOut.current = zoom;
    apply(zoom.kind);
  }, [zoom]);

  // React listens for the wheel passively, which cannot stop the browser zooming the whole page.
  useEffect(() => {
    const element = area.current;
    if (element === null) return;
    const onWheel = (event: WheelEvent): void => {
      if (!event.ctrlKey && !event.metaKey) return;
      event.preventDefault();
      const box = element.getBoundingClientRect();
      const now = current.current;
      setMoved(
        zoomAt(
          now.view,
          Math.exp(-event.deltaY / 300),
          event.clientX - box.left,
          event.clientY - box.top,
        ),
      );
    };
    element.addEventListener("wheel", onWheel, { passive: false });
    return (): void => element.removeEventListener("wheel", onWheel);
  }, []);

  function onKeyDown(event: KeyboardEvent): void {
    if (event.ctrlKey || event.metaKey || event.altKey) return;
    const direction = KEYS[event.key];
    if (direction !== undefined) onSelect(neighbour(layout, selected, direction, path).node.id);
    else if (event.key === "+" || event.key === "=") apply("in");
    else if (event.key === "-") apply("out");
    else if (event.key === "0") apply("fit");
    else return;
    event.preventDefault();
  }

  function onPointerDown(event: PointerEvent): void {
    dragged.current = false;
    if (event.button !== 0) return;
    press.current = { x: event.clientX, y: event.clientY, from: view, dragging: false };
  }

  function onPointerMove(event: PointerEvent): void {
    const start = press.current;
    if (start === null) return;
    const dx = event.clientX - start.x;
    const dy = event.clientY - start.y;
    if (!start.dragging) {
      if (Math.hypot(dx, dy) < DRAG_THRESHOLD) return;
      // Capturing sooner would take the click away from the node under the pointer.
      start.dragging = true;
      dragged.current = true;
      area.current?.setPointerCapture(event.pointerId);
    }
    setMoved({ scale: start.from.scale, x: start.from.x + dx, y: start.from.y + dy });
  }

  function endPress(): void {
    press.current = null;
  }

  const drawn = useMemo(
    () =>
      layout.placed.length <= DRAWN_WHOLE
        ? layout.placed
        : layout.placed.filter((each) => each === selected || isVisible(each, view, size)),
    [layout, selected, view, size],
  );

  return (
    <div
      ref={area}
      role="tree"
      tabIndex={0}
      aria-label="Search tree"
      aria-activedescendant={`${prefix}${selected.node.id}`}
      className="h-[clamp(20rem,60vh,40rem)] cursor-grab touch-none overflow-hidden outline-none select-none focus-visible:ring-3 focus-visible:ring-ring focus-visible:ring-inset active:cursor-grabbing"
      onKeyDown={onKeyDown}
      onPointerDown={onPointerDown}
      onPointerMove={onPointerMove}
      onPointerUp={endPress}
      onPointerCancel={endPress}
    >
      <svg role="presentation" width="100%" height="100%" className="block">
        <g transform={`translate(${view.x} ${view.y}) scale(${view.scale})`} data-drawing="search">
          <Drawing
            drawn={drawn}
            path={path}
            selected={selected.node.id}
            withText={view.scale >= TEXT_SCALE}
            prefix={prefix}
            onPick={(id: number) => {
              if (!dragged.current) onSelect(id);
            }}
          />
        </g>
      </svg>
    </div>
  );
}

/** Everything that moves with the view. Moving a small tree does not draw it again. */
const Drawing = memo(
  function Drawing({
    drawn,
    path,
    selected,
    withText,
    prefix,
    onPick,
  }: {
    readonly drawn: readonly PlacedNode[];
    readonly path: ReadonlySet<number>;
    readonly selected: number;
    readonly withText: boolean;
    readonly prefix: string;
    readonly onPick: (id: number) => void;
  }): ReactElement {
    return (
      <>
        {drawn.map((each) =>
          each.parent === null ? null : (
            <path
              key={each.node.id}
              d={edge(each.parent, each)}
              strokeDasharray={each.node.alternative ? "2 4" : undefined}
              className={cn(
                "fill-none stroke-input stroke-[1.5] [vector-effect:non-scaling-stroke]",
                path.has(each.node.id) && "stroke-marker stroke-3",
              )}
            />
          ),
        )}
        {drawn.map((each) => (
          <Node
            key={each.node.id}
            placed={each}
            onPath={path.has(each.node.id)}
            selected={each.node.id === selected}
            withText={withText}
            id={`${prefix}${each.node.id}`}
            onPick={onPick}
          />
        ))}
      </>
    );
  },
  // `onPick` is new on every render but always does the same thing.
  (before, after) =>
    before.drawn === after.drawn &&
    before.path === after.path &&
    before.selected === after.selected &&
    before.withText === after.withText,
);

function edge(from: PlacedNode, to: PlacedNode): string {
  const x1 = from.x + NODE_WIDTH / 2;
  const y1 = from.y + NODE_HEIGHT;
  const x2 = to.x + NODE_WIDTH / 2;
  const middle = (y1 + to.y) / 2;
  return `M${x1} ${y1}C${x1} ${middle} ${x2} ${middle} ${x2} ${to.y}`;
}

function Node({
  placed,
  onPath,
  selected,
  withText,
  id,
  onPick,
}: {
  readonly placed: PlacedNode;
  readonly onPath: boolean;
  readonly selected: boolean;
  readonly withText: boolean;
  readonly id: string;
  readonly onPick: (id: number) => void;
}): ReactElement {
  const { node, omitted } = placed;
  const dead = isDeadEnd(node);
  const { siblings, position } = place(placed);
  return (
    <g
      id={id}
      role="treeitem"
      tabIndex={-1}
      aria-label={label(node, onPath, dead)}
      aria-selected={selected}
      aria-level={placed.depth + 1}
      aria-setsize={siblings}
      aria-posinset={position}
      data-node={node.id}
      data-on-path={onPath}
      data-dead-end={dead}
      data-alternative={node.alternative}
      transform={`translate(${placed.x} ${placed.y})`}
      className="cursor-pointer outline-none"
      onClick={() => onPick(node.id)}
    >
      {selected ? (
        <rect
          x={-5}
          y={-5}
          width={NODE_WIDTH + 10}
          height={NODE_HEIGHT + 10}
          rx={12}
          className="fill-none stroke-ring stroke-3 [vector-effect:non-scaling-stroke]"
        />
      ) : null}
      <rect
        width={NODE_WIDTH}
        height={NODE_HEIGHT}
        rx={8}
        strokeDasharray={node.expanded === null ? "5 4" : undefined}
        className={cn(
          "fill-card stroke-input stroke-[1.5] [vector-effect:non-scaling-stroke]",
          node.expanded === null && "fill-background",
          dead && "stroke-dropped",
          onPath && "fill-accent stroke-marker stroke-2",
        )}
      />
      {withText ? (
        <>
          <text
            x={10}
            y={20}
            className={cn(
              "fill-foreground font-mono text-[12px]",
              node.move?.kind !== "resolved" && "font-bold",
            )}
          >
            {shorten(moveName(node), 21)}
          </text>
          {node.expanded === null ? null : (
            <text
              x={NODE_WIDTH - 10}
              y={20}
              textAnchor="end"
              className="fill-muted-foreground text-[12px] tabular-nums"
            >
              {node.expanded}
            </text>
          )}
          <text x={10} y={40} className="fill-foreground font-mono text-[11px]">
            {node.open.length === 0
              ? "nothing left"
              : shorten(node.open.map((fact) => fact.text).join(", "), 26)}
          </text>
          <text x={10} y={59} className="fill-muted-foreground text-[12px]">
            cost {node.cost}, estimate {node.estimate}
          </text>
          {dead ? (
            <text
              x={NODE_WIDTH - 10}
              y={59}
              textAnchor="end"
              className="fill-dropped text-[12px] font-semibold"
            >
              dead end
            </text>
          ) : null}
          {node.alternative ? (
            <text
              x={NODE_WIDTH / 2}
              y={-9}
              textAnchor="middle"
              className="fill-muted-foreground stroke-card stroke-4 text-[11px] [paint-order:stroke]"
            >
              alternative
            </text>
          ) : null}
          {omitted > 0 ? (
            <text
              x={NODE_WIDTH / 2}
              y={NODE_HEIGHT + 20}
              textAnchor="middle"
              className="fill-muted-foreground stroke-card stroke-4 text-[11px] [paint-order:stroke]"
            >
              {omitted.toLocaleString("en")} more not shown
            </text>
          ) : null}
        </>
      ) : null}
    </g>
  );
}

function place(placed: PlacedNode): { readonly siblings: number; readonly position: number } {
  const siblings = placed.parent?.children ?? [placed];
  return { siblings: siblings.length, position: siblings.indexOf(placed) + 1 };
}

function shorten(text: string, length: number): string {
  const characters = [...text];
  return characters.length <= length ? text : `${characters.slice(0, length - 1).join("")}…`;
}

function label(node: SearchNode, onPath: boolean, dead: boolean): string {
  const open = node.open.map((fact) => fact.text).join(", ");
  return [
    moveName(node),
    ...(node.alternative ? ["an alternative"] : []),
    open === "" ? "nothing left to supply" : `still to supply: ${open}`,
    `cost ${node.cost}, estimate ${node.estimate}`,
    node.expanded === null ? "never expanded" : `expanded number ${node.expanded}`,
    ...(dead ? ["dead end"] : []),
    ...(onPath ? ["on the way to the plan"] : []),
  ].join("; ");
}

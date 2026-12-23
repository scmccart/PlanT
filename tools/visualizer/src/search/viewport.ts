import { NODE_HEIGHT, NODE_WIDTH, type PlacedNode, type TreeLayout } from "./layout.ts";

/** What part of the drawing shows: a point `p` of the drawing appears at `p * scale + (x, y)`. */
export interface Viewport {
  readonly x: number;
  readonly y: number;
  readonly scale: number;
}

/** The size of the area the drawing shows in. */
export interface Size {
  readonly width: number;
  readonly height: number;
}

const PADDING = 24;
const LARGEST = 2;
/** The smallest scale to open at: below it, the text in a node is hard to read. */
const READABLE = 1;
/** The smallest scale to zoom out to: below it, a node is too small to see. */
export const SMALLEST = 0.1;

function fitScale(layout: TreeLayout, size: Size): number {
  return Math.min(
    1,
    (size.width - 2 * PADDING) / Math.max(1, layout.width),
    (size.height - 2 * PADDING) / Math.max(1, layout.height),
  );
}

/**
 * Shows the whole tree. One too large for that is shown at the smallest scale, around `selected`,
 * because fitting it would make its nodes too small to see.
 */
export function fitTree(layout: TreeLayout, size: Size, selected: PlacedNode): Viewport {
  const scale = fitScale(layout, size);
  if (scale < SMALLEST) return centre(selected, SMALLEST, size);
  return { scale, x: (size.width - layout.width * scale) / 2, y: PADDING };
}

function centre(placed: PlacedNode, scale: number, size: Size): Viewport {
  return {
    scale,
    x: size.width / 2 - (placed.x + NODE_WIDTH / 2) * scale,
    y: size.height / 2 - (placed.y + NODE_HEIGHT / 2) * scale,
  };
}

/** Shows the root at the top, at a size that can be read. */
export function openingView(layout: TreeLayout, size: Size): Viewport {
  const scale = Math.max(READABLE, fitScale(layout, size));
  const root = layout.placed[0];
  // A tree that fits across is centred whole. A wider one is centred on its root.
  const middle = layout.width * scale <= size.width ? layout.width / 2 : root.x + NODE_WIDTH / 2;
  return { scale, x: size.width / 2 - middle * scale, y: PADDING };
}

/** Zooms by `factor`, keeping the point at `(x, y)` of the area where it is. */
export function zoomAt(view: Viewport, factor: number, x: number, y: number): Viewport {
  const scale = Math.min(LARGEST, Math.max(SMALLEST, view.scale * factor));
  const ratio = scale / view.scale;
  return { scale, x: x - (x - view.x) * ratio, y: y - (y - view.y) * ratio };
}

/** Moves the view, if it must, so that a node shows in full. */
export function reveal(view: Viewport, placed: PlacedNode, size: Size): Viewport {
  const left = placed.x * view.scale + view.x;
  const top = placed.y * view.scale + view.y;
  const width = NODE_WIDTH * view.scale;
  const height = NODE_HEIGHT * view.scale;
  const seen = left >= 0 && top >= 0 && left + width <= size.width && top + height <= size.height;
  return seen ? view : centre(placed, view.scale, size);
}

/** Whether any of a node, or the line down to it from its parent, shows. */
export function isVisible(placed: PlacedNode, view: Viewport, size: Size): boolean {
  const from = placed.parent ?? placed;
  const left = Math.min(placed.x, from.x) * view.scale + view.x;
  const right = (Math.max(placed.x, from.x) + NODE_WIDTH) * view.scale + view.x;
  const top = from.y * view.scale + view.y;
  const bottom = (placed.y + NODE_HEIGHT) * view.scale + view.y;
  return right >= 0 && left <= size.width && bottom >= 0 && top <= size.height;
}

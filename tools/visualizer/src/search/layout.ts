import type { SearchNode } from "../planner/views.ts";

/** The size of a drawn node, and the space around it. */
export const NODE_WIDTH = 208;
export const NODE_HEIGHT = 70;
const COLUMN: number = NODE_WIDTH + 20;
const ROW: number = NODE_HEIGHT + 34;

/** A node with its place in the drawing. `x` and `y` are its top left corner. */
export interface PlacedNode {
  readonly node: SearchNode;
  readonly x: number;
  readonly y: number;
  readonly depth: number;
  readonly parent: PlacedNode | null;
  /** The recorded children, by ascending `id`. */
  readonly children: readonly PlacedNode[];
  /** How many children the trace leaves out. */
  readonly omitted: number;
}

/** One pass of a search, drawn. */
export interface TreeLayout {
  /** By ascending `id`, the root first. */
  readonly placed: readonly PlacedNode[];
  readonly byId: ReadonlyMap<number, PlacedNode>;
  readonly width: number;
  readonly height: number;
}

/**
 * Lays out one pass, whose root is the first of `nodes`. Places each node one row below its parent and centred over its own descendants, whose columns no
 * other branch uses. It goes through the nodes in order of `id` instead of recursing, because a
 * search can be thousands of nodes deep.
 */
export function layoutTree(nodes: readonly SearchNode[]): TreeLayout {
  // How many columns each node's branch takes: one for each node in it without children.
  const columns = new Map<number, number>();
  for (const node of [...nodes].reverse()) {
    const own = columns.get(node.id) ?? 1;
    columns.set(node.id, own);
    if (node.parent !== null) columns.set(node.parent, (columns.get(node.parent) ?? 0) + own);
  }

  const byId = new Map<number, PlacedNode & { readonly children: PlacedNode[] }>();
  // The first column not yet given to a child, for each node.
  const nextColumn = new Map<number, number>();
  const shown = new Map<number, number>();
  for (const { parent } of nodes) {
    if (parent !== null) shown.set(parent, (shown.get(parent) ?? 0) + 1);
  }
  let deepest = 0;
  for (const node of nodes) {
    const parent = node.parent === null ? null : (byId.get(node.parent) ?? null);
    const first = node.parent === null ? 0 : (nextColumn.get(node.parent) ?? 0);
    const own = columns.get(node.id) ?? 1;
    if (node.parent !== null) nextColumn.set(node.parent, first + own);
    nextColumn.set(node.id, first);
    const depth = parent === null ? 0 : parent.depth + 1;
    deepest = Math.max(deepest, depth);
    const created = node.chosen.reduce((sum, each) => sum + each.created, 0);
    const placed = {
      node,
      x: (first + (own - 1) / 2) * COLUMN,
      y: depth * ROW,
      depth,
      parent,
      children: [],
      omitted: created - (shown.get(node.id) ?? 0),
    };
    byId.set(node.id, placed);
    parent === null || byId.get(parent.node.id)?.children.push(placed);
  }
  const root = nodes[0]?.id ?? 0;
  return {
    placed: [...byId.values()],
    byId,
    width: Math.max(0, (columns.get(root) ?? 0) * COLUMN - (COLUMN - NODE_WIDTH)),
    height: nodes.length === 0 ? 0 : deepest * ROW + NODE_HEIGHT,
  };
}

/** A way to move from one node to another. */
export type Direction = "parent" | "child" | "left" | "right" | "root";

/**
 * The node one move away from `from`, or `from` itself at an edge. Down follows the path to the
 * plan where there is one. Left and right go along the row, from one branch into the next.
 */
export function neighbour(
  layout: TreeLayout,
  from: PlacedNode,
  direction: Direction,
  path: ReadonlySet<number>,
): PlacedNode {
  switch (direction) {
    case "root":
      return layout.placed[0];
    case "parent":
      return from.parent ?? from;
    case "child":
      return from.children.find((child) => path.has(child.node.id)) ?? from.children[0] ?? from;
    case "left":
    case "right": {
      const sign = direction === "left" ? -1 : 1;
      let nearest = from;
      let gap = Number.POSITIVE_INFINITY;
      for (const each of layout.placed) {
        const distance = (each.x - from.x) * sign;
        if (each.depth === from.depth && distance > 0 && distance < gap) {
          nearest = each;
          gap = distance;
        }
      }
      return nearest;
    }
  }
}

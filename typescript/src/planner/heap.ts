/** An item the planner's open list can order: lower `f` first, lower `sequence` among equal `f`. */
export interface HeapKeyed {
  /** The priority: accumulated cost plus the heuristic estimate. */
  readonly f: number;
  /** The push-order tie-break; unique per heap, so the order is total and FIFO among equal `f`. */
  readonly sequence: number;
}

/**
 * A binary min-heap keyed `(f, sequence)`: the planner's open list. Minimum by `f`, first-in
 * first-out among equal `f`, which makes the search order, and so the returned plan, deterministic.
 * Mutable by design: it is call-local search state that never escapes `plan`.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export class SearchHeap<T extends HeapKeyed> {
  readonly #items: T[] = [];

  /** The number of items currently held. */
  get size(): number {
    return this.#items.length;
  }

  /** Removes every item. */
  clear(): void {
    this.#items.length = 0;
  }

  /** Adds `item`. */
  push(item: T): void {
    const items = this.#items;
    let child = items.length;
    items.push(item);
    while (child > 0) {
      const parent = (child - 1) >> 1;
      if (!before(item, items[parent])) break;
      items[child] = items[parent];
      child = parent;
    }
    items[child] = item;
  }

  /** Removes and returns the least item. Popping an empty heap is an internal invariant break. */
  pop(): T {
    const items = this.#items;
    const top = items[0];
    if (top === undefined) throw new Error("Planner bug: pop on an empty open list");
    const last = items.pop() as T;
    const count = items.length;
    if (count > 0) {
      let parent = 0;
      for (;;) {
        let child = 2 * parent + 1;
        if (child >= count) break;
        if (child + 1 < count && before(items[child + 1], items[child])) child++;
        if (!before(items[child], last)) break;
        items[parent] = items[child];
        parent = child;
      }
      items[parent] = last;
    }
    return top;
  }
}

function before(a: HeapKeyed, b: HeapKeyed): boolean {
  return a.f < b.f || (a.f === b.f && a.sequence < b.sequence);
}

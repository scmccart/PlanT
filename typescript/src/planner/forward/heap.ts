/**
 * A binary min-heap under a comparison. The order of items that compare equal is unspecified, so a
 * caller whose results depend on the order gives a total one.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export class MinHeap<T> {
  readonly #items: T[] = [];
  readonly #compare: (a: T, b: T) => number;

  constructor(compare: (a: T, b: T) => number) {
    this.#compare = compare;
  }

  clear(): void {
    this.#items.length = 0;
  }

  push(item: T): void {
    const items = this.#items;
    let child = items.length;
    items.push(item);
    while (child > 0) {
      const parent = (child - 1) >> 1;
      if (this.#compare(item, items[parent]) >= 0) break;
      items[child] = items[parent];
      child = parent;
    }
    items[child] = item;
  }

  /** Removes and returns the least item, or `undefined` when empty. */
  pop(): T | undefined {
    const items = this.#items;
    const top = items[0];
    const last = items.pop();
    const count = items.length;
    if (count > 0 && last !== undefined) {
      let parent = 0;
      for (;;) {
        let child = 2 * parent + 1;
        if (child >= count) break;
        if (child + 1 < count && this.#compare(items[child + 1], items[child]) < 0) child++;
        if (this.#compare(items[child], last) >= 0) break;
        items[parent] = items[child];
        parent = child;
      }
      items[parent] = last;
    }
    return top;
  }
}

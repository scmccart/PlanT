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
export declare class SearchHeap<T extends HeapKeyed> {
    #private;
    /** The number of items currently held. */
    get size(): number;
    /** Adds `item`. */
    push(item: T): void;
    /** Removes and returns the least item. Popping an empty heap is an internal invariant break. */
    pop(): T;
}

/**
 * Placeholder module for the unification engine layer.
 *
 * Per the layering contract (see ADR-0001 and `docs/designs/planner.md`), this layer has no
 * dependencies on the other layers: the fact store depends on it, and the planner depends on
 * both. This is a skeleton module; the port itself is a future epic.
 */

/** Placeholder symbol marking this module as the unification layer's entry point. */
export const UNIFICATION_LAYER_PLACEHOLDER = "unification";

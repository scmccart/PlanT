/**
 * Entry point for the `@scmccart/plant` package.
 *
 * The three layers are re-exported as namespaces, so a consumer writes
 * `import { planner } from "@scmccart/plant"`. The layering contract (see ADR-0001 and
 * `docs/designs/planner.md`) is unchanged by this module: it only re-exports, and each layer keeps
 * its own dependencies. The layers are skeletons; the port itself is a future epic, and this shape
 * may be revised while the version is below 1.0.
 *
 * @module
 */

/** The unification layer: no dependencies on the other layers. */
export * as unification from "./unification/mod.ts";
/** The fact store layer: depends only on the unification layer. */
export * as factStore from "./fact_store/mod.ts";
/** The planner layer: depends on the unification and fact store layers. */
export * as planner from "./planner/mod.ts";

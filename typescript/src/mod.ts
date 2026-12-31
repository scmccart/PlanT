/**
 * Entry point for the `@scmccart/planter` package.
 *
 * The four layers are re-exported as namespaces, so a consumer writes
 * `import { planner } from "@scmccart/planter"`. The layering contract (see ADR-0001, ADR-0011, and
 * `docs/designs/planner.md`) is unchanged by this module: it only re-exports, and each layer keeps
 * its own dependencies. This shape may be revised while the version is below 1.0.
 *
 * @module
 */

/** The unification layer: no dependencies on the other layers. */
export * as unification from "./unification/mod.ts";
/** The fact store layer: depends only on the unification layer. */
export * as factStore from "./fact_store/mod.ts";
/** The planner layer: depends on the unification and fact store layers. */
export * as planner from "./planner/mod.ts";
/**
 * The language layer: loads and writes the Planter language. Depends on the other three layers;
 * none of them depends on it.
 */
export * as language from "./language/mod.ts";

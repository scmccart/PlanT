/**
 * The Planter language: a small declarative text format holding a planning domain and problem
 * (initial facts, limits, operator schemas, and goals) that loads into values and writes back.
 *
 * ```text
 * // facts
 * mature(oak3).
 * axeAvailable.
 *
 * // limits: a tree is mature or felled, never both
 * limit 1 per ?tree mature(?tree), felled(?tree).
 *
 * // operators
 * operator ChopLog(?tree) cost 4
 *     needs mature(?tree), hasAxe
 *     adds log(?tree), felled(?tree)
 *     drops mature(?tree).
 *
 * // goals
 * ?- hasFirewood.
 * ```
 *
 * The grammar, the lexical rules, the error kinds, and the canonical layout are
 * `docs/designs/language.md`, a contract every Planter implementation shares (ADR-0011) and that the
 * conformance suite under `fixtures/language/` pins as data.
 *
 * - {@link load}: text in, a {@link Document} or {@link LoadErrors} out. The syntax phase stops at
 *   the first error; the semantic phase (goal naming and the registration of operators and
 *   limits) collects every error. Each {@link LoadError} carries a kind from the design's fixed list and a 1-based line
 *   and column, the column counted in Unicode code points.
 * - {@link write}: a {@link Document} in, canonical text or a {@link WriteError} out. The text
 *   loads back to an equal document, and writing that document again gives the same text.
 * - {@link Document}: the initial state, the validated schema set, and the goals, each a
 *   {@link NamedGoal}. Construction enforces the goal-naming rule ({@link DocumentError}), so a
 *   host can build a document from values and write it.
 *
 * Both `load` and `write` are pure: no IO, and no throw on any input. Expected failures are
 * values. A fact's `toString()` (its display form, used in plans and diagnostics) never quotes a
 * string, so it is lossy for a string such as `0042` or `Old Tom`; the writer's language form
 * quotes it and reads back as the same value.
 *
 * Per the layering contract (ADR-0001, ADR-0011), this layer sits above the planner: it depends on
 * the unification, fact store, and planner layers, and none of them depends on it. It adds no
 * runtime dependency.
 *
 * @module
 */

export { load } from "./load.ts";
export { write, WriteError } from "./writer.ts";
export type { WriteErrorKind } from "./writer.ts";
export { Document, DocumentError, NamedGoal } from "./document.ts";
export type { DocumentErrorKind } from "./document.ts";
export { LoadError, LoadErrors } from "./error.ts";
export type { LoadErrorKind, LoadPhase } from "./error.ts";
export { RESERVED_WORDS } from "./lexer.ts";
export type { ReservedWord } from "./lexer.ts";

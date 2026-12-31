import { factStore, language, planner, unification } from "planter";
import type { ErrorView, FactView, WorldGoalView, WorldView } from "./views.ts";

const GOAL_MARKER = "?- ";
/** A goal clause that brings its own marker, and perhaps a name before it. */
const MARKED = /^\s*(?:[A-Za-z][A-Za-z0-9_]*\s*)?\?-/;

/** A goal field's text, read. */
export type GoalReading =
  | { readonly ok: true; readonly goal: planner.Goal }
  | { readonly ok: false; readonly errors: readonly ErrorView[] };

const EMPTY_GOAL: GoalReading = {
  ok: false,
  errors: [goalError("emptyGoal", 1, 1, "enter at least one condition")],
};

/** A world text, read into the library's own value. */
export type WorldReading =
  | { readonly ok: true; readonly document: language.Document }
  | { readonly ok: false; readonly errors: readonly ErrorView[] };

/** Loads the world with the port's own loader. */
export function readWorld(text: string): WorldReading {
  const loaded = language.load(text);
  return loaded.ok
    ? { ok: true, document: loaded.value }
    : { ok: false, errors: loaded.error.errors.map((error) => errorView(error)) };
}

/** Loads the world and describes it for display. */
export function viewWorld(text: string): WorldView {
  const reading = readWorld(text);
  if (!reading.ok) return reading;
  const { state, schemas, goals } = reading.document;
  return {
    ok: true,
    initial: stateView(state),
    operators: schemas.schemas.map((schema) => schema.name),
    goals: goals.map(
      (named): WorldGoalView => ({
        name: named.name ?? null,
        text: goalText(named.goal),
      }),
    ),
  };
}

/**
 * Loads the goal field as a document of its own, so that it cannot clash with the world's goals or
 * change the world. The marker and the final period are added when the user left them out, and
 * error positions are moved back to where the user typed.
 */
export function readGoal(text: string): GoalReading {
  if (text.trim() === "") return EMPTY_GOAL;
  const prefix = MARKED.test(text) ? "" : GOAL_MARKER;
  // A period after a line comment would be part of the comment, so it goes on its own line.
  const lastLine = text.slice(text.lastIndexOf("\n") + 1);
  const suffix = text.trimEnd().endsWith(".") ? "" : lastLine.includes("//") ? "\n." : ".";

  const loaded = language.load(prefix + text + suffix);
  if (!loaded.ok) {
    const end = endOf(text);
    return {
      ok: false,
      errors: loaded.error.errors.map((error) => {
        const column = error.line === 1 ? Math.max(1, error.column - prefix.length) : error.column;
        // An error on the period this function added means the user's own text stopped too soon.
        const pastEnd = error.line > end.line || (error.line === end.line && column >= end.column);
        return pastEnd
          ? goalError(error.kind, end.line, end.column, "the goal ends before it is complete")
          : goalError(error.kind, error.line, column, error.message);
      }),
    };
  }

  const { state, schemas, goals } = loaded.value;
  if (goals.length !== 1 || state.size > 0 || schemas.schemas.length > 0) {
    return {
      ok: false,
      errors: [
        goalError("notOneGoal", 1, 1, "enter exactly one goal, with no facts and no operators"),
      ],
    };
  }
  const { goal } = goals[0];
  return goal.conditions.length + goal.comparisons.length === 0 ? EMPTY_GOAL : { ok: true, goal };
}

function goalError(kind: string, line: number, column: number, message: string): ErrorView {
  return { kind, line, column, message };
}

function errorView(error: language.LoadError): ErrorView {
  return { kind: error.kind, line: error.line, column: error.column, message: error.message };
}

/** The 1-based position just after the last character, with columns counted in code points. */
function endOf(text: string): { readonly line: number; readonly column: number } {
  const lines = text.split("\n");
  return { line: lines.length, column: [...lines[lines.length - 1]].length + 1 };
}

/** Describes one fact or condition. */
export function factView(fact: unification.Fact | unification.GroundFact): FactView {
  return {
    text: goalText(
      planner.Goal.of([fact instanceof unification.GroundFact ? fact.toFact() : fact]),
    ),
    functor: fact.functor,
    args: fact.args.map(String),
  };
}

/** Every fact of a state, in the planner design's canonical order. */
export function stateView(state: factStore.State): readonly FactView[] {
  return [...state.facts()].sort(unification.compareCanonical).map(factView);
}

/**
 * A goal as goal-field text. The port's writer spells it, so a string such as `"Old Tom"` keeps the
 * quotes that `toString` leaves out. A renamed variable has no written form, so a goal holding one
 * falls back to the display form.
 */
function goalText(goal: planner.Goal): string {
  const display = [...goal.conditions, ...goal.comparisons].map(String).join(", ");
  const schemas = planner.SchemaSet.create([]);
  if (!schemas.ok) return display;
  const named = language.NamedGoal.anonymous(goal);
  const document = language.Document.create(factStore.State.empty(), schemas.value, [named]);
  if (!document.ok) return display;
  const written = language.write(document.value);
  return written.ok ? written.value.slice(GOAL_MARKER.length).replace(/\.\n$/, "") : display;
}

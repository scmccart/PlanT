import type { FactView, StepView } from "../planner/views.ts";
import type { Action, Drawing, Place, SceneBinding } from "./binding.ts";

/** One drawn fact. */
export interface SceneObject {
  /** The fact's text. */
  readonly id: string;
  readonly draw: Drawing;
  /** The argument that names the object, such as `oak1`; empty when it has none. */
  readonly label: string;
  readonly x: number;
  /** 1 when fully there; between 0 and 1 while a step is adding or removing it. */
  readonly presence: number;
  /** Whether the lumberjack is carrying it. */
  readonly carried: boolean;
}

/** The lumberjack at one moment. */
export interface Lumberjack {
  readonly x: number;
  readonly facing: "left" | "right";
  readonly pose: "idle" | "walk" | Action;
  /** How far through the current walk or action, from 0 to 1. */
  readonly phase: number;
}

/** Everything the picture shows at one moment. */
export interface SceneState {
  readonly lumberjack: Lumberjack;
  readonly objects: readonly SceneObject[];
  /** The facts true now that have no picture. */
  readonly unbound: readonly FactView[];
  /** The step under way, or `null` at a step boundary. */
  readonly acting: { readonly text: string; readonly bound: boolean } | null;
  /** How far to shrink objects that have their own spots, so that many of them still fit. */
  readonly spotScale: number;
}

/** One step's movements, fixed when the plan arrives. */
interface Script {
  readonly action: Action;
  readonly bound: boolean;
  /** Where the lumberjack stands before the step. */
  readonly from: number;
  /** Where he collects something first; equal to `from` when there is nothing to collect. */
  readonly via: number;
  /** Where he acts, and where the step leaves him. */
  readonly to: number;
  /** Whether he carries the facts the step drops from `via` to `to`. */
  readonly carries: boolean;
  readonly viaMs: number;
  readonly toMs: number;
  readonly actionMs: number;
}

/** A plan made ready for playing. */
export interface Stage {
  readonly binding: SceneBinding;
  readonly steps: readonly StepView[];
  readonly states: readonly (readonly FactView[])[];
  readonly spots: ReadonlyMap<string, number>;
  readonly scripts: readonly Script[];
}

const WALK_UNITS_PER_MS = 0.24;
const ACTION_MS: Readonly<Record<Action, number>> = {
  pickUp: 800,
  swing: 1900,
  saw: 1900,
  repair: 1900,
  light: 1200,
  eat: 1400,
  gather: 1500,
  generic: 1400,
};
/** The lumberjack stands this far to the left of what he works on. */
const REACH = 34;
/** The ground one full-size tree needs. */
const FULL_SPOT = 95;
/** The last part of an action, in which its effects appear. */
const EFFECT_FROM = 0.6;

/**
 * Prepares a plan for playing. `states` holds the fact set before the first step and after each
 * one; with no plan, pass the initial facts alone.
 */
export function buildStage(
  binding: SceneBinding,
  states: readonly (readonly FactView[])[],
  steps: readonly StepView[] = [],
): Stage {
  const spots = layOutSpots(binding, states);
  const scripts: Script[] = [];
  let from = binding.places[binding.home] - REACH;
  for (const step of steps) {
    const script = scriptFor(binding, spots, step, from);
    scripts.push(script);
    from = script.to;
  }
  return { binding, steps, states, spots, scripts };
}

/** Each step's length in milliseconds, for the playback clock. */
export function stepDurations(stage: Stage): readonly number[] {
  return stage.scripts.map((script) => script.viaMs + script.toMs + script.actionMs);
}

/**
 * The picture `progress` of the way through step `step`. Pure: at a step boundary it depends only
 * on the facts there and on where the steps before it leave the lumberjack, so every way of
 * reaching a point shows the same picture.
 */
export function sceneAt(stage: Stage, step: number, progress: number): SceneState {
  const facts = stage.states[step];
  const script = stage.scripts[step];
  if (script === undefined || progress <= 0) {
    const last = stage.scripts[step - 1];
    const x = last?.to ?? stage.binding.places[stage.binding.home] - REACH;
    return compose(stage, facts, { x, facing: "right", pose: "idle", phase: 0 }, null, null);
  }

  const current = stage.steps[step];
  const elapsed = progress * (script.viaMs + script.toMs + script.actionMs);
  const acting = { text: current.text, bound: script.bound };
  if (elapsed < script.viaMs) {
    const phase = elapsed / script.viaMs;
    return compose(stage, facts, walking(script.from, script.via, phase), null, acting);
  }
  if (elapsed < script.viaMs + script.toMs) {
    const phase = (elapsed - script.viaMs) / script.toMs;
    const change = { step: current, carrying: script.carries, effect: 0 };
    return compose(stage, facts, walking(script.via, script.to, phase), change, acting);
  }
  const phase = (elapsed - script.viaMs - script.toMs) / script.actionMs;
  const effect = Math.max(0, (phase - EFFECT_FROM) / (1 - EFFECT_FROM));
  return compose(
    stage,
    facts,
    { x: script.to, facing: "right", pose: script.action, phase },
    { step: current, carrying: script.carries, effect },
    acting,
  );
}

interface Change {
  readonly step: StepView;
  readonly carrying: boolean;
  /** How far the step's effects have appeared, from 0 to 1. */
  readonly effect: number;
}

function walking(from: number, to: number, phase: number): Lumberjack {
  return {
    x: from + (to - from) * phase,
    facing: to < from ? "left" : "right",
    pose: "walk",
    phase,
  };
}

function compose(
  stage: Stage,
  facts: readonly FactView[],
  lumberjack: Lumberjack,
  change: Change | null,
  acting: SceneState["acting"],
): SceneState {
  const objects: SceneObject[] = [];
  const unbound: FactView[] = [];
  const dropped = new Set(change?.step.drops.map((fact) => fact.text));
  const added = new Set(change?.step.adds.map((fact) => fact.text));

  const draw = (fact: FactView, presence: number, carried: boolean): boolean => {
    const binding = lookUp(stage.binding.facts, `${fact.functor}/${fact.args.length}`);
    if (binding === undefined) return false;
    const x =
      carried || binding.at === "lumberjack" ? lumberjack.x : resolve(stage, binding.at, fact.args);
    if (x === undefined) return false;
    const label = typeof binding.at === "string" ? "" : fact.args[binding.at.argument];
    objects.push({ id: fact.text, draw: binding.draw, label, x, presence, carried });
    return true;
  };

  const present = new Set<string>();
  for (const fact of facts) {
    present.add(fact.text);
    // Deletes apply before adds, so a fact in both lists stays.
    const going = change !== null && dropped.has(fact.text) && !added.has(fact.text);
    const presence = going ? 1 - change.effect : 1;
    if (!draw(fact, presence, going && change.carrying)) unbound.push(fact);
  }
  if (change !== null && change.effect > 0) {
    for (const fact of change.step.adds) {
      if (!present.has(fact.text)) draw(fact, change.effect, false);
    }
  }
  const { from, to } = stage.binding.spots;
  const share = (to - from) / Math.max(stage.spots.size, 1);
  return { lumberjack, objects, unbound, acting, spotScale: Math.min(1, share / FULL_SPOT) };
}

function scriptFor(
  binding: SceneBinding,
  spots: ReadonlyMap<string, number>,
  step: StepView,
  from: number,
): Script {
  const bound = lookUp(binding.operators, step.operator);
  const at = bound && resolve({ binding, spots }, bound.at, step.args);
  if (bound === undefined || at === undefined) {
    const actionMs = ACTION_MS.generic;
    const still = { from, via: from, to: from, carries: false, viaMs: 0, toMs: 0 };
    return { ...still, action: "generic", bound: false, actionMs };
  }
  const fetchAt =
    bound.fetch === undefined ? undefined : resolve({ binding, spots }, bound.fetch, step.args);
  const via = fetchAt === undefined ? from : fetchAt - REACH;
  const to = at - REACH;
  return {
    action: bound.action,
    bound: true,
    from,
    via,
    to,
    carries: fetchAt !== undefined,
    viaMs: Math.abs(via - from) / WALK_UNITS_PER_MS,
    toMs: Math.abs(to - via) / WALK_UNITS_PER_MS,
    actionMs: ACTION_MS[bound.action],
  };
}

function resolve(
  stage: Pick<Stage, "binding" | "spots">,
  place: Place,
  args: readonly string[],
): number | undefined {
  return typeof place === "string"
    ? stage.binding.places[place]
    : stage.spots.get(args[place.argument]);
}

/**
 * Gives every name that needs its own spot an equal share of the ground, in name order. The names
 * come from the facts, so a tree the user adds gets a spot with no change to the binding.
 */
function layOutSpots(
  binding: SceneBinding,
  states: readonly (readonly FactView[])[],
): ReadonlyMap<string, number> {
  const names = new Set<string>();
  for (const fact of states.flat()) {
    const at = lookUp(binding.facts, `${fact.functor}/${fact.args.length}`)?.at;
    if (typeof at === "object") names.add(fact.args[at.argument]);
  }
  const { from, to } = binding.spots;
  const share = (to - from) / Math.max(names.size, 1);
  return new Map([...names].sort().map((name, index) => [name, from + share * (index + 0.5)]));
}

/** Reads a record by a name from the user's text, which may be `constructor` or the like. */
function lookUp<T>(record: Readonly<Record<string, T>>, key: string): T | undefined {
  return Object.hasOwn(record, key) ? record[key] : undefined;
}

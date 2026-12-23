/** What the lumberjack can be seen doing. `generic` is for an operator with no binding. */
export type Action = "pickUp" | "swing" | "saw" | "repair" | "light" | "eat" | "gather" | "generic";

/** The pictures a fact can have. */
export type Drawing =
  | "tree"
  | "log"
  | "firewood"
  | "planks"
  | "sticks"
  | "axe"
  | "bread"
  | "fire"
  | "repairs"
  | "heldAxe"
  | "fed";

/**
 * Where something is: a fixed place by name, or the spot belonging to one of the fact's or
 * operator's arguments. The place `"lumberjack"` moves with the lumberjack.
 */
export type Place = string | { readonly argument: number };

/** How a fact is drawn. */
export interface FactBinding {
  readonly draw: Drawing;
  readonly at: Place;
}

/** How an operator is acted out. */
export interface OperatorBinding {
  /** Where the action happens. */
  readonly at: Place;
  readonly action: Action;
  /** Somewhere to go first, to collect what the step uses up and carry it to `at`. */
  readonly fetch?: Place;
}

/** Connects one world's vocabulary to the picture. */
export interface SceneBinding {
  /** Keyed by functor and arity, e.g. `tree/1`. */
  readonly facts: Readonly<Record<string, FactBinding>>;
  /** Keyed by operator name. */
  readonly operators: Readonly<Record<string, OperatorBinding>>;
  /** The horizontal position of each fixed place. */
  readonly places: Readonly<Record<string, number>>;
  /** The stretch of ground shared out among argument spots, such as trees. */
  readonly spots: { readonly from: number; readonly to: number };
  /** The fixed place where the lumberjack starts. */
  readonly home: string;
}

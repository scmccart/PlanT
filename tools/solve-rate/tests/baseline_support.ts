/**
 * Shared test support for the `baseline` command: the text of `bounds.json` and
 * `configurations.json`, and small fixtures that hold them. Nothing is read from
 * `fixtures/solve-rate/`.
 *
 * @module
 */

import {
  ERRANDS_PLAIN,
  ERRANDS_PLAIN_REFERENCE,
  type Files,
  type Layout,
  readmeListing,
} from "./support.ts";

/** Bounds far above what any world here needs. */
export const WIDE_BOUNDS = '{ "maxIterations": 1000, "maxNodesCreated": 100000 }\n';

/** `bounds.json` with the two limits given. */
export function boundsText(maxIterations: number, maxNodesCreated: number): string {
  return `{ "maxIterations": ${maxIterations}, "maxNodesCreated": ${maxNodesCreated} }\n`;
}

/** `configurations.json` holding the entries given, each as its JSON text. */
export function configurationsText(...entries: readonly string[]): string {
  return `{ "configurations": [\n  ${entries.join(",\n  ")}\n] }\n`;
}

/** The entry of a configuration named `name` that sets `options`, given as JSON text. */
export function entry(name: string, options = "{}"): string {
  return `{ "name": ${JSON.stringify(name)}, "options": ${options} }`;
}

/** `configurations.json` with `default` alone. */
export const DEFAULT_ONLY: string = configurationsText(entry("default"));

/** The files of a type folder that holds ERRANDS and its reference. */
export const ERRANDS_FILES: Files = {
  "errands.plain.plant": ERRANDS_PLAIN,
  "errands.plain.reference.json": ERRANDS_PLAIN_REFERENCE,
};

/** What `baseline` needs: the type folders given, the bounds, and the configurations. */
export function measured(
  types: Readonly<Record<string, Files>> = { "errand-type": ERRANDS_FILES },
  configurations: string = DEFAULT_ONLY,
  bounds: string = WIDE_BOUNDS,
): Layout {
  return {
    top: {
      "README.md": readmeListing(Object.keys(types)),
      "bounds.json": bounds,
      "configurations.json": configurations,
    },
    types,
  };
}

/**
 * The baseline of ERRANDS under `default`, byte for byte. Worked out from the table above
 * {@link ERRANDS_PLAIN}: of the six goals that do not hold at the start, `shop`, `fed`, and
 * `shop, fed` are solvable and each is a chain of at most three steps; the other three are
 * impossible. `home` holds at the start.
 */
export const ERRANDS_BASELINE = `{ "world": "errands.plain", "solved": {
  "default": [
    ["shop"],
    ["fed"],
    ["shop", "fed"]
  ]
} }
`;

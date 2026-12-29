/**
 * The bounds and the configurations of the measurement as values: reading `bounds.json` and
 * `configurations.json` and judging them (openspec change `solve-rate-yardstick`, design decisions
 * 6 and 14). A file that breaks a rule is a list of {@link Violation} values, never an exception.
 *
 * @module
 */

import { unification } from "../../../typescript/src/mod.ts";
import type { Violation } from "./violation.ts";

/** The two limits every planning call of the measurement runs under. */
export interface Bounds {
  /** The iteration limit of each planning call. */
  readonly maxIterations: number;
  /** The created-node limit of each planning call. */
  readonly maxNodesCreated: number;
}

/**
 * The planner options a configuration may set, every one optional. These are the options of
 * `corpus/FORMAT.md` that this port has and that are not bounds or the clock.
 */
export interface ConfigurationOptions {
  /** The search the calls run. The library's default when it is not set. */
  readonly strategy?: StrategyName;
  /** Cap on operators per plan. */
  readonly maxPlanLength?: number;
  /** Whether selection expands every tied-best condition. Set only beside `backward`. */
  readonly branchOverTiedConditions?: boolean;
}

/** The strategies a configuration may name. */
export const STRATEGY_NAMES = ["forward", "forwardFast", "backward"] as const;
/** The name of a strategy, as `corpus/FORMAT.md` writes it. */
export type StrategyName = (typeof STRATEGY_NAMES)[number];

function isStrategyName(value: unknown): value is StrategyName {
  return STRATEGY_NAMES.some((name) => name === value);
}

/** One way of calling the planner: a name and the options it sets. */
export interface Configuration {
  /** The configuration's name: words of lowercase letters and digits joined by `-`. */
  readonly name: string;
  /** The options it sets, as recorded. */
  readonly options: ConfigurationOptions;
}

/** The file that holds the bounds. */
export const BOUNDS_FILE = "bounds.json";
/** The file that holds the configurations. */
export const CONFIGURATIONS_FILE = "configurations.json";
/** The name of the configuration that is always first and sets no option. */
export const DEFAULT_CONFIGURATION = "default";
/** The name of the configuration that the host strategies are compared with. */
export const BACKWARD_CONFIGURATION = "backward";

const NAME = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;

/**
 * The options no configuration may set: the two bounds are shared, and the ground-step limit, the
 * clock and the candidate ordering are never set (design decision 14).
 */
const FIXED_OPTIONS: ReadonlySet<string> = new Set([
  "maxIterations",
  "maxNodesCreated",
  "maxGroundSteps",
  "timeoutMs",
  "candidateOrdering",
]);

const decoder = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });

/** The value a file's JSON text holds, or the sentence saying why it holds none. */
function parseJson(
  bytes: Uint8Array | undefined,
  file: string,
): unification.Result<unknown, string> {
  if (bytes === undefined) return unification.err(`${file} is missing`);
  let text: string;
  try {
    text = decoder.decode(bytes);
  } catch {
    return unification.err(`${file} is not UTF-8 text`);
  }
  try {
    return unification.ok(JSON.parse(text));
  } catch {
    return unification.err(`${file} does not parse as JSON`);
  }
}

function isRecord(value: unknown): value is Readonly<Record<string, unknown>> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function isCount(value: unknown): value is number {
  return typeof value === "number" && Number.isSafeInteger(value) && value >= 0;
}

/**
 * Reads the bounds from the bytes of `bounds.json` (`undefined` when the file is missing). The file
 * holds `maxIterations` and `maxNodesCreated`, each a whole number of 0 or more, and no other
 * property.
 */
export function parseBounds(
  bytes: Uint8Array | undefined,
): unification.Result<Bounds, Violation[]> {
  const unreadable = (detail: string): unification.Result<Bounds, Violation[]> =>
    unification.err([{ rule: "boundsUnreadable", detail }]);
  const json = parseJson(bytes, BOUNDS_FILE);
  if (!json.ok) return unreadable(json.error);
  const value = json.value;
  if (!isRecord(value)) return unreadable(`${BOUNDS_FILE} is not an object`);
  for (const key of Object.keys(value)) {
    if (key !== "maxIterations" && key !== "maxNodesCreated") {
      return unreadable(
        `${BOUNDS_FILE} holds the property '${key}', which the format does not define`,
      );
    }
  }
  const { maxIterations, maxNodesCreated } = value;
  if (!isCount(maxIterations)) {
    return unreadable(`${BOUNDS_FILE}: 'maxIterations' is not a whole number of 0 or more`);
  }
  if (!isCount(maxNodesCreated)) {
    return unreadable(`${BOUNDS_FILE}: 'maxNodesCreated' is not a whole number of 0 or more`);
  }
  return unification.ok(Object.freeze({ maxIterations, maxNodesCreated }));
}

/** The options of one configuration, or every rule the entry breaks. */
function optionsOf(
  name: string,
  options: Readonly<Record<string, unknown>>,
): { readonly options: ConfigurationOptions; readonly violations: readonly Violation[] } {
  const violations: Violation[] = [];
  let strategy: StrategyName | undefined;
  let maxPlanLength: number | undefined;
  let branchOverTiedConditions: boolean | undefined;
  for (const [option, value] of Object.entries(options)) {
    if (name === DEFAULT_CONFIGURATION) {
      violations.push({ rule: "defaultSetsOption", option });
    } else if (FIXED_OPTIONS.has(option)) {
      violations.push({ rule: "configurationSetsFixedOption", configuration: name, option });
    } else if (option === "strategy") {
      if (isStrategyName(value)) strategy = value;
      else {
        violations.push({
          rule: "invalidConfigurationOption",
          configuration: name,
          option,
          detail: `it takes ${STRATEGY_NAMES.join(", ")}`,
        });
      }
    } else if (option === "maxPlanLength") {
      if (isCount(value)) maxPlanLength = value;
      else {
        violations.push({
          rule: "invalidConfigurationOption",
          configuration: name,
          option,
          detail: "it takes a whole number of 0 or more",
        });
      }
    } else if (option === "branchOverTiedConditions") {
      if (typeof value === "boolean") branchOverTiedConditions = value;
      else {
        violations.push({
          rule: "invalidConfigurationOption",
          configuration: name,
          option,
          detail: "it takes true or false",
        });
      }
    } else {
      violations.push({ rule: "unknownConfigurationOption", configuration: name, option });
    }
  }
  if (branchOverTiedConditions !== undefined && strategy !== "backward") {
    violations.push({
      rule: "invalidConfigurationOption",
      configuration: name,
      option: "branchOverTiedConditions",
      detail: "only the strategy 'backward' reads it",
    });
  }
  return {
    options: Object.freeze({
      ...(strategy === undefined ? {} : { strategy }),
      ...(maxPlanLength === undefined ? {} : { maxPlanLength }),
      ...(branchOverTiedConditions === undefined ? {} : { branchOverTiedConditions }),
    }),
    violations,
  };
}

/**
 * Reads the configurations from the bytes of `configurations.json` (`undefined` when the file is
 * missing), in the recorded order. Every rule the list breaks is returned: a configuration named
 * `default` that is missing, not first, or sets an option; two entries with one name; a name of
 * the wrong form; an option that is a bound, `maxGroundSteps`, `timeoutMs`, or a candidate
 * ordering; an option the port does not have; an option value of the wrong kind; and
 * `branchOverTiedConditions` without the strategy `backward`.
 */
export function parseConfigurations(
  bytes: Uint8Array | undefined,
): unification.Result<readonly Configuration[], Violation[]> {
  const unreadable = (detail: string): unification.Result<readonly Configuration[], Violation[]> =>
    unification.err([{ rule: "configurationsUnreadable", detail }]);
  const json = parseJson(bytes, CONFIGURATIONS_FILE);
  if (!json.ok) return unreadable(json.error);
  const value = json.value;
  if (!isRecord(value)) return unreadable(`${CONFIGURATIONS_FILE} is not an object`);
  for (const key of Object.keys(value)) {
    if (key !== "configurations") {
      return unreadable(
        `${CONFIGURATIONS_FILE} holds the property '${key}', which the format does not define`,
      );
    }
  }
  const entries = value.configurations;
  if (!Array.isArray(entries)) {
    return unreadable(`${CONFIGURATIONS_FILE}: 'configurations' is not a list`);
  }

  const violations: Violation[] = [];
  const configurations: Configuration[] = [];
  const seen = new Set<string>();
  for (const [index, entry] of entries.entries()) {
    const at = `${CONFIGURATIONS_FILE}: entry ${index + 1}`;
    if (!isRecord(entry)) return unreadable(`${at} is not an object`);
    for (const key of Object.keys(entry)) {
      if (key !== "name" && key !== "options") {
        return unreadable(`${at} holds the property '${key}', which the format does not define`);
      }
    }
    const { name, options } = entry;
    if (typeof name !== "string") return unreadable(`${at} has no 'name' that is a string`);
    if (!isRecord(options)) return unreadable(`${at} ('${name}') has no 'options' object`);

    if (!NAME.test(name))
      violations.push({ rule: "malformedConfigurationName", configuration: name });
    if (seen.has(name)) violations.push({ rule: "duplicateConfiguration", configuration: name });
    seen.add(name);
    if (name === DEFAULT_CONFIGURATION && index !== 0) {
      violations.push({ rule: "defaultNotFirst", position: index + 1 });
    }
    const judged = optionsOf(name, options);
    violations.push(...judged.violations);
    configurations.push({ name, options: judged.options });
  }
  if (!seen.has(DEFAULT_CONFIGURATION)) violations.push({ rule: "noDefaultConfiguration" });
  return violations.length > 0 ? unification.err(violations) : unification.ok(configurations);
}

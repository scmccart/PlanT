/**
 * The rules of the solve-rate fixture as values. A broken rule is never an exception: it is a
 * {@link Violation} that names the rule and the world, type, problem, or file that broke it
 * (openspec change `solve-rate-yardstick`, design decisions 2, 3, 5, 10, and 13).
 *
 * @module
 */

import type { AnswerKind } from "./answer.ts";

/** Where a world is in the fixture: its type folder, and the problem and model of its file name. */
export interface WorldId {
  /** The type folder the world's file is in. */
  readonly type: string;
  /** The problem, the first part of the file name. */
  readonly problem: string;
  /** The model, the second part of the file name. */
  readonly model: string;
}

/** A world's name, `<problem>.<model>`: what its reference file records as `world`. */
export function worldName(world: WorldId): string {
  return `${world.problem}.${world.model}`;
}

/** A world's path inside the fixture without an extension, `<type>/<problem>.<model>`. */
export function worldPath(world: WorldId): string {
  return `${world.type}/${worldName(world)}`;
}

/**
 * A rule one world breaks on its own text, whatever folder it is in. The fixture attaches the
 * world to it to make a {@link Violation}.
 */
export type WorldFault =
  /** The text is not PlanT language text; `errors` holds each load error with its position. */
  | { readonly rule: "worldDoesNotLoad"; readonly errors: readonly string[] }
  /** Pool rule 3: the world has no goal. */
  | { readonly rule: "noGoal" }
  /** Pool rule 3: the world's single goal has no name. */
  | { readonly rule: "unnamedGoal" }
  /** Pool rule 1: the named goal has `conditions` conditions, not one. */
  | {
      readonly rule: "poolGoalNotOneCondition";
      readonly goal: string;
      readonly conditions: number;
    }
  /** Pool rule 2: `variable` appears in both of `goals`. */
  | {
      readonly rule: "variableInTwoPoolGoals";
      readonly variable: string;
      readonly goals: readonly [string, string];
    }
  /** World rule 1: `parameter` of `operator` appears in none of its preconditions. */
  | {
      readonly rule: "parameterNotInPrecondition";
      readonly operator: string;
      readonly parameter: string;
    }
  /** World rule 2: the cost of `operator` is not a whole number that sums exactly. */
  | { readonly rule: "costNotWholeNumber"; readonly operator: string; readonly cost: string }
  /** World rule 3: the world has more than `limit` reachable states. */
  | { readonly rule: "tooManyReachableStates"; readonly limit: number };

/** A rule broken by the fixture's layout, by two models of one problem, or by a recorded file. */
export type FixtureFault =
  /** The README is missing, or its `## Types` section does not hold one readable table. */
  | { readonly rule: "typesTableUnreadable"; readonly detail: string }
  /** A type folder the README's table of types does not list. */
  | { readonly rule: "unlistedType"; readonly type: string }
  /** A type the README lists under which no world exists. */
  | { readonly rule: "typeWithoutProblem"; readonly type: string }
  /** A problem with no model named `plain`. */
  | {
      readonly rule: "noPlainModel";
      readonly type: string;
      readonly problem: string;
      readonly models: readonly string[];
    }
  /** One pool goal name carries two different conditions in two models of a problem. */
  | {
      readonly rule: "poolGoalConditionsDiffer";
      readonly type: string;
      readonly problem: string;
      readonly goal: string;
      readonly models: readonly [string, string];
      readonly conditions: readonly [string, string];
    }
  /** Two models of a problem give a shared goal two different kinds of answer. */
  | {
      readonly rule: "sharedGoalAnswersDiffer";
      readonly type: string;
      readonly problem: string;
      readonly goal: readonly string[];
      readonly models: readonly [string, string];
      readonly answers: readonly [AnswerKind, AnswerKind];
    }
  /** A `.plant` file whose name is not `<problem>.<model>.plant`, each part words of lowercase letters and digits. */
  | { readonly rule: "malformedWorldName"; readonly path: string }
  /** A file or folder that belongs to no world and is not one of the fixture's own files. */
  | { readonly rule: "strayFile"; readonly path: string }
  /** A recorded reference whose bytes differ from the regenerated ones. */
  | { readonly rule: "staleReference"; readonly world: WorldId }
  /** A world with no recorded reference. */
  | { readonly rule: "missingReference"; readonly world: WorldId }
  /** A recorded reference with no world beside it. */
  | { readonly rule: "orphanReference"; readonly path: string };

/** One broken rule, with what broke it. */
export type Violation = (WorldFault & { readonly world: WorldId }) | FixtureFault;

/** The name of every rule the tool enforces. */
export type Rule = Violation["rule"];

/** Attaches the world to a fault found in its text. */
export function inWorld(world: WorldId, fault: WorldFault): Violation {
  return { ...fault, world };
}

/**
 * Each rule as the fixture's format states it. A record over {@link Rule}, so the compiler rejects
 * a missing or an extra rule.
 */
export const RULE_TEXT: Readonly<Record<Rule, string>> = {
  worldDoesNotLoad: "a world is PlanT language text that loads",
  noGoal: "pool rule 3: a world has at least one goal, and every goal is named",
  unnamedGoal: "pool rule 3: a world has at least one goal, and every goal is named",
  poolGoalNotOneCondition: "pool rule 1: each pool goal has exactly one condition",
  variableInTwoPoolGoals: "pool rule 2: no variable name appears in more than one pool goal",
  parameterNotInPrecondition:
    "world rule 1: every parameter of every operator appears in one of that operator's preconditions",
  costNotWholeNumber: "world rule 2: every operator cost is a whole number",
  tooManyReachableStates:
    "world rule 3: a world has no more reachable states than the limit the format states",
  typesTableUnreadable: "the README's Types section is one table of type folder names",
  unlistedType: "every type folder is listed in the README's table of types",
  typeWithoutProblem: "every type the README lists holds at least one problem",
  noPlainModel: "every problem has a model named plain",
  poolGoalConditionsDiffer:
    "a pool goal name carries the identical condition in every model of a problem that has it",
  sharedGoalAnswersDiffer:
    "the models of a problem agree on whether a shared goal is solvable, impossible, or holds at the start",
  malformedWorldName:
    "a world file is named <problem>.<model>.plant, each part words of lowercase letters and digits joined by -",
  strayFile: "every file in the fixture belongs to a world or is one of the fixture's own files",
  staleReference: "a recorded reference equals the regenerated one, byte for byte",
  missingReference: "every world has a recorded reference",
  orphanReference: "every recorded reference has a world",
};

/** What the violation names first: the world, the problem, the type, or the file. */
function subject(violation: Violation): string {
  switch (violation.rule) {
    case "typesTableUnreadable":
      return "README.md";
    case "unlistedType":
    case "typeWithoutProblem":
      return violation.type;
    case "noPlainModel":
    case "poolGoalConditionsDiffer":
    case "sharedGoalAnswersDiffer":
      return `${violation.type}/${violation.problem}`;
    case "malformedWorldName":
    case "strayFile":
    case "orphanReference":
      return violation.path;
    default:
      return worldPath(violation.world);
  }
}

function goalList(goal: readonly string[]): string {
  return `[${goal.join(", ")}]`;
}

/** What happened, in the violation's own terms. */
function detail(violation: Violation): string {
  switch (violation.rule) {
    case "worldDoesNotLoad":
      return `the world does not load: ${violation.errors.join("; ")}`;
    case "noGoal":
      return "the world has no goal";
    case "unnamedGoal":
      return "the world's goal has no name";
    case "poolGoalNotOneCondition":
      return `pool goal '${violation.goal}' has ${violation.conditions} conditions`;
    case "variableInTwoPoolGoals":
      return `variable ${violation.variable} appears in pool goals '${violation.goals[0]}' and '${violation.goals[1]}'`;
    case "parameterNotInPrecondition":
      return `parameter ${violation.parameter} of operator ${violation.operator} appears in none of its preconditions`;
    case "costNotWholeNumber":
      return `operator ${violation.operator} has cost ${violation.cost}`;
    case "tooManyReachableStates":
      return `the world has more than ${violation.limit} reachable states`;
    case "typesTableUnreadable":
      return violation.detail;
    case "unlistedType":
      return "the type folder has no row in the README's table of types";
    case "typeWithoutProblem":
      return "the README lists the type and no world is under it";
    case "noPlainModel":
      return `the problem has ${violation.models.map((model) => `'${model}'`).join(", ")} and no 'plain' model`;
    case "poolGoalConditionsDiffer":
      return (
        `pool goal '${violation.goal}' is ${violation.conditions[0]} in model '${violation.models[0]}' ` +
        `and ${violation.conditions[1]} in model '${violation.models[1]}'`
      );
    case "sharedGoalAnswersDiffer":
      return (
        `shared goal ${goalList(violation.goal)} is ${violation.answers[0]} in model '${violation.models[0]}' ` +
        `and ${violation.answers[1]} in model '${violation.models[1]}'`
      );
    case "malformedWorldName":
      return "the world file's name is malformed";
    case "strayFile":
      return "the file belongs to no world";
    case "staleReference":
      return "the recorded reference differs from the regenerated one";
    case "missingReference":
      return "the world has no recorded reference";
    case "orphanReference":
      return "the recorded reference has no world";
  }
}

/** One line for a reader: what broke the rule, what happened, and the rule as the format states it. */
export function describe(violation: Violation): string {
  return `${subject(violation)}: ${detail(violation)} (${RULE_TEXT[violation.rule]})`;
}

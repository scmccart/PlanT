// Interchangeable objects (planner design "Forward Progression", "Interchangeable objects"):
// objects that differ in name only, so that a step on one of them stands for the same step on the
// others.

import { compareConstants } from "../../unification/fact.ts";
import { checkCandidate } from "../checkpoint.ts";
import { type Facts, type Guard, namedConstants, type Operator, type Pattern } from "./setup.ts";

// Stands for the member itself in a fact that names it. No constant has either number.
const BLANK = -1;
// Stands for any other candidate, in a signature.
const OTHER = -2;

type Stop = "cancelled" | "timeoutReached";

/** The groups of interchangeable objects. A member is numbered across all groups. */
export class Alike {
  // Each group's members are `[from, to)`, in the canonical order of constants.
  readonly #groups: ReadonlyArray<readonly [from: number, to: number]>;
  // The number of each member, by its constant.
  readonly #memberOf: ReadonlyMap<number, number>;
  // A number for each fact with a member blanked out everywhere it occurs.
  readonly #blanked = new Map<string, number>();
  // For each fact that was listed, the members it names. With each comes the number of the fact
  // with that member blanked out: two members' numbers are equal exactly when the blanked facts
  // are.
  readonly #mentions: Array<ReadonlyArray<readonly [member: number, blanked: number]>> = [];

  private constructor(
    groups: ReadonlyArray<readonly [number, number]>,
    memberOf: ReadonlyMap<number, number>,
  ) {
    this.#groups = groups;
    this.#memberOf = memberOf;
  }

  static none(): Alike {
    return new Alike([], new Map());
  }

  /**
   * Finds the groups. `priced` lists the constants that a cost function is given. `numeric` says
   * whether anything compares or computes numbers.
   */
  static detect(
    facts: Facts,
    operators: ReadonlyArray<Operator>,
    goal: ReadonlyArray<Pattern>,
    priced: Iterable<number>,
    numeric: boolean,
    guard: Guard,
  ): Alike | Stop {
    const candidate = new Array<boolean>(facts.constants.length).fill(false);
    for (let fact = 0; fact < facts.startCount; fact++) {
      for (const constant of facts.argsOf(fact)) {
        const { kind } = facts.constants[constant];
        candidate[constant] = !(numeric && (kind === "long" || kind === "double"));
      }
    }
    for (const constant of namedConstants(operators, goal)) candidate[constant] = false;
    // A cost function can tell two objects apart in a way that no fact shows.
    for (const constant of priced) candidate[constant] = false;

    const groups = group(facts, candidate, guard);
    if (typeof groups === "string") return groups;
    const memberOf = new Map<number, number>();
    const ranges: Array<readonly [number, number]> = [];
    for (const members of groups) {
      const first = memberOf.size;
      for (const constant of members) memberOf.set(constant, memberOf.size);
      ranges.push([first, memberOf.size]);
    }
    return new Alike(ranges, memberOf);
  }

  /** The member among a step's values when they hold exactly one distinct member, else -1. */
  memberOf(values: ReadonlyArray<number>): number {
    let only = -1;
    for (const constant of values) {
      const member = this.#memberOf.get(constant);
      if (member === undefined || member === only) continue;
      if (only >= 0) return -1;
      only = member;
    }
    return only;
  }

  /** Takes in the next fact of the search. Facts are listed in the order of their numbers there. */
  list(functor: number, args: ReadonlyArray<number>): void {
    const named: Array<readonly [number, number]> = [];
    for (const constant of args) {
      const member = this.#memberOf.get(constant);
      if (member === undefined || named.some(([known]) => known === member)) continue;
      const rest = args.map((other) => (other === constant ? BLANK : other));
      const key = `${functor}:${rest.join(",")}`;
      let id = this.#blanked.get(key);
      if (id === undefined) {
        id = this.#blanked.size;
        this.#blanked.set(key, id);
      }
      named.push([member, id]);
    }
    this.#mentions.push(named);
  }

  /**
   * Which members a step may name in this state: each group's first member in every situation.
   * A member's situation is the set of changeable facts of the state that name it, with the
   * member blanked out.
   */
  firstInSituation(state: ReadonlyArray<number>): boolean[] {
    const count = this.#memberOf.size;
    const situations: number[][] = Array.from({ length: count }, () => []);
    if (count > 0) {
      for (const fact of state) {
        for (const [member, blanked] of this.#mentions[fact]) situations[member].push(blanked);
      }
    }
    const first = new Array<boolean>(count).fill(false);
    for (const [from, to] of this.#groups) {
      const seen = new Set<string>();
      for (let member = from; member < to; member++) {
        const situation = situations[member].sort((a, b) => a - b).join(",");
        first[member] = !seen.has(situation);
        seen.add(situation);
      }
    }
    return first;
  }
}

// Groups of two or more candidates that are alike, each in the canonical order of constants. Being
// alike carries over from pair to pair, so a candidate is compared with one member of a group.
function group(facts: Facts, candidate: ReadonlyArray<boolean>, guard: Guard): number[][] | Stop {
  const namedIn: number[][] = candidate.map(() => []);
  for (let fact = 0; fact < facts.startCount; fact++) {
    for (const constant of facts.argsOf(fact)) {
      const list = namedIn[constant];
      if (candidate[constant] && list[list.length - 1] !== fact) list.push(fact);
    }
  }
  const candidates: number[] = [];
  for (let constant = 0; constant < candidate.length; constant++) {
    if (candidate[constant]) candidates.push(constant);
  }
  candidates.sort((a, b) => compareConstants(facts.constants[a], facts.constants[b]));

  const groups: number[][] = [];
  // Two alike candidates have equal signatures, so only the groups with a candidate's own
  // signature are worth comparing it with.
  const bySignature = new Map<string, number[]>();
  for (const constant of candidates) {
    const stop = checkCandidate(guard.options, guard.start);
    if (stop !== undefined) return stop;
    const signature = namedIn[constant]
      .map((fact) => {
        const args = facts
          .argsOf(fact)
          .map((other) => (other === constant ? BLANK : candidate[other] ? OTHER : other));
        return `${facts.functorOf(fact)}:${args.join(",")}`;
      })
      .sort()
      .join(";");
    let similar = bySignature.get(signature);
    if (similar === undefined) {
      similar = [];
      bySignature.set(signature, similar);
    }
    const known = similar.find((i) => areAlike(facts, namedIn, groups[i][0], constant));
    if (known === undefined) {
      similar.push(groups.length);
      groups.push([constant]);
    } else {
      groups[known].push(constant);
    }
  }
  return groups.filter((members) => members.length > 1);
}

// Whether swapping the two in every start fact gives the same set of facts. A swap undoes itself,
// so it is enough that every fact it changes becomes a start fact.
function areAlike(
  facts: Facts,
  namedIn: ReadonlyArray<ReadonlyArray<number>>,
  a: number,
  b: number,
): boolean {
  return [a, b].every((constant) =>
    namedIn[constant].every((fact) =>
      facts.isStartFact(
        facts.functorOf(fact),
        facts.argsOf(fact).map((c) => (c === a ? b : c === b ? a : c)),
      ),
    ),
  );
}

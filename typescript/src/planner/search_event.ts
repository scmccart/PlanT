import type { Fact, GroundFact } from "../unification/fact.ts";
import type { Term } from "../unification/term.ts";
import type { Limit } from "./limit.ts";
import type { UngroundedStep } from "./planner.ts";

/** How a search node was reached from its parent. */
export type SearchMove =
  | {
      /** The condition was satisfied by a fact of the initial state. */
      readonly kind: "resolved";
      /** The condition worked on, under the parent's bindings. */
      readonly condition: Fact;
      /** The initial fact that satisfied it. */
      readonly fact: GroundFact;
    }
  | {
      /** An operator that adds the condition was applied backward. */
      readonly kind: "regressed";
      /** The condition worked on, under the parent's bindings. */
      readonly condition: Fact;
      /** The operator's name. */
      readonly operatorName: string;
      /** The operator's arguments, in parameter order, under the new node's bindings. */
      readonly operatorArguments: ReadonlyArray<Term>;
      /** The other conditions the same instance supplies, under the new node's bindings. */
      readonly supplied: ReadonlyArray<Fact>;
    };

/** What was rejected: a stored fact, or one or more ways of applying an operator. */
export type SearchCandidate =
  | {
      /** A fact of the initial state. */
      readonly kind: "fact";
      /** The fact. */
      readonly fact: GroundFact;
    }
  | {
      /** An operator, applied in one particular way, or in several ways ruled out together. */
      readonly kind: "operator";
      /** The operator's name. */
      readonly operatorName: string;
    };

/**
 * Why a candidate was discarded before it became a node. Later versions may add kinds; ignore
 * those you do not know.
 */
export type RejectionReason =
  | {
      /** Applying the operator would delete a fact the plan still needs. */
      readonly kind: "deletesNeeded";
      /** The fact that is both deleted and needed. */
      readonly fact: Fact;
    }
  | {
      /** A delete that was harmless when it was accepted would now remove a needed fact. */
      readonly kind: "violatesConstraint";
      /** The fact that is both deleted and needed. */
      readonly fact: Fact;
    }
  | {
      /** The conditions left to satisfy could hold together in no state, by a stated limit. */
      readonly kind: "breaksLimit";
      /** The first limit they break, in registration order. */
      readonly limit: Limit;
      /** The conditions that break it, under the rejected candidate's bindings. */
      readonly conditions: ReadonlyArray<Fact>;
    }
  | {
      /** The plan would exceed `maxPlanLength`. */
      readonly kind: "planLengthLimit";
    };

/**
 * One thing the search did, discriminated on `kind`. `node` is an identifier unique within the
 * call; the first root is 0. Later versions may add kinds; ignore those you do not know.
 */
export type SearchEvent =
  | {
      /**
       * The search starts again from the goal, in a pass that may revisit more selections. The
       * pass's root follows. The first pass is not announced.
       */
      readonly kind: "passStarted";
      /** The most alternatives a path may take in this pass; absent for no limit. */
      readonly maxRevisits: number | undefined;
      /** The most nodes this pass may expand; absent for no limit. */
      readonly iterations: number | undefined;
    }
  | {
      /** A node joined the open list. */
      readonly kind: "nodeCreated";
      /** The new node. */
      readonly node: number;
      /** The node it was reached from; absent only on a pass's root. */
      readonly parent: number | undefined;
      /** How it was reached; absent only on a pass's root. */
      readonly move: SearchMove | undefined;
      /** The conditions still open, under the node's bindings and in its own order. */
      readonly open: ReadonlyArray<Fact>;
      /** The cost of the partial plan. */
      readonly g: number;
      /** The heuristic's estimate; the node's priority is `g + h`. */
      readonly h: number;
      /** The number of steps in the partial plan. */
      readonly planLength: number;
    }
  | {
      /** A node was taken from the open list. */
      readonly kind: "nodeExpanded";
      /** The expanded node. */
      readonly node: number;
    }
  | {
      /**
       * A condition was chosen to work on. The nodes created and candidates rejected for it
       * follow; if none do, nothing could supply it.
       */
      readonly kind: "conditionSelected";
      /** The node being expanded. */
      readonly node: number;
      /** The chosen condition, under the node's bindings. */
      readonly condition: Fact;
      /**
       * Whether this is an alternative to the preferred condition. Only operators can supply an
       * alternative.
       */
      readonly alternative: boolean;
    }
  | {
      /** A fact or operator matched the condition but was discarded. */
      readonly kind: "candidateRejected";
      /** The node being expanded. */
      readonly node: number;
      /** The condition being worked on, under the node's bindings. */
      readonly condition: Fact;
      /** What was discarded. */
      readonly candidate: SearchCandidate;
      /** Why. */
      readonly reason: RejectionReason;
    }
  | {
      /** The node has no open conditions, and its plan is about to be returned. */
      readonly kind: "solutionAccepted";
      /** The solution node. */
      readonly node: number;
    }
  | {
      /** The node has no open conditions, but a step of its plan is not ground. */
      readonly kind: "solutionSkipped";
      /** The skipped node. */
      readonly node: number;
      /** The operator and symbol that could not be grounded. */
      readonly ungrounded: UngroundedStep;
    };

/**
 * Watches a planning call. The planner calls it synchronously with each {@link SearchEvent}, in
 * order, before `plan` returns. It cannot change the search: events are frozen and the return
 * value is ignored. To stop a search from inside an observer, abort the call's `signal`.
 *
 * Its time counts toward `timeoutMs`, and an error it throws propagates out of `plan`. A goal that
 * already holds, or that breaks a limit, is not searched for, so it produces no events. Neither does
 * a call whose start facts break one.
 */
export type SearchObserver = (event: SearchEvent) => void;

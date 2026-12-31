import { type planner, unification } from "planter";
import { factView } from "./load.ts";
import type {
  ChosenCondition,
  FactView,
  MoveView,
  RejectionView,
  SearchNode,
  SearchPass,
  SearchTrace,
} from "./views.ts";

/** The most nodes a trace holds. The search itself is not limited by it. */
export const MAX_TRACE_NODES = 2_000;

type EventOf<K extends planner.SearchEvent["kind"]> = Extract<
  planner.SearchEvent,
  { readonly kind: K }
>;

/** What the planner reported about one node, in its own values. */
interface Recorded {
  readonly created: EventOf<"nodeCreated">;
  readonly alternative: boolean;
  expanded: number | null;
  solution: SearchNode["solution"];
  readonly chosen: {
    readonly condition: unification.Fact;
    readonly alternative: boolean;
    created: number;
    readonly rejected: EventOf<"candidateRejected">[];
  }[];
}

/** Records one planning call. */
export interface Recorder {
  /** Pass this to the planner as its observer. */
  readonly observe: planner.SearchObserver;
  /** What was recorded, as plain data. Call it after `plan` returns. */
  trace(maxNodes?: number): SearchTrace;
}

/**
 * Builds a recorder for one `plan` call. It repeats what the planner reports and works nothing out
 * about planning for itself. Events of an unknown kind are ignored, as the port asks.
 */
export function createRecorder(): Recorder {
  const nodes = new Map<number, Recorded>();
  // Each pass's limit and its nodes. The planner does not announce the first, which allows none.
  const passes: { readonly maxRevisits: number | null; readonly ids: number[] }[] = [
    { maxRevisits: 0, ids: [] },
  ];
  let expanded = 0;
  let returned: number | null = null;

  function nodeOf(id: number): Recorded {
    const node = nodes.get(id);
    if (node === undefined) throw new Error(`Planner bug: an event names unknown node ${id}`);
    return node;
  }

  /** The condition being worked on. Events for a condition follow its selection. */
  function currentCondition(id: number): Recorded["chosen"][number] | undefined {
    return nodeOf(id).chosen.at(-1);
  }

  function observe(event: planner.SearchEvent): void {
    switch (event.kind) {
      case "passStarted":
        passes.push({ maxRevisits: event.maxRevisits ?? null, ids: [] });
        break;
      case "nodeCreated": {
        const condition = event.parent === undefined ? undefined : currentCondition(event.parent);
        if (condition !== undefined) condition.created += 1;
        nodes.set(event.node, {
          created: event,
          alternative: condition?.alternative ?? false,
          expanded: null,
          solution: null,
          chosen: [],
        });
        passes[passes.length - 1].ids.push(event.node);
        break;
      }
      case "nodeExpanded":
        expanded += 1;
        nodeOf(event.node).expanded = expanded;
        break;
      case "conditionSelected":
        nodeOf(event.node).chosen.push({
          condition: event.condition,
          alternative: event.alternative,
          created: 0,
          rejected: [],
        });
        break;
      case "candidateRejected":
        currentCondition(event.node)?.rejected.push(event);
        break;
      case "solutionAccepted":
        returned = event.node;
        nodeOf(event.node).solution = { kind: "returned" };
        break;
      case "solutionSkipped":
        nodeOf(event.node).solution = {
          kind: "skipped",
          operator: event.ungrounded.schemaName,
          symbol: event.ungrounded.offendingSymbol,
        };
        break;
    }
  }

  function trace(maxNodes: number = MAX_TRACE_NODES): SearchTrace {
    const solutionPath: number[] = [];
    for (let id = returned; id !== null; id = nodeOf(id).created.parent ?? null) {
      solutionPath.unshift(id);
    }
    // Every pass keeps its root, and the rest of the room is shared out so that a large early pass
    // does not push out a later one. What a small pass leaves over goes to the larger ones.
    const started = passes.filter((pass) => pass.ids.length > 0);
    const kept = new Set([...solutionPath, ...started.map((pass) => pass.ids[0])]);
    let room = Math.max(0, maxNodes - kept.size);
    const smallestFirst = [...started].sort((a, b) => a.ids.length - b.ids.length);
    for (const [index, { ids }] of smallestFirst.entries()) {
      // A parent is created before its children, so taking the earliest never leaves one out.
      const rest = ids.filter((id) => !kept.has(id));
      const taken = rest.slice(0, Math.floor(room / (smallestFirst.length - index)));
      for (const id of taken) kept.add(id);
      room -= taken.length;
    }
    const describe = createDescriber();
    return {
      passes: started.map(
        ({ maxRevisits, ids }): SearchPass => ({
          maxRevisits,
          nodes: ids.filter((id) => kept.has(id)).map((id) => nodeView(nodeOf(id), describe)),
        }),
      ),
      created: nodes.size,
      expanded,
      solutionPath,
      // Each operator applied backward goes in front of the steps already found.
      stepNodes: solutionPath
        .filter((id) => nodeOf(id).created.move?.kind === "regressed")
        .reverse(),
    };
  }

  return { observe, trace };
}

type Describe = (fact: unification.Fact | unification.GroundFact) => FactView;

/**
 * Describes facts under one set of variable names. The planner numbers renamed variables from a
 * counter that never restarts, so its `?t#338` would differ on every run. Here the first variable
 * called `t` stays `?t` and later ones become `?t2`, `?t3`, throughout the trace.
 */
function createDescriber(): Describe {
  const names = new Map<string, unification.Variable>();
  const taken = new Set<string>();
  const described = new Map<string, FactView>();

  function rename(variable: unification.Variable): unification.Variable {
    const known = names.get(variable.toString());
    if (known !== undefined) return known;
    let name = variable.name;
    for (let count = 2; taken.has(name); count += 1) name = `${variable.name}${count}`;
    taken.add(name);
    const renamed = must(unification.Variable.create(name));
    names.set(variable.toString(), renamed);
    return renamed;
  }

  return (fact: unification.Fact | unification.GroundFact): FactView => {
    const args = fact.args.map((arg) => (arg instanceof unification.Variable ? rename(arg) : arg));
    // `size(42)` and `size("42")` print alike, so the kind of each constant is part of the key.
    const key = JSON.stringify([
      fact.functor,
      ...args.map((arg) => [arg instanceof unification.Variable ? "?" : arg.kind, String(arg)]),
    ]);
    const known = described.get(key);
    if (known !== undefined) return known;
    const view = factView(must(unification.Fact.create(fact.functor, args)));
    described.set(key, view);
    return view;
  };
}

function nodeView(
  { created, alternative, expanded, solution, chosen }: Recorded,
  describe: Describe,
): SearchNode {
  return {
    id: created.node,
    parent: created.parent ?? null,
    move: created.move === undefined ? null : moveView(created.move, describe),
    alternative,
    open: created.open.map(describe),
    cost: created.g,
    estimate: created.h,
    planLength: created.planLength,
    expanded,
    solution,
    chosen: chosen.map(
      (each): ChosenCondition => ({
        condition: describe(each.condition),
        alternative: each.alternative,
        created: each.created,
        rejections: groupRejections(each.rejected, describe),
      }),
    ),
  };
}

function moveView(move: planner.SearchMove, describe: Describe): MoveView {
  const condition = describe(move.condition);
  if (move.kind === "resolved") return { kind: "resolved", condition, fact: describe(move.fact) };
  // Written as a fact so that its arguments are spelled as they are everywhere else.
  const args = describe(must(unification.Fact.create("x", move.operatorArguments))).text.slice(1);
  return {
    kind: "regressed",
    condition,
    operator: `${move.operatorName}${args}`,
    supplied: move.supplied.map(describe),
  };
}

/** Joins rejections that would read the same, keeping the order they were first reported in. */
function groupRejections(
  rejected: readonly EventOf<"candidateRejected">[],
  describe: Describe,
): readonly RejectionView[] {
  const groups = new Map<string, RejectionView>();
  for (const { candidate, reason } of rejected) {
    const view: RejectionView = {
      candidate:
        candidate.kind === "fact"
          ? { kind: "fact", fact: describe(candidate.fact) }
          : { kind: "operator", name: candidate.operatorName },
      reason: reason.kind,
      fact: "fact" in reason ? describe(reason.fact) : null,
      limit: "limit" in reason ? String(reason.limit) : null,
      count: 1,
    };
    const key = JSON.stringify(view);
    const known = groups.get(key);
    groups.set(key, known === undefined ? view : { ...known, count: known.count + 1 });
  }
  return [...groups.values()];
}

function must<T, E>(result: unification.Result<T, E>): T {
  if (!result.ok) throw new Error(`Planner bug: ${String(result.error)}`);
  return result.value;
}

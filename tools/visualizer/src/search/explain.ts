import type { ChosenCondition, RejectionView, SearchNode, SearchPass } from "../planner/views.ts";

/** Whether the planner worked on a node and got nothing from it. */
export function isDeadEnd(node: SearchNode): boolean {
  return (
    node.expanded !== null &&
    node.solution === null &&
    node.chosen.every((each) => each.created === 0)
  );
}

/** A pass in a few words: how far it may depart from the conditions the planner prefers. */
export function passName(pass: SearchPass): string {
  switch (pass.maxRevisits) {
    case null:
      return "Any number of alternatives";
    case 0:
      return "No alternatives";
    case 1:
      return "1 alternative";
    default:
      return `Up to ${pass.maxRevisits} alternatives`;
  }
}

/** How a node was reached, in a few words: the operator or fact, or that it is the goal. */
export function moveName(node: SearchNode): string {
  if (node.move === null) return "Goal";
  return node.move.kind === "regressed" ? node.move.operator : node.move.fact.text;
}

/** How a node was reached, as a sentence. */
export function describeMove(node: SearchNode): string {
  const { move } = node;
  if (move === null) return "The search starts here, with the whole goal still to supply.";
  if (move.kind === "resolved") {
    return `The fact ${move.fact.text} is true at the start, so it supplies ${move.condition.text}.`;
  }
  const others = move.supplied.map((fact) => fact.text).join(", ");
  const also = others === "" ? "" : ` The same step also supplies ${others}.`;
  const instead = node.alternative
    ? " The planner prefers another condition here, and tried this one as an alternative."
    : "";
  return `${move.operator} supplies ${move.condition.text}, so it goes in front of the steps found so far.${also}${instead}`;
}

/** What became of a node, as a sentence. */
export function describeFate(node: SearchNode): string {
  if (node.solution?.kind === "returned") {
    return "Nothing is left to supply. This is the plan the planner returned.";
  }
  if (node.solution?.kind === "skipped") {
    const { symbol, operator } = node.solution;
    return `Nothing is left to supply, but ${symbol} in ${operator} has no value, so the planner passed over this plan.`;
  }
  if (node.expanded === null) return "The search ended before it got to this node.";
  if (isDeadEnd(node)) return "Dead end. Nothing came of this node.";
  const created = node.chosen.reduce((sum, each) => sum + each.created, 0);
  return created === 1 ? "It led to 1 node." : `It led to ${created.toLocaleString("en")} nodes.`;
}

/** Why a condition led nowhere at all, or `null` if the planner found candidates for it. */
export function describeNoSupplier(chosen: ChosenCondition): string | null {
  return chosen.created === 0 && chosen.rejections.length === 0
    ? `No fact or operator supplies ${chosen.condition.text}.`
    : null;
}

/** One rejected candidate and the planner's reason, as a sentence. */
export function describeRejection(rejection: RejectionView): string {
  const { candidate, reason, count } = rejection;
  const isFact = candidate.kind === "fact";
  const name = candidate.kind === "fact" ? `The fact ${candidate.fact.text}` : candidate.name;
  const fact = rejection.fact?.text ?? "a fact";
  const times = count === 1 ? "" : ` Reported ${count.toLocaleString("en")} times.`;
  switch (reason) {
    case "deletesNeeded":
      return `${name} would remove ${fact}, which is still needed.${times}`;
    case "violatesConstraint":
      return isFact
        ? `${name} would settle a value so that a step already in the plan removes ${fact}, which is still needed.${times}`
        : `With ${name}, a step in the plan would remove ${fact}, which is still needed.${times}`;
    case "breaksLimit":
      return `${name} would leave conditions that no state can satisfy together, by “${rejection.limit}”.${times}`;
    case "planLengthLimit":
      return `${name} would make the plan longer than the limit allows.${times}`;
    default:
      return `${name} was rejected. The planner's reason: ${reason}.${times}`;
  }
}

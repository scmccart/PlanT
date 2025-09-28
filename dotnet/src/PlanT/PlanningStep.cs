namespace PlanT;

internal record PlanningStep(State State, IEnumerable<Operator> AppliedOperators);

using System.Collections.Immutable;

namespace PlanT;

internal sealed record PlanningStep(int Index, State State, ImmutableArray<Operator> AppliedOperators);
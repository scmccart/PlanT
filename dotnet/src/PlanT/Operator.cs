using System.Collections;

namespace PlanT;

public record Operator(
    string Name, 
    IReadOnlyList<IStructuralEquatable> Preconditions, 
    IReadOnlyList<IStructuralEquatable> AddEffects,
    IReadOnlyList<IStructuralEquatable> RemoveEffects);

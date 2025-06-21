using System.Collections;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace PlanT;

internal class State
{
    private readonly ImmutableSortedDictionary<Type, ImmutableSortedSet<IStructuralEquatable>> _facts;

    public State()
    {
        _facts = ImmutableSortedDictionary<Type, ImmutableSortedSet<IStructuralEquatable>>.Empty;
    }

    public State(IEnumerable<IStructuralEquatable> facts)
    {
        _facts = facts
            .GroupBy(fact => fact.GetType())
            .ToImmutableSortedDictionary(
                g => g.Key, 
                g => g.ToImmutableSortedSet(), 
                TypeFullNameComparer.Instance);
    }

    private State(ImmutableSortedDictionary<Type, ImmutableSortedSet<IStructuralEquatable>> facts)
    {
        _facts = facts;
    }

    public State Apply(IEnumerable<Operator> operators)
    {
        var builder = _facts.ToBuilder();

        var factsToRemove = operators
            .SelectMany(op => op.RemoveEffects)
            .Distinct()
            .GroupBy(fact => fact.GetType());

        foreach(var removeGroup in factsToRemove)
        {
            if(builder.TryGetValue(removeGroup.Key, out var existingFacts))
            {
                builder[removeGroup.Key] = existingFacts.Except(removeGroup).ToImmutableSortedSet();
            }
        }

        var factsToAdd = operators
            .SelectMany(op => op.AddEffects)
            .Distinct()
            .GroupBy(fact => fact.GetType());

        foreach(var addGroup in factsToAdd)
        {
            if (builder.TryGetValue(addGroup.Key, out var existingFacts))
            {
                builder[addGroup.Key] = existingFacts.Union(addGroup).ToImmutableSortedSet();
            }
            else
            {
                builder[addGroup.Key] = addGroup.ToImmutableSortedSet();
            }
        }

        return new State(builder.ToImmutable());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Satisfies(Operator op) => Satisfies(op.Preconditions);

    public bool Satisfies(IEnumerable<IStructuralEquatable> facts) =>
        facts
            .GroupBy(fact => fact.GetType())
            .All(group => _facts.TryGetValue(group.Key, out var existingFacts) && existingFacts.IsSupersetOf(group));
}

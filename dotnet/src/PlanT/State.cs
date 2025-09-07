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

    /// <summary>
    /// Applies a collection of ground operators to this state, producing a new state.
    /// </summary>
    /// <param name="operators">The operators to apply (must be ground)</param>
    /// <returns>A new state with the operators applied</returns>
    public State Apply(IEnumerable<Operator> operators)
    {
        var builder = _facts.ToBuilder();

        var factsToRemove = operators
            .Where(op => op.IsGround) // Only process ground operators
            .SelectMany(op => op.ConcreteRemoveEffects)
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
            .Where(op => op.IsGround) // Only process ground operators
            .SelectMany(op => op.ConcreteAddEffects)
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

    /// <summary>
    /// Checks if this state satisfies a ground operator's preconditions.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Satisfies(Operator op) => op.IsGround && Satisfies(op.ConcretePreconditions);

    /// <summary>
    /// Checks if this state contains all the specified facts.
    /// </summary>
    public bool Satisfies(IEnumerable<IStructuralEquatable> facts) =>
        facts
            .GroupBy(fact => fact.GetType())
            .All(group => _facts.TryGetValue(group.Key, out var existingFacts) && existingFacts.IsSupersetOf(group));

    /// <summary>
    /// Finds all possible variable bindings that satisfy the given patterns.
    /// This implements unification by finding all combinations of facts that can match the patterns.
    /// </summary>
    /// <param name="patterns">The patterns to match against the world state</param>
    /// <returns>An enumerable of all valid variable bindings</returns>
    public IEnumerable<VariableBinding> FindBindings(IReadOnlyList<IPattern> patterns)
    {
        if (patterns.Count == 0)
        {
            yield return new VariableBinding();
            yield break;
        }

        // Start with the first pattern and recursively match the rest
        foreach (var binding in FindBindingsRecursive(patterns, 0, new VariableBinding()))
        {
            yield return binding;
        }
    }

    /// <summary>
    /// Recursively finds variable bindings for patterns.
    /// </summary>
    private IEnumerable<VariableBinding> FindBindingsRecursive(
        IReadOnlyList<IPattern> patterns, 
        int patternIndex, 
        VariableBinding currentBinding)
    {
        if (patternIndex >= patterns.Count)
        {
            yield return currentBinding;
            yield break;
        }

        var pattern = patterns[patternIndex];
        
        // Try to match this pattern against all compatible facts in the world state
        foreach (var fact in GetFactsForPattern(pattern))
        {
            if (pattern.Matches(fact, out var matchBinding))
            {
                var mergedBinding = currentBinding.Merge(matchBinding);
                if (mergedBinding != null)
                {
                    // Recursively find bindings for the remaining patterns
                    foreach (var finalBinding in FindBindingsRecursive(patterns, patternIndex + 1, mergedBinding))
                    {
                        yield return finalBinding;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Gets all facts that could potentially match a pattern.
    /// This optimizes unification by only considering facts of compatible types.
    /// </summary>
    private IEnumerable<IStructuralEquatable> GetFactsForPattern(IPattern pattern)
    {
        // For now, we'll check all facts since we don't have type information in patterns
        // This could be optimized in the future by adding type hints to patterns
        return _facts.Values.SelectMany(factSet => factSet);
    }

    /// <summary>
    /// Gets all facts in the state (for debugging and testing).
    /// </summary>
    internal IEnumerable<IStructuralEquatable> AllFacts => _facts.Values.SelectMany(s => s);
}

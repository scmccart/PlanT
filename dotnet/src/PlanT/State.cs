using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;

namespace PlanT;

internal partial class State
{
    private readonly ImmutableSortedDictionary<Type, ImmutableHashSet<IStructuralEquatable>> _facts;

    public State()
    {
        _facts = ImmutableSortedDictionary<Type, ImmutableHashSet<IStructuralEquatable>>
            .Empty
            .WithComparers(TypeFullNameComparer.Instance);
    }

    public State(IEnumerable<IStructuralEquatable> facts)
    {
        _facts = facts
            .GroupBy(fact => fact.GetType())
            .ToImmutableSortedDictionary(
                g => g.Key,
                g => g.ToImmutableHashSet(FactEqualityComparer.Instance),
                TypeFullNameComparer.Instance);
    }

    private State(ImmutableSortedDictionary<Type, ImmutableHashSet<IStructuralEquatable>> facts)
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
            .Distinct(FactEqualityComparer.Instance)
            .GroupBy(fact => fact.GetType());

        foreach (var removeGroup in factsToRemove)
        {
            if (builder.TryGetValue(removeGroup.Key, out var existingFacts))
            {
                builder[removeGroup.Key] = existingFacts.Except(removeGroup);
            }
        }

        var factsToAdd = operators
            .Where(op => op.IsGround) // Only process ground operators
            .SelectMany(op => op.ConcreteAddEffects)
            .Distinct(FactEqualityComparer.Instance)
            .GroupBy(fact => fact.GetType());

        foreach (var addGroup in factsToAdd)
        {
            if (builder.TryGetValue(addGroup.Key, out var existingFacts))
            {
                builder[addGroup.Key] = existingFacts.Union(addGroup);
            }
            else
            {
                builder[addGroup.Key] = addGroup.ToImmutableHashSet(FactEqualityComparer.Instance);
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
        if (_facts.TryGetValue(pattern.FactType, out var factSet))
        {
            return factSet;
        }

        return Enumerable.Empty<IStructuralEquatable>();
    }

    /// <summary>
    /// Gets all facts in the state (for debugging and testing).
    /// </summary>
    internal IEnumerable<IStructuralEquatable> AllFacts => _facts.Values.SelectMany(s => s);

    internal static IEqualityComparer<State> EqualityComparer { get; } = new StateEqualityComparer();

    private sealed class StateEqualityComparer : IEqualityComparer<State>
    {
        public bool Equals(State? x, State? y)
        {
            if (ReferenceEquals(x, y))
            {
                return true;
            }

            if (x is null || y is null)
            {
                return false;
            }

            if (x._facts.Count != y._facts.Count)
            {
                return false;
            }

            foreach (var (type, facts) in x._facts)
            {
                if (!y._facts.TryGetValue(type, out var otherFacts))
                {
                    return false;
                }

                if (!facts.SetEquals(otherFacts))
                {
                    return false;
                }
            }

            return true;
        }

        public int GetHashCode(State obj)
        {
            var hash = new HashCode();

            foreach (var (type, facts) in obj._facts)
            {
                hash.Add(type);

                foreach (var fact in facts)
                {
                    hash.Add(StructuralComparisons.StructuralEqualityComparer.GetHashCode(fact));
                }
            }

            return hash.ToHashCode();
        }
    }
}
using System.Collections;
using System.Collections.Immutable;

namespace PlanT.Operators;

/// <summary>
/// Every <see cref="SchemaValidationError"/> produced by one <see cref="SchemaSet.Create"/> call —
/// the failure side of that method's <see cref="Result{TValue, TError}"/>. Always non-empty: a call
/// that finds no violations returns a successful <see cref="SchemaSet"/> instead of this type.
/// </summary>
public sealed class SchemaValidationErrors : IReadOnlyList<SchemaValidationError>
{
    private readonly ImmutableArray<SchemaValidationError> _errors;

    internal SchemaValidationErrors(ImmutableArray<SchemaValidationError> errors)
    {
        _errors = errors;
    }

    /// <summary>The number of validation errors.</summary>
    public int Count => _errors.Length;

    /// <summary>The error at the given position, in the order <see cref="SchemaSet.Create"/> found them.</summary>
    public SchemaValidationError this[int index] => _errors[index];

    /// <inheritdoc/>
    public IEnumerator<SchemaValidationError> GetEnumerator() =>
        ((IEnumerable<SchemaValidationError>)_errors).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
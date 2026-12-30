namespace Planter.Operators;

/// <summary>
/// The registration-time semantic rules <c>SchemaSet.Create</c> checks across a whole
/// collection of schemas — cross-schema invariants no single <see cref="OperatorSchema"/> can
/// enforce on itself. Two further criteria from the epic — nested (non-flat) terms and negative
/// static costs — are unrepresentable by construction (the term model and <see cref="Cost"/>
/// respectively) and so have no corresponding case here.
///
/// Exhaustive by design: this is a closed, ADR-governed contract (see ADR-0004 and ADR-0005), and
/// the corpus matches kinds by name. Adding a new violation kind is a design change, not an
/// incremental extension.
/// </summary>
public enum SchemaValidationErrorKind
{
    /// <summary>A variable in the add list or delete list appears in no parameter and no precondition.</summary>
    UnboundEffectVariable,

    /// <summary>Two schemas share both <see cref="OperatorSchema.Name"/> and arity (parameter count).</summary>
    DuplicateSchemaSignature,

    /// <summary>A declared parameter appears in no precondition and no effect.</summary>
    UnusedParameter,

    /// <summary>
    /// A declared parameter appears in no precondition and no add-list fact, so regression can
    /// never bind it a value (ADR-0005).
    /// </summary>
    UnbindableParameter,

    /// <summary>
    /// A variable of a comparison or a sum appears in no precondition, so it has no value to work
    /// with. Being a parameter is not enough.
    /// </summary>
    UnboundNumericVariable,

    /// <summary>A limit's count is not from 1 to <see cref="Limit.MaxCount"/>.</summary>
    LimitCountOutOfRange,

    /// <summary>A limit has no pattern, so it speaks of no fact.</summary>
    LimitWithoutPattern,

    /// <summary>A key variable is missing from one of a limit's patterns, so the facts of that pattern have no key.</summary>
    LimitKeyNotInPattern,

    /// <summary>
    /// A variable outside a limit's key is in two of its patterns. The limit counts all values of it
    /// together, which is seldom what its author meant.
    /// </summary>
    LimitVariableShared,
}

/// <summary>
/// One registration-time finding from <see cref="SchemaSet.Create(IEnumerable{OperatorSchema})"/> or
/// its overload with limits: the offending schema or limit, which rule it broke, the offending
/// symbol (a variable's or a signature's display form), and a human-readable message that always
/// ends with a concrete suggested fix.
/// </summary>
/// <param name="SchemaName">The name of the schema that broke the rule, or the display form of the limit that did.</param>
/// <param name="Kind">Which rule was broken.</param>
/// <param name="OffendingSymbol">
/// The offending variable's or signature's display form. For a limit's count it is the count, and
/// for a limit without a pattern the limit.
/// </param>
/// <param name="Message">A human-readable message ending with a concrete suggested fix.</param>
public sealed record SchemaValidationError(
    string SchemaName,
    SchemaValidationErrorKind Kind,
    string OffendingSymbol,
    string Message);
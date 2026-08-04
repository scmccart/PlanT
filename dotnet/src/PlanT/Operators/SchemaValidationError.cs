namespace PlanT.Operators;

/// <summary>
/// The registration-time semantic rules <see cref="SchemaSet.Create"/> checks across a whole
/// collection of schemas — cross-schema invariants no single <see cref="OperatorSchema"/> can
/// enforce on itself. Two further criteria from the epic — nested (non-flat) terms and negative
/// static costs — are unrepresentable by construction (Epic 01's term model and <see cref="Cost"/>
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
}

/// <summary>
/// One registration-time finding from <see cref="SchemaSet.Create"/>: the offending schema, which
/// rule it broke, the offending symbol (a variable's or a signature's display form), and a
/// human-readable message that always ends with a concrete suggested fix.
/// </summary>
/// <param name="SchemaName">The name of the schema that broke the rule.</param>
/// <param name="Kind">Which rule was broken.</param>
/// <param name="OffendingSymbol">The offending variable's or signature's display form.</param>
/// <param name="Message">A human-readable message ending with a concrete suggested fix.</param>
public sealed record SchemaValidationError(
    string SchemaName,
    SchemaValidationErrorKind Kind,
    string OffendingSymbol,
    string Message);
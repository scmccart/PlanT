using System.Collections.Immutable;
using System.Linq;

using PlanT.Terms;

namespace PlanT.Operators;

/// <summary>
/// A validated, immutable collection of <see cref="OperatorSchema"/>s — the
/// proof-carrying-wrapper rung of
/// docs/reference/make-illegal-states-unrepresentable.md. <see cref="Create"/> is the only way to
/// obtain one, so possessing a <see cref="SchemaSet"/> certifies every schema in it satisfies the
/// cross-schema invariants (bindable effect variables, unique name/arity signatures, no unused
/// parameters) with no further definition checks needed at plan time. A bare
/// <see cref="OperatorSchema"/> is unvalidated authoring data; consumers that need the invariants
/// (the planner, Epic 04) accept only a <see cref="SchemaSet"/>.
/// </summary>
public sealed class SchemaSet
{
    private readonly ImmutableDictionary<(string Name, int Arity), OperatorSchema> _byNameAndArity;

    private SchemaSet(ImmutableArray<OperatorSchema> schemas)
    {
        Schemas = schemas;
        _byNameAndArity = schemas.ToImmutableDictionary(static schema => (schema.Name, schema.Parameters.Length));
    }

    /// <summary>Every registered schema, in registration order.</summary>
    public IReadOnlyList<OperatorSchema> Schemas { get; }

    /// <summary>
    /// Looks up a schema by its registration signature. Same-name schemas with different arities
    /// are legal, Prolog-style, so both <paramref name="name"/> and <paramref name="arity"/>
    /// (parameter count) are required to identify one. Throws <see cref="KeyNotFoundException"/>
    /// when no schema was registered under that signature — every signature reachable through a
    /// validated <see cref="SchemaSet"/> is guaranteed present, so a miss here means the caller is
    /// asking for a signature that was never registered.
    /// </summary>
    public OperatorSchema this[string name, int arity] =>
        _byNameAndArity.TryGetValue((name, arity), out var schema)
            ? schema
            : throw new KeyNotFoundException(
                $"No operator schema is registered for signature '{name}/{arity}'.");

    /// <summary>
    /// Walks every schema in <paramref name="schemas"/>, collecting **every** violation of
    /// <see cref="SchemaValidationErrorKind.UnboundEffectVariable"/>, <see cref="SchemaValidationErrorKind.UnusedParameter"/>,
    /// <see cref="SchemaValidationErrorKind.UnbindableParameter"/>, and
    /// <see cref="SchemaValidationErrorKind.DuplicateSchemaSignature"/> before returning — never failing fast — so the host
    /// can report every modeling mistake from one call. An empty <paramref name="schemas"/> is
    /// valid and produces an empty <see cref="SchemaSet"/>.
    /// </summary>
    public static Result<SchemaSet, SchemaValidationErrors> Create(IEnumerable<OperatorSchema> schemas)
    {
        ArgumentNullException.ThrowIfNull(schemas);

        var schemaArray = schemas.ToImmutableArray();
        var errors = Validate(schemaArray);

        return errors.IsEmpty
            ? Result.Success<SchemaSet, SchemaValidationErrors>(new SchemaSet(schemaArray))
            : Result.Failure<SchemaSet, SchemaValidationErrors>(new SchemaValidationErrors(errors));
    }

    private static ImmutableArray<SchemaValidationError> Validate(ImmutableArray<OperatorSchema> schemas)
    {
        var errors = ImmutableArray.CreateBuilder<SchemaValidationError>();

        foreach (var schema in schemas)
        {
            ValidateUnboundEffectVariables(schema, errors);
            ValidateUnusedParameters(schema, errors);
            ValidateUnbindableParameters(schema, errors);
        }

        ValidateDuplicateSignatures(schemas, errors);

        return errors.ToImmutable();
    }

    // Bound-set = parameters ∪ variables appearing in preconditions. Any variable in the add list
    // or delete list outside that set can never be given a value before the effect fires. Each
    // unbound variable is reported once per schema even if it recurs across both effect lists.
    private static void ValidateUnboundEffectVariables(
        OperatorSchema schema, ImmutableArray<SchemaValidationError>.Builder errors)
    {
        var bound = new HashSet<Variable>(schema.Parameters);
        foreach (var variable in schema.Preconditions.SelectMany(static fact => fact.Arguments).OfType<Variable>())
        {
            bound.Add(variable);
        }

        var reported = new HashSet<Variable>();
        var effectVariables = schema.AddList.Concat(schema.DeleteList)
            .SelectMany(static fact => fact.Arguments)
            .OfType<Variable>();

        foreach (var variable in effectVariables)
        {
            if (!bound.Contains(variable) && reported.Add(variable))
            {
                errors.Add(new SchemaValidationError(
                    schema.Name,
                    SchemaValidationErrorKind.UnboundEffectVariable,
                    variable.ToString(),
                    $"Schema '{schema.Name}': effect variable '{variable}' appears in no parameter or " +
                    "precondition; add it to the parameters or constrain it in a precondition."));
            }
        }
    }

    // A parameter that never appears in a precondition or either effect list can only ever reach
    // a plan step unbound — it contributes nothing and is very likely a modeling mistake.
    private static void ValidateUnusedParameters(
        OperatorSchema schema, ImmutableArray<SchemaValidationError>.Builder errors)
    {
        var used = new HashSet<Variable>(
            schema.Preconditions.Concat(schema.AddList).Concat(schema.DeleteList)
                .SelectMany(static fact => fact.Arguments)
                .OfType<Variable>());

        foreach (var parameter in schema.Parameters)
        {
            if (!used.Contains(parameter))
            {
                errors.Add(new SchemaValidationError(
                    schema.Name,
                    SchemaValidationErrorKind.UnusedParameter,
                    parameter.ToString(),
                    $"Schema '{schema.Name}': parameter '{parameter}' appears in no precondition or effect; " +
                    "remove the parameter or use it — it can only ever reach a plan step unbound."));
            }
        }
    }

    // Bindable set = variables appearing in any precondition ∪ variables appearing in any
    // add-list fact. Regression binds a parameter in exactly two ways: unifying a precondition
    // against the initial state, or unifying an add-list fact against an open goal condition — so
    // a parameter reachable by neither can never be given a value. Delete-list variables are
    // deliberately excluded: the delete list is consulted only by the clobber check, which
    // unifies delete effects against protected conditions solely to *reject* a candidate move — a
    // successful unification there kills the branch and commits no bindings, so it cannot bind a
    // parameter either.
    private static void ValidateUnbindableParameters(
        OperatorSchema schema, ImmutableArray<SchemaValidationError>.Builder errors)
    {
        var bindable = new HashSet<Variable>(
            schema.Preconditions.Concat(schema.AddList)
                .SelectMany(static fact => fact.Arguments)
                .OfType<Variable>());

        foreach (var parameter in schema.Parameters)
        {
            if (!bindable.Contains(parameter))
            {
                errors.Add(new SchemaValidationError(
                    schema.Name,
                    SchemaValidationErrorKind.UnbindableParameter,
                    parameter.ToString(),
                    $"Schema '{schema.Name}': parameter '{parameter}' appears in no precondition and no " +
                    "add effect; nothing can bind it — add it to a precondition, move it into an add " +
                    "effect, or drop the parameter."));
            }
        }
    }

    // Uniqueness key is (Name, arity): same-name schemas at different arities are legal overloads,
    // Prolog-style. One error is reported per schema beyond the first seen at a given signature,
    // so a pair sharing a signature yields exactly one finding.
    private static void ValidateDuplicateSignatures(
        ImmutableArray<OperatorSchema> schemas, ImmutableArray<SchemaValidationError>.Builder errors)
    {
        var seen = new HashSet<(string Name, int Arity)>();

        foreach (var schema in schemas)
        {
            var signature = (schema.Name, Arity: schema.Parameters.Length);

            if (!seen.Add(signature))
            {
                errors.Add(new SchemaValidationError(
                    schema.Name,
                    SchemaValidationErrorKind.DuplicateSchemaSignature,
                    $"{schema.Name}/{signature.Arity}",
                    $"Schema '{schema.Name}': signature '{schema.Name}/{signature.Arity}' is already " +
                    "registered by another schema; plan steps are identified by name/arity, so rename " +
                    "one or change its parameters."));
            }
        }
    }
}
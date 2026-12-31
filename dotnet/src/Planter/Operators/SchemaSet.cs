using System.Collections.Immutable;
using System.Globalization;
using System.Linq;

using Planter.Numbers;
using Planter.Terms;

namespace Planter.Operators;

/// <summary>
/// A validated, immutable collection of <see cref="OperatorSchema"/>s and the <see cref="Limit"/>s of
/// their world — the proof-carrying-wrapper rung of
/// docs/reference/make-illegal-states-unrepresentable.md. <c>Create</c> is the only way to
/// obtain one, so possessing a <see cref="SchemaSet"/> certifies every schema in it satisfies the
/// cross-schema invariants (bindable effect variables, unique name/arity signatures, no unused
/// parameters) with no further definition checks needed at plan time. A bare
/// <see cref="OperatorSchema"/> is unvalidated authoring data; consumers that need the invariants
/// (the planner) accept only a <see cref="SchemaSet"/>.
/// </summary>
/// <remarks>
/// Two sets are equal when their schemas and their limits are pairwise equal, in order. As for a
/// single <see cref="OperatorSchema"/>, a difference in cost alone does not count.
/// </remarks>
public sealed class SchemaSet : IEquatable<SchemaSet>
{
    private readonly ImmutableDictionary<(string Name, int Arity), OperatorSchema> _byNameAndArity;
    private readonly ImmutableArray<Limit> _limits;

    private SchemaSet(ImmutableArray<OperatorSchema> schemas, ImmutableArray<Limit> limits)
    {
        Schemas = schemas;
        _limits = limits;
        _byNameAndArity = schemas.ToImmutableDictionary(static schema => (schema.Name, schema.Parameters.Length));
    }

    /// <summary>Every registered schema, in registration order.</summary>
    public IReadOnlyList<OperatorSchema> Schemas { get; }

    /// <summary>The limits the model states, in registration order.</summary>
    public IReadOnlyList<Limit> Limits => _limits;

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
    /// <see cref="SchemaValidationErrorKind.UnbindableParameter"/>,
    /// <see cref="SchemaValidationErrorKind.UnboundNumericVariable"/>, and
    /// <see cref="SchemaValidationErrorKind.DuplicateSchemaSignature"/> before returning — never failing fast — so the host
    /// can report every modeling mistake from one call. An empty <paramref name="schemas"/> is
    /// valid and produces an empty <see cref="SchemaSet"/>.
    /// </summary>
    public static Result<SchemaSet, SchemaValidationErrors> Create(IEnumerable<OperatorSchema> schemas) =>
        Create(schemas, []);

    /// <summary>
    /// <see cref="Create(IEnumerable{OperatorSchema})"/> for a model that also states
    /// <paramref name="limits"/>. Every planning call with the set uses them, and none checks them
    /// against the schemas (see <see cref="Limit"/>).
    /// </summary>
    /// <remarks>
    /// Each limit is checked by itself, and its findings follow those of the schemas:
    /// <see cref="SchemaValidationErrorKind.LimitCountOutOfRange"/>,
    /// <see cref="SchemaValidationErrorKind.LimitWithoutPattern"/>,
    /// <see cref="SchemaValidationErrorKind.LimitKeyNotInPattern"/>, and
    /// <see cref="SchemaValidationErrorKind.LimitVariableShared"/>.
    /// </remarks>
    public static Result<SchemaSet, SchemaValidationErrors> Create(
        IEnumerable<OperatorSchema> schemas, IEnumerable<Limit> limits)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        ArgumentNullException.ThrowIfNull(limits);

        var schemaArray = schemas.ToImmutableArray();
        var limitArray = limits.ToImmutableArray();
        var errors = Validate(schemaArray, limitArray);

        return errors.IsEmpty
            ? Result.Success<SchemaSet, SchemaValidationErrors>(new SchemaSet(schemaArray, limitArray))
            : Result.Failure<SchemaSet, SchemaValidationErrors>(new SchemaValidationErrors(errors));
    }

    /// <summary>Structural equality over the schemas and the limits, in order; see the type remarks.</summary>
    public bool Equals(SchemaSet? other) =>
        other is not null && Schemas.SequenceEqual(other.Schemas) && _limits.SequenceEqual(other._limits);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as SchemaSet);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var schema in Schemas)
        {
            hash.Add(schema);
        }

        foreach (var limit in _limits)
        {
            hash.Add(limit);
        }

        return hash.ToHashCode();
    }

    /// <summary>Equivalent to <see cref="Equals(SchemaSet?)"/>, with <see langword="null"/> equal only to <see langword="null"/>.</summary>
    public static bool operator ==(SchemaSet? left, SchemaSet? right) => left is null ? right is null : left.Equals(right);

    /// <summary>The negation of <see cref="operator ==(SchemaSet?, SchemaSet?)"/>.</summary>
    public static bool operator !=(SchemaSet? left, SchemaSet? right) => !(left == right);

    private static ImmutableArray<SchemaValidationError> Validate(
        ImmutableArray<OperatorSchema> schemas, ImmutableArray<Limit> limits)
    {
        var errors = ImmutableArray.CreateBuilder<SchemaValidationError>();

        foreach (var schema in schemas)
        {
            // One mistake, one finding: the other rules on variables pass these over.
            var numeric = ValidateNumericVariables(schema, errors);
            ValidateUnboundEffectVariables(schema, numeric, errors);
            ValidateUnusedParameters(schema, numeric, errors);
            ValidateUnbindableParameters(schema, numeric, errors);
        }

        ValidateDuplicateSignatures(schemas, errors);
        foreach (var limit in limits)
        {
            ValidateLimit(limit, errors);
        }

        return errors.ToImmutable();
    }

    // A limit's findings: its count, its patterns, then each key variable and each other variable
    // once, in the order the limit gives them.
    private static void ValidateLimit(Limit limit, ImmutableArray<SchemaValidationError>.Builder errors)
    {
        void Report(SchemaValidationErrorKind kind, string symbol, string problem) =>
            errors.Add(new SchemaValidationError(limit.ToString(), kind, symbol, $"Limit '{limit}': {problem}"));

        // No upper check: Limit.MaxCount is the largest int.
        if (limit.Count < 1)
        {
            Report(
                SchemaValidationErrorKind.LimitCountOutOfRange,
                limit.Count.ToString(CultureInfo.InvariantCulture),
                $"a limit allows from 1 to {Limit.MaxCount} facts; give a count in that range.");
        }

        if (limit.Patterns.IsEmpty)
        {
            Report(
                SchemaValidationErrorKind.LimitWithoutPattern,
                limit.ToString(),
                "it has no pattern, so it counts no fact; add the facts it speaks of.");
            return;
        }

        foreach (var variable in limit.Key)
        {
            if (limit.Patterns.FirstOrDefault(pattern => !pattern.Arguments.Contains(variable)) is Fact without)
            {
                Report(
                    SchemaValidationErrorKind.LimitKeyNotInPattern,
                    variable.ToString(),
                    $"key variable '{variable}' is not in pattern '{without}', so that pattern's facts have no " +
                    "key; add it to the pattern or take it out of the key.");
            }
        }

        var seen = new HashSet<Variable>(limit.Key);
        foreach (var variable in limit.Patterns.SelectMany(static pattern => pattern.Arguments).OfType<Variable>())
        {
            if (seen.Add(variable) && limit.Patterns.Count(pattern => pattern.Arguments.Contains(variable)) > 1)
            {
                Report(
                    SchemaValidationErrorKind.LimitVariableShared,
                    variable.ToString(),
                    $"variable '{variable}' is in two patterns but not in the key, so all its values count " +
                    $"together; write 'per {variable}' to count each value apart, or use two names.");
            }
        }
    }

    // Finds each variable of a comparison or a sum that no precondition binds, and returns them. A
    // parameter is not enough, since it can be left without a value.
    private static HashSet<Variable> ValidateNumericVariables(
        OperatorSchema schema, ImmutableArray<SchemaValidationError>.Builder errors)
    {
        var bound = new HashSet<Variable>(
            schema.Preconditions.SelectMany(static fact => fact.Arguments).OfType<Variable>());
        var unbound = new HashSet<Variable>();
        var numeric = schema.Comparisons.SelectMany(static comparison => comparison.Variables)
            .Concat(schema.AddList.SelectMany(static effect => effect.SumVariables));

        foreach (var variable in numeric)
        {
            if (!bound.Contains(variable) && unbound.Add(variable))
            {
                errors.Add(new SchemaValidationError(
                    schema.Name,
                    SchemaValidationErrorKind.UnboundNumericVariable,
                    variable.ToString(),
                    $"Schema '{schema.Name}': '{variable}' is compared or computed with, and appears in no " +
                    "precondition that is a fact; add one that holds it, or correct the name."));
            }
        }

        return unbound;
    }

    private static IEnumerable<Variable> AddedVariables(OperatorSchema schema) =>
        schema.AddList.SelectMany(static effect => effect.PlainVariables);

    // Bound-set = parameters ∪ variables appearing in preconditions. Any variable in the add list
    // or delete list outside that set can never be given a value before the effect fires. Each
    // unbound variable is reported once per schema even if it recurs across both effect lists.
    private static void ValidateUnboundEffectVariables(
        OperatorSchema schema, HashSet<Variable> numeric, ImmutableArray<SchemaValidationError>.Builder errors)
    {
        var bound = new HashSet<Variable>(schema.Parameters);
        foreach (var variable in schema.Preconditions.SelectMany(static fact => fact.Arguments).OfType<Variable>())
        {
            bound.Add(variable);
        }

        var reported = new HashSet<Variable>();
        var effectVariables = AddedVariables(schema)
            .Concat(schema.DeleteList.SelectMany(static fact => fact.Arguments).OfType<Variable>());

        foreach (var variable in effectVariables)
        {
            if (!bound.Contains(variable) && !numeric.Contains(variable) && reported.Add(variable))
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
        OperatorSchema schema, HashSet<Variable> numeric, ImmutableArray<SchemaValidationError>.Builder errors)
    {
        var used = new HashSet<Variable>(
            schema.Preconditions.Concat(schema.DeleteList)
                .SelectMany(static fact => fact.Arguments)
                .OfType<Variable>()
                .Concat(AddedVariables(schema)));

        foreach (var parameter in schema.Parameters)
        {
            if (!used.Contains(parameter) && !numeric.Contains(parameter))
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
        OperatorSchema schema, HashSet<Variable> numeric, ImmutableArray<SchemaValidationError>.Builder errors)
    {
        var bindable = new HashSet<Variable>(
            schema.Preconditions
                .SelectMany(static fact => fact.Arguments)
                .OfType<Variable>()
                .Concat(AddedVariables(schema)));

        foreach (var parameter in schema.Parameters)
        {
            if (!bindable.Contains(parameter) && !numeric.Contains(parameter))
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
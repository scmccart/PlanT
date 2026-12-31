using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.States;

namespace Planter.Language;

/// <summary>
/// Loads Planter language text into a <see cref="Document"/>: a pure computation with no IO that
/// never throws for any input text.
/// </summary>
/// <remarks>
/// The grammar, the lexical rules, the error kinds, and the error positions are
/// <c>docs/designs/language.md</c>, a contract every Planter implementation shares (ADR-0011) and that
/// the conformance suite under <c>fixtures/language/</c> pins as data.
/// </remarks>
public static class DocumentLoader
{
    /// <summary>Loads <paramref name="text"/> into a <see cref="Document"/>.</summary>
    /// <remarks>
    /// <para>
    /// Loading runs in two phases (<c>docs/designs/language.md</c>, "Loading"). The syntax phase
    /// lexes and parses the whole text and stops at the first error. Only if it succeeds does the
    /// semantic phase run: it checks the goal-naming rule and registers each operator schema and
    /// each limit alone, collecting every error. If neither phase finds an error, the facts become
    /// the document's initial state, the schemas and limits are registered together into its schema
    /// set, each in clause order, and the goals keep their written order.
    /// </para>
    /// <para>
    /// The text is read as Unicode code points: positions count code points, an unpaired UTF-16
    /// surrogate counts as one, and a single leading U+FEFF is skipped. A host reading a
    /// <c>.plant</c> file should decode its bytes without stripping a byte order mark (for example
    /// with <see cref="System.Text.Encoding.UTF8"/>'s <c>GetString</c>), so positions match every
    /// other implementation.
    /// </para>
    /// </remarks>
    /// <param name="text">The text to load.</param>
    /// <returns>
    /// The document, or <see cref="LoadErrors"/> holding the single first syntax error, or every
    /// semantic error sorted by line, column, and kind name with exact duplicates removed.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    /// <example>
    /// <code>
    /// var loaded = DocumentLoader.Load("axeAvailable.\noperator GetAxe needs axeAvailable adds hasAxe.\n?- hasAxe.");
    /// if (loaded.IsSuccess)
    /// {
    ///     var document = loaded.Value;
    ///     var outcome = Planner.Plan(document.State, document.Schemas, document.Goals[0].Goal);
    /// }
    /// else
    /// {
    ///     foreach (var error in loaded.Error)
    ///     {
    ///         Console.WriteLine($"{error.Line}:{error.Column} {error.Kind.Name()}: {error.Message}");
    ///     }
    /// }
    /// </code>
    /// </example>
    public static Result<Document, LoadErrors> Load(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return Parser.TryParse(text, out var parsed, out var error)
            ? SemanticPhase(parsed)
            : Result.Failure<Document, LoadErrors>(LoadErrors.Syntax(error));
    }

    private static Result<Document, LoadErrors> SemanticPhase(ParsedText parsed)
    {
        var errors = GoalNamingErrors(parsed.Goals);
        foreach (var clause in parsed.Limits)
        {
            AddLimitErrors(clause, errors);
        }

        foreach (var clause in parsed.Operators)
        {
            AddRegistrationErrors(clause, errors);
        }

        AddDuplicateSignatureErrors(parsed.Operators, errors);

        foreach (var clause in parsed.Goals)
        {
            if (Goal.FirstUnbound(clause.Conditions, clause.Comparisons) is { } unbound)
            {
                errors.Add(new LoadError(
                    LoadErrorKind.UnboundNumericVariable, clause.Position, Goal.UnboundMessage(unbound)));
            }
        }

        if (errors.Count > 0)
        {
            return Result.Failure<Document, LoadErrors>(LoadErrors.Semantic(SortAndDeduplicate(errors)));
        }

        // Each schema and limit registered alone and no signature repeated, so registering them
        // together succeeds; its errors are still mapped rather than assumed away, so loading
        // cannot throw.
        var registered = SchemaSet.Create(
            parsed.Operators.Select(static clause => clause.Schema),
            parsed.Limits.Select(static clause => clause.Limit));
        if (!registered.IsSuccess)
        {
            var mapped = registered.Error
                .Select(failure => new LoadError(
                    RegistrationKind(failure.Kind),
                    parsed.Operators.FirstOrDefault(clause => clause.Schema.Name == failure.SchemaName)?.NamePosition
                        ?? Position.Start,
                    failure.Message))
                .ToList();
            return Result.Failure<Document, LoadErrors>(LoadErrors.Semantic(SortAndDeduplicate(mapped)));
        }

        var goals = parsed.Goals
            .Select(static clause =>
            {
                // Every comparison's variables were checked above.
                var goal = Goal.WithComparisons(clause.Conditions, clause.Comparisons);
                return clause.Name is null ? NamedGoal.Anonymous(goal) : NamedGoal.Named(clause.Name, goal);
            })
            .ToImmutableArray();

        // The goal-naming rule was checked above, through the same rule Document.Create applies.
        return Result.Success<Document, LoadErrors>(new Document(State.From(parsed.Facts), registered.Value, goals));
    }

    /// <summary>
    /// <c>unnamedGoal</c> at each anonymous goal's <c>?-</c> and <c>duplicateGoalName</c> at each
    /// repeated name, when the text has two or more goals.
    /// </summary>
    private static List<LoadError> GoalNamingErrors(ImmutableArray<GoalClause> goals) =>
        Document.GoalNamingViolations(goals.Select(static goal => goal.Name).ToList())
            .Select(violation =>
            {
                var clause = goals[violation.GoalIndex];
                return violation.Kind == DocumentErrorKind.UnnamedGoal
                    ? new LoadError(
                        LoadErrorKind.UnnamedGoal,
                        clause.Position,
                        "A text with two or more goals must name every goal.")
                    : new LoadError(
                        LoadErrorKind.DuplicateGoalName,
                        clause.Position,
                        $"The goal name '{clause.Name}' is already used by an earlier goal.");
            })
            .ToList();

    /// <summary>
    /// Registers <paramref name="clause"/>'s schema <b>alone</b>, so each per-schema error it
    /// reports belongs to this clause unambiguously, and positions every error at the clause's name.
    /// </summary>
    private static void AddRegistrationErrors(OperatorClause clause, List<LoadError> errors)
    {
        var registered = SchemaSet.Create([clause.Schema]);
        if (registered.IsSuccess)
        {
            return;
        }

        foreach (var failure in registered.Error)
        {
            errors.Add(new LoadError(RegistrationKind(failure.Kind), clause.NamePosition, failure.Message));
        }
    }

    /// <summary>
    /// Registers <paramref name="clause"/>'s limit <b>alone</b>, for the same reason, and positions
    /// every error at the word <c>limit</c>.
    /// </summary>
    private static void AddLimitErrors(LimitClause clause, List<LoadError> errors)
    {
        var registered = SchemaSet.Create([], [clause.Limit]);
        if (registered.IsSuccess)
        {
            return;
        }

        foreach (var failure in registered.Error)
        {
            errors.Add(new LoadError(RegistrationKind(failure.Kind), clause.Position, failure.Message));
        }
    }

    /// <summary>
    /// One <c>duplicateSchemaSignature</c> at the name of each operator clause after the first with
    /// the same name and parameter count. Computed here, not by registration, so each error has one
    /// clause to point at.
    /// </summary>
    private static void AddDuplicateSignatureErrors(ImmutableArray<OperatorClause> operators, List<LoadError> errors)
    {
        var seen = new HashSet<(string Name, int Arity)>();
        foreach (var clause in operators)
        {
            var name = clause.Schema.Name;
            var arity = clause.Schema.Parameters.Length;
            if (!seen.Add((name, arity)))
            {
                errors.Add(new LoadError(
                    LoadErrorKind.DuplicateSchemaSignature,
                    clause.NamePosition,
                    $"An earlier operator already has the name '{name}' and {arity} parameter{(arity == 1 ? string.Empty : "s")}."));
            }
        }
    }

    /// <summary>
    /// Sorts by line, then column, then kind name (ordinal), stably, and removes exact duplicates
    /// (the same kind at the same position), keeping the first.
    /// </summary>
    private static ImmutableArray<LoadError> SortAndDeduplicate(List<LoadError> errors)
    {
        var sorted = errors
            .OrderBy(static error => error.Position)
            .ThenBy(static error => error.Kind.Name(), StringComparer.Ordinal);
        var result = ImmutableArray.CreateBuilder<LoadError>(errors.Count);
        foreach (var error in sorted)
        {
            if (result.Count > 0 && result[^1].Kind == error.Kind && result[^1].Position == error.Position)
            {
                continue;
            }

            result.Add(error);
        }

        return result.ToImmutable();
    }

    private static LoadErrorKind RegistrationKind(SchemaValidationErrorKind kind) => kind switch
    {
        SchemaValidationErrorKind.UnboundEffectVariable => LoadErrorKind.UnboundEffectVariable,
        SchemaValidationErrorKind.DuplicateSchemaSignature => LoadErrorKind.DuplicateSchemaSignature,
        SchemaValidationErrorKind.UnusedParameter => LoadErrorKind.UnusedParameter,
        SchemaValidationErrorKind.UnbindableParameter => LoadErrorKind.UnbindableParameter,
        SchemaValidationErrorKind.UnboundNumericVariable => LoadErrorKind.UnboundNumericVariable,
        SchemaValidationErrorKind.LimitKeyNotInPattern => LoadErrorKind.LimitKeyNotInPattern,
        SchemaValidationErrorKind.LimitVariableShared => LoadErrorKind.LimitVariableShared,
        // The syntax phase lets neither through. They are still mapped, so loading cannot throw.
        SchemaValidationErrorKind.LimitCountOutOfRange
            or SchemaValidationErrorKind.LimitWithoutPattern => LoadErrorKind.InvalidLimit,
        _ => throw new UnreachableException($"Not a defined schema validation error kind: {kind}."),
    };
}
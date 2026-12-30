namespace Planter.Language;

/// <summary>
/// Which loading phase reports an error kind, and so which error policy applies.
/// </summary>
public enum LoadPhase
{
    /// <summary>The syntax phase: lexing and parsing, which stops at the first error.</summary>
    Syntax,

    /// <summary>The semantic phase: goal naming and the registration of operators and limits, which collects every error.</summary>
    Semantic,
}

/// <summary>
/// The kind of a load error: the fixed list in <c>docs/designs/language.md</c>, "Error kinds".
/// </summary>
/// <remarks>
/// Exhaustive by design. The list is a closed contract every Planter implementation shares
/// (ADR-0011), so adding a kind is a design change, not an incremental extension.
/// <see cref="LoadErrorKindExtensions.Name(LoadErrorKind)"/> gives each kind's name as the design
/// spells it, and <see cref="LoadErrorKindExtensions.Phase(LoadErrorKind)"/> its phase.
/// </remarks>
public enum LoadErrorKind
{
    /// <summary>A code point that cannot begin a token, or a lone <c>-</c>, <c>?</c>, <c>:</c>, or <c>/</c>.</summary>
    UnexpectedCharacter,

    /// <summary>A token the grammar does not accept at that place.</summary>
    UnexpectedToken,

    /// <summary>The text ends where a token is required.</summary>
    UnexpectedEndOfText,

    /// <summary>
    /// The text ends, or a line feed comes, before the closing quote of a string: a string closes
    /// on the line it opens on. Positioned at the opening quote.
    /// </summary>
    UnterminatedString,

    /// <summary>A <c>\</c> in a string followed by a code point other than <c>"</c>, <c>\</c>, or <c>n</c>.</summary>
    InvalidEscape,

    /// <summary>
    /// A string whose value, after its escapes are read, is empty or whitespace only (the 25
    /// Unicode White_Space code points <c>docs/designs/planner.md</c>, "Symbols", lists).
    /// </summary>
    BlankString,

    /// <summary>A number directly followed by an ASCII letter or <c>_</c>.</summary>
    MalformedNumber,

    /// <summary>An integer literal outside 64 signed bits.</summary>
    IntegerOutOfRange,

    /// <summary>A double literal that converts to an infinity.</summary>
    NumberOutOfRange,

    /// <summary>
    /// A reserved word as a functor, operator name, goal name, variable name, or argument other
    /// than <c>true</c> or <c>false</c>.
    /// </summary>
    ReservedWord,

    /// <summary><c>:-</c> outside a string or comment.</summary>
    RulesNotSupported,

    /// <summary><c>(</c> directly after an argument.</summary>
    NestedTerm,

    /// <summary><c>()</c> after a functor or an operator name.</summary>
    EmptyArguments,

    /// <summary>A fact clause containing a variable.</summary>
    NonGroundFact,

    /// <summary>An operator parameter that is an identifier, reserved word, number, or string.</summary>
    ParameterNotVariable,

    /// <summary>A section word used twice in one operator clause.</summary>
    DuplicateSection,

    /// <summary>A negative cost literal.</summary>
    InvalidCost,

    /// <summary>An anonymous goal in a text with two or more goals.</summary>
    UnnamedGoal,

    /// <summary>A goal name already used by an earlier goal.</summary>
    DuplicateGoalName,

    /// <summary>An effect variable in no parameter or precondition (schema registration).</summary>
    UnboundEffectVariable,

    /// <summary>An operator with the name and parameter count of an earlier one.</summary>
    DuplicateSchemaSignature,

    /// <summary>A parameter in no precondition and no effect (schema registration).</summary>
    UnusedParameter,

    /// <summary>A parameter in no precondition and no add effect (schema registration).</summary>
    UnbindableParameter,

    /// <summary>
    /// A variable of a comparison or a sum that no term of the operator's <c>needs</c>, or of the
    /// goal, holds.
    /// </summary>
    UnboundNumericVariable,

    /// <summary>A limit's count that is not an integer literal from 1 to 2147483647.</summary>
    InvalidLimit,

    /// <summary>A sum somewhere other than an operator's <c>adds</c> or a comparison. Positioned at its first sign.</summary>
    ExpressionNotAllowed,

    /// <summary>A key variable missing from one of its limit's patterns (registration).</summary>
    LimitKeyNotInPattern,

    /// <summary>A variable outside the key in two of a limit's patterns (registration).</summary>
    LimitVariableShared,
}

/// <summary>
/// The contract facts about each <see cref="LoadErrorKind"/>: its name as
/// <c>docs/designs/language.md</c> spells it, and the phase that reports it.
/// </summary>
public static class LoadErrorKindExtensions
{
    /// <summary>
    /// The kind's name exactly as <c>docs/designs/language.md</c> writes it
    /// (<c>unexpectedCharacter</c>, <c>duplicateSchemaSignature</c>, ...). Semantic errors sort by
    /// this name, ordinally, after their position.
    /// </summary>
    /// <param name="kind">The kind to name.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a defined kind.</exception>
    public static string Name(this LoadErrorKind kind) => kind switch
    {
        LoadErrorKind.UnexpectedCharacter => "unexpectedCharacter",
        LoadErrorKind.UnexpectedToken => "unexpectedToken",
        LoadErrorKind.UnexpectedEndOfText => "unexpectedEndOfText",
        LoadErrorKind.UnterminatedString => "unterminatedString",
        LoadErrorKind.InvalidEscape => "invalidEscape",
        LoadErrorKind.BlankString => "blankString",
        LoadErrorKind.MalformedNumber => "malformedNumber",
        LoadErrorKind.IntegerOutOfRange => "integerOutOfRange",
        LoadErrorKind.NumberOutOfRange => "numberOutOfRange",
        LoadErrorKind.ReservedWord => "reservedWord",
        LoadErrorKind.RulesNotSupported => "rulesNotSupported",
        LoadErrorKind.NestedTerm => "nestedTerm",
        LoadErrorKind.EmptyArguments => "emptyArguments",
        LoadErrorKind.NonGroundFact => "nonGroundFact",
        LoadErrorKind.ParameterNotVariable => "parameterNotVariable",
        LoadErrorKind.DuplicateSection => "duplicateSection",
        LoadErrorKind.InvalidCost => "invalidCost",
        LoadErrorKind.UnnamedGoal => "unnamedGoal",
        LoadErrorKind.DuplicateGoalName => "duplicateGoalName",
        LoadErrorKind.UnboundEffectVariable => "unboundEffectVariable",
        LoadErrorKind.DuplicateSchemaSignature => "duplicateSchemaSignature",
        LoadErrorKind.UnusedParameter => "unusedParameter",
        LoadErrorKind.UnbindableParameter => "unbindableParameter",
        LoadErrorKind.UnboundNumericVariable => "unboundNumericVariable",
        LoadErrorKind.InvalidLimit => "invalidLimit",
        LoadErrorKind.ExpressionNotAllowed => "expressionNotAllowed",
        LoadErrorKind.LimitKeyNotInPattern => "limitKeyNotInPattern",
        LoadErrorKind.LimitVariableShared => "limitVariableShared",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a defined load error kind."),
    };

    /// <summary>The phase that reports <paramref name="kind"/>.</summary>
    /// <param name="kind">The kind to classify.</param>
    public static LoadPhase Phase(this LoadErrorKind kind) => kind switch
    {
        LoadErrorKind.UnnamedGoal
            or LoadErrorKind.DuplicateGoalName
            or LoadErrorKind.UnboundEffectVariable
            or LoadErrorKind.DuplicateSchemaSignature
            or LoadErrorKind.UnusedParameter
            or LoadErrorKind.UnbindableParameter
            or LoadErrorKind.UnboundNumericVariable
            or LoadErrorKind.LimitKeyNotInPattern
            or LoadErrorKind.LimitVariableShared => LoadPhase.Semantic,
        _ => LoadPhase.Syntax,
    };
}
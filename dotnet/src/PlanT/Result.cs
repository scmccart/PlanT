namespace PlanT;

/// <summary>
/// Minimal railway-oriented result: a success carrying a <typeparamref name="TValue"/> or a
/// failure carrying a <typeparamref name="TError"/>, never both. This is the shape for
/// expected-failure boundaries throughout the codebase — errors that are values, returned, never
/// thrown (see docs/reference/railway-oriented-programming.md). The first consumer is
/// <c>SchemaSet.Create</c> (Epic 03); later epics reuse it, or define their own domain-specific
/// failure type, as their error shape warrants.
/// </summary>
/// <remarks>
/// Deliberately minimal: <see cref="IsSuccess"/>, wrong-side-throwing accessors, and
/// <see cref="Match{TResult}"/> only — no <c>Bind</c>/<c>Map</c>/<c>Tee</c> combinator suite until
/// a second consumer proves the need.
/// </remarks>
public readonly struct Result<TValue, TError>
{
    private readonly TValue _value;
    private readonly TError _error;

    internal Result(bool isSuccess, TValue value, TError error)
    {
        IsSuccess = isSuccess;
        _value = value;
        _error = error;
    }

    /// <summary>Whether this result is on the success track.</summary>
    public bool IsSuccess { get; }

    /// <summary>The success value. Throws <see cref="InvalidOperationException"/> if this result is a failure.</summary>
    public TValue Value =>
        IsSuccess
            ? _value
            : throw new InvalidOperationException(
                "Value was accessed on a failed Result; this result is a failure. Check IsSuccess before accessing Value, or access Error instead.");

    /// <summary>The failure error. Throws <see cref="InvalidOperationException"/> if this result is a success.</summary>
    public TError Error =>
        IsSuccess
            ? throw new InvalidOperationException(
                "Error was accessed on a successful Result; this result is a success. Check IsSuccess before accessing Error, or access Value instead.")
            : _error;

    /// <summary>Dispatches to <paramref name="onSuccess"/> or <paramref name="onFailure"/> depending on <see cref="IsSuccess"/>, returning that branch's result.</summary>
    public TResult Match<TResult>(Func<TValue, TResult> onSuccess, Func<TError, TResult> onFailure) =>
        IsSuccess ? onSuccess(_value) : onFailure(_error);
}

/// <summary>
/// Factory methods for <see cref="Result{TValue, TError}"/>. A non-generic host for the
/// factories: putting them on <c>Result&lt;TValue, TError&gt;</c> itself would trip CA1000 ("do
/// not declare static members on generic types"), since a caller can never infer both type
/// arguments from a single-sided value or error argument.
/// </summary>
public static class Result
{
    /// <summary>Creates a success result carrying <paramref name="value"/>.</summary>
    public static Result<TValue, TError> Success<TValue, TError>(TValue value) =>
        new(isSuccess: true, value, error: default!);

    /// <summary>Creates a failure result carrying <paramref name="error"/>.</summary>
    public static Result<TValue, TError> Failure<TValue, TError>(TError error) =>
        new(isSuccess: false, value: default!, error);
}
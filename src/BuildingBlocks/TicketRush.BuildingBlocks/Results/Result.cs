using System.Diagnostics.CodeAnalysis;

namespace TicketRush.BuildingBlocks.Results;

/// <summary>
/// The outcome of an operation that can fail in an expected way. Handlers return a Result instead of
/// throwing for business failures; exceptions are kept for bugs and infrastructure faults.
/// </summary>
public class Result
{
    protected Result(Error? error)
    {
        Error = error;
    }

    /// <summary>The failure, or <c>null</c> on success.</summary>
    public Error? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    [MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Error is not null;

    public static Result Success() => new(null);

    public static Result Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error);
    }

    public static Result<TValue> Success<TValue>(TValue value) => new(value);

    public static Result<TValue> Failure<TValue>(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<TValue>(error);
    }

    /// <summary>Lets a handler write <c>return Error.NotFound(...);</c>.</summary>
    public static implicit operator Result(Error error) => Failure(error);
}

/// <summary>A <see cref="Result"/> that carries a value on success.</summary>
public sealed class Result<TValue> : Result
{
    private readonly TValue? _value;

    internal Result(TValue value)
        : base(null)
    {
        _value = value;
    }

    internal Result(Error error)
        : base(error)
    {
    }

    /// <summary>The value. Reading it on a failed result is a bug, so it throws.</summary>
    public TValue Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"A failed result has no value (error '{Error.Code}'). Check IsSuccess first.");

    /// <summary>Lets a handler write <c>return dto;</c>.</summary>
    public static implicit operator Result<TValue>(TValue value) => new(value);

    /// <summary>Lets a handler write <c>return Error.NotFound(...);</c>.</summary>
    public static implicit operator Result<TValue>(Error error) => Failure<TValue>(error);
}

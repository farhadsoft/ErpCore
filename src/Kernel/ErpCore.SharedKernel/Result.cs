using System.Diagnostics.CodeAnalysis;

namespace ErpCore.SharedKernel;

/// <summary>
/// A machine-readable <paramref name="Code"/> (for example <c>ledger.unbalanced</c>), a human-readable message, and, when the failure
/// belongs to named inputs, the messages of each input keyed by its JSON Pointer (<c>/creditLimit/amount</c>).
/// <paramref name="Extensions"/> carries structured context the caller can act on, such as the id of the row a unique value already
/// belongs to; the Problem Details mappers copy it into the response body.
/// </summary>
[SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Error is the public vocabulary of Result; the codebase is C#-only.")]
public sealed record Error(
    string Code,
    string Message,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Fields = null,
    IReadOnlyDictionary<string, object?>? Extensions = null);

/// <summary>Outcome of an operation that can fail for business reasons. Exceptions are reserved for bugs and infrastructure faults.</summary>
public class Result
{
    private protected Result(Error? error) => Error = error;

    public Error? Error { get; }

    public bool IsSuccess => Error is null;

    public bool IsFailure => Error is not null;

    public static Result Success() => new(null);

    public static Result Failure(Error error) => new(error ?? throw new ArgumentNullException(nameof(error)));

    public static Result<T> Success<T>(T value) => new(value);

    public static Result<T> Failure<T>(Error error) => new(error ?? throw new ArgumentNullException(nameof(error)));
}

/// <summary>A <see cref="Result"/> that carries a value when it succeeded.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    internal Result(T value)
        : base(null) => _value = value;

    internal Result(Error error)
        : base(error)
    {
    }

    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("A failed result has no value.");
}

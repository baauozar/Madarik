namespace Madarik.Domain.Common;

public sealed record DomainError(string Code, string MessageEn, string MessageAr)
{
    public static readonly DomainError None = new(string.Empty, string.Empty, string.Empty);

    public static readonly DomainError Unauthorized = new(
        "Security.Unauthorized",
        "You are not authorized to perform this operation.",
        "غير مصرح لك بتنفيذ هذه العملية.");

    public static readonly DomainError NotFound = new(
        "Resource.NotFound",
        "The item you asked for was not found.",
        "العنصر المطلوب غير موجود.");

    public static readonly DomainError ConcurrencyConflict = new(
        "Database.ConcurrencyConflict",
        "The record was modified by another request. Please refresh and try again.",
        "تم تعديل هذا السجل بواسطة طلب آخر في نفس اللحظة. يرجى التحديث والمحاولة مجدداً.");

    public static implicit operator DomainError(string message)
        => string.IsNullOrWhiteSpace(message)
            ? None
            : new DomainError("General.Error", message, message);

    public override string ToString() => MessageEn;
}

public class Result
{
    protected Result(bool isSuccess, DomainError error)
    {
        IsSuccess = isSuccess;
        Error = error;
    }

    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public DomainError Error { get; }
    public string ErrorMessage => Error.MessageEn;

    public static Result Success() => new(true, DomainError.None);
    public static Result Failure(DomainError error) => new(false, error);
    public static Result Failure(string errorMessage) => new(false, new DomainError("Error", errorMessage, errorMessage));

    public static Result<TValue> Success<TValue>(TValue value) => new(value, true, DomainError.None);
    public static Result<TValue> Failure<TValue>(DomainError error) => new(default, false, error);
    public static Result<TValue> Failure<TValue>(string errorMessage) => new(default, false, new DomainError("Error", errorMessage, errorMessage));
}

public sealed class Result<TValue> : Result
{
    private readonly TValue? _value;

    internal Result(TValue? value, bool isSuccess, DomainError error)
        : base(isSuccess, error)
    {
        _value = value;
    }

    public TValue? Value => _value;
}

public abstract class ValueObject : IEquatable<ValueObject>
{
    protected abstract IEnumerable<object?> GetAtomicValues();

    public bool Equals(ValueObject? other)
        => other is not null && ValuesAreEqual(other);

    public override bool Equals(object? obj)
        => obj is ValueObject other && ValuesAreEqual(other);

    public override int GetHashCode()
        => GetAtomicValues()
            .Aggregate(default(int), (hashcode, value) =>
                HashCode.Combine(hashcode, value?.GetHashCode() ?? 0));

    private bool ValuesAreEqual(ValueObject other)
        => GetAtomicValues().SequenceEqual(other.GetAtomicValues());
}

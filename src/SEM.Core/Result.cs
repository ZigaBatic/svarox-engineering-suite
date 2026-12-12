namespace SEM.Core;

/// <summary>Napaka z ustaljeno kodo (za log in teste) in sporočilom za uporabnika.</summary>
public sealed record Error(string Code, string Message);

/// <summary>Rezultat operacije brez vrednosti. Poslovne napake se vračajo, ne mečejo.</summary>
public class Result
{
    protected Result(bool isSuccess, Error? error)
    {
        IsSuccess = isSuccess;
        Error = error;
    }

    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public Error? Error { get; }

    public static Result Success() => new(true, null);
    public static Result Failure(string code, string message) => new(false, new Error(code, message));
    public static Result<T> Success<T>(T value) => new(value);
    public static Result<T> Failure<T>(string code, string message) => new(new Error(code, message));

    public override string ToString() => IsSuccess ? "OK" : $"{Error!.Code}: {Error.Message}";
}

/// <summary>Rezultat operacije z vrednostjo.</summary>
public sealed class Result<T> : Result
{
    internal Result(T value) : base(true, null) => Value = value;
    internal Result(Error error) : base(false, error) => Value = default;

    public T? Value { get; }
}

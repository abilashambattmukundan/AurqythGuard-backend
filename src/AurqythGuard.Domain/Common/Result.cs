namespace AurqythGuard.Domain.Common;
public sealed class Result<T>
{
    private Result(bool success, T? value, string? error) { IsSuccess = success; Value = value; Error = error; }
    public bool IsSuccess { get; }
    public T? Value { get; }
    public string? Error { get; }
    public static Result<T> Success(T value) => new(true, value, null);
    public static Result<T> Failure(string error) => new(false, default, error);
}

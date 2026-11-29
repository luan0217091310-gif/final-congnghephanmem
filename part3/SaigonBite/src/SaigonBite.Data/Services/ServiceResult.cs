namespace SaigonBite.Data.Services;

/// <summary>Outcome of an application-service call. Controllers map it to a view; they never decide business rules themselves.</summary>
public sealed record ServiceResult<T>(
    bool Success,
    T? Value,
    IReadOnlyDictionary<string, string> Errors,
    bool Conflict = false,
    bool NotFound = false)
{
    private static readonly IReadOnlyDictionary<string, string> NoErrors = new Dictionary<string, string>();

    public static ServiceResult<T> Ok(T value) => new(true, value, NoErrors);
    public static ServiceResult<T> Invalid(IReadOnlyDictionary<string, string> errors) => new(false, default, errors);
    public static ServiceResult<T> Invalid(string field, string code) => new(false, default, new Dictionary<string, string> { [field] = code });
    public static ServiceResult<T> Stale() => new(false, default, NoErrors, Conflict: true);
    public static ServiceResult<T> Missing() => new(false, default, NoErrors, NotFound: true);
}

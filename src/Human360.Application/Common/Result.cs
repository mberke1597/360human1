namespace Human360.Application.Common;

public enum ResultStatus
{
    Ok,
    NotFound,
    Invalid,
    Conflict,
    Unavailable,
    /// <summary>Not signed in, or the credential (code, refresh token) is not valid.</summary>
    Unauthorized,
    RateLimited,
    /// <summary>The account (e-mail address) already exists: 409.</summary>
    AlreadyExists,
    /// <summary>The elder has no active explicit consent (KVKK): writes are refused with 409.</summary>
    ConsentRequired
}

/// <summary>Outcome of a use case. Validation errors are keyed by camelCase field name with Turkish messages.</summary>
public sealed class Result<T>
{
    private static readonly IReadOnlyDictionary<string, string[]> NoErrors = new Dictionary<string, string[]>();

    private Result(ResultStatus status, T? value, string? message, IReadOnlyDictionary<string, string[]> errors)
    {
        Status = status;
        Value = value;
        Message = message;
        Errors = errors;
    }

    public ResultStatus Status { get; }
    public T? Value { get; }
    public string? Message { get; }

    /// <summary>Set with <see cref="ResultStatus.RateLimited"/>: seconds until the caller may try again.</summary>
    public int? RetryAfterSeconds { get; private init; }
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public bool IsOk => Status == ResultStatus.Ok;

    public static Result<T> Ok(T value) => new(ResultStatus.Ok, value, null, NoErrors);
    public static Result<T> NotFound(string message) => new(ResultStatus.NotFound, default, message, NoErrors);
    public static Result<T> Conflict(string message) => new(ResultStatus.Conflict, default, message, NoErrors);
    public static Result<T> ConsentRequired(string message) => new(ResultStatus.ConsentRequired, default, message, NoErrors);
    public static Result<T> AlreadyExists(string message) => new(ResultStatus.AlreadyExists, default, message, NoErrors);
    public static Result<T> Unavailable(string message) => new(ResultStatus.Unavailable, default, message, NoErrors);
    public static Result<T> Unauthorized(string message) => new(ResultStatus.Unauthorized, default, message, NoErrors);
    public static Result<T> RateLimited(string message, int retryAfterSeconds) =>
        new(ResultStatus.RateLimited, default, message, NoErrors) { RetryAfterSeconds = Math.Max(1, retryAfterSeconds) };
    public static Result<T> Invalid(IReadOnlyDictionary<string, string[]> errors) =>
        new(ResultStatus.Invalid, default, "Doğrulama hatası", errors);
}

/// <summary>Collects field-keyed validation messages.</summary>
public sealed class ValidationErrors
{
    private readonly Dictionary<string, List<string>> _errors = new();

    public bool Any => _errors.Count > 0;

    public void Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var list)) _errors[field] = list = [];
        list.Add(message);
    }

    public IReadOnlyDictionary<string, string[]> ToDictionary() =>
        _errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
}

public static class Messages
{
    public const string ClientIdReused = "Bu kayıt kimliği farklı bir ölçüm için kullanılmış.";
    public const string SaveUnavailable = "Kayıt şu anda kaydedilemedi, tekrar deneyin.";
    public const string ConsentRequired = "Önce kişinin açık rızası alınmalı.";
    public static string ElderNotFound(int id) => $"{id} numaralı yaşlı bulunamadı.";
}

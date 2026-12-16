namespace Human360.Mobile.Core.Api;

/// <summary>Base type for every error raised by <see cref="HumanApiClient"/>.</summary>
public abstract class HumanApiException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>400: the server rejected the input. <see cref="Errors"/> keys are camelCase field names.</summary>
public sealed class ApiValidationException(
    string title,
    IReadOnlyDictionary<string, string[]> errors) : HumanApiException(title)
{
    public string Title { get; } = title;

    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>404: the elder (or other resource) does not exist.</summary>
public sealed class ApiNotFoundException() : HumanApiException("Kayıt bulunamadı.");

/// <summary>
/// 422: the clientId was already used for a different measurement. Not retryable with the same key;
/// <see cref="Exception.Message"/> is a friendly retry text; the server detail is in <see cref="ApiConflictException.Detail"/>.
/// </summary>
public sealed class ApiConflictException(string detail) : HumanApiException(FriendlyMessage)
{
    public const string FriendlyMessage = "Kaydedilemedi, lütfen tekrar deneyin.";

    /// <summary>The server's technical detail, kept for debugging; not shown to the user.</summary>
    public string Detail { get; } = detail;
}

/// <summary>503 on POST measurements: the server could not save right now. Retry with the same clientId.</summary>
public sealed class ApiRetryableException() : HumanApiException("Sunucu şu anda kaydedemedi, tekrar deneyin.");

/// <summary>Network failure, timeout, an unreadable body, a 503 on a read or any other unexpected status code.</summary>
public sealed class ApiUnavailableException(Exception? inner = null)
    : HumanApiException("Sunucuya ulaşılamıyor.", inner);

/// <summary>401: no valid login. The app should end the session and show the sign-in screen (Phase 2.1).</summary>
public sealed class ApiUnauthorizedException() : HumanApiException("Oturumunuzun süresi doldu, lütfen tekrar giriş yapın.");

/// <summary>403: signed in, but not allowed to do this.</summary>
public sealed class ApiForbiddenException() : HumanApiException("Bu işlem için yetkiniz yok.");

/// <summary>413: the request body was larger than the server accepts.</summary>
public sealed class ApiPayloadTooLargeException() : HumanApiException("Gönderilen veri çok büyük.");

/// <summary>429: too many requests; try again later.</summary>
public sealed class ApiRateLimitedException() : HumanApiException("Çok fazla istek gönderildi, biraz sonra tekrar deneyin.");

/// <summary>A 5xx other than a 503 on a save: the server failed. A save's outcome is unknown, so the retry reuses its clientId.</summary>
public sealed class ApiServerErrorException() : HumanApiException("Sunucuda bir hata oluştu, tekrar deneyin.");

/// <summary>
/// 409 "Rıza gerekli" on POST measurements: the elder has no active consent covering both purposes.
/// The app opens the consent flow for that elder (the readings are not saved).
/// </summary>
public sealed class ApiConsentRequiredException() : HumanApiException(Text)
{
    public const string Text = "Önce kişinin açık rızası alınmalı.";
}

/// <summary>
/// 401 or 503 from a sign-in call (Google, e-mail): the server's Turkish detail is the message ("Google ile giriş
/// doğrulanamadı.", "E-posta ile giriş henüz yapılandırılmadı."). Not a session that ended.
/// </summary>
public sealed class ApiSignInException(string message, bool notConfigured) : HumanApiException(message)
{
    public bool NotConfigured { get; } = notConfigured;
}

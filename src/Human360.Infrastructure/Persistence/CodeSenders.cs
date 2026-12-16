using Human360.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace Human360.Infrastructure.Persistence;

/// <summary>
/// Development stand-in for an SMS provider: writes the code to the API log (never to the HTTP response).
/// The code is a demo code for demo data only.
/// </summary>
public sealed class LoggingCodeSender(ILogger<LoggingCodeSender> logger) : ICodeSender
{
    public Task<bool> SendAsync(string phoneNumber, string code, CancellationToken ct = default)
    {
        logger.LogInformation("Sign-in code for {Phone}: {Code} (development only, no SMS is sent)", MaskPhone(phoneNumber), code);
        return Task.FromResult(true);
    }

    /// <summary>Only the last two digits, so the log does not become a list of phone numbers.</summary>
    public static string MaskPhone(string phoneNumber) =>
        phoneNumber.Length <= 2 ? "**" : new string('*', phoneNumber.Length - 2) + phoneNumber[^2..];
}

/// <summary>Used where no SMS provider is configured and code logging is off: no code is created.</summary>
public sealed class UnconfiguredCodeSender : ICodeSender
{
    public Task<bool> SendAsync(string phoneNumber, string code, CancellationToken ct = default) => Task.FromResult(false);
}

/// <summary>What the startup log needs to know about the sign-in configuration.</summary>
public sealed record AuthStartupInfo(bool LogCodes, bool PepperMissing, bool IsDevelopment);

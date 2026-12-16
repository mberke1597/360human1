using Amazon.SimpleEmailV2;
using Amazon.SimpleEmailV2.Model;
using Human360.Application.Abstractions;
using Human360.Domain.Auth;
using Microsoft.Extensions.Logging;

namespace Human360.Infrastructure.Persistence;

/// <summary>The Turkish sign-in e-mail (plain text and simple HTML). Contains the code and nothing else personal.</summary>
public static class EmailCodeMessage
{
    public const string Subject = "360human giriş kodunuz";

    public static string Text(string code) =>
        $"360human giriş kodunuz: {code} (5 dakika geçerli). Bu kodu siz istemediyseniz bu e-postayı yok sayın.";

    public static string Html(string code) =>
        "<!DOCTYPE html><html lang=\"tr\"><body style=\"font-family:Arial,sans-serif;color:#222;\">" +
        $"<p>360human giriş kodunuz:</p><p style=\"font-size:28px;font-weight:bold;letter-spacing:4px;\">{code}</p>" +
        "<p>(5 dakika geçerli). Bu kodu siz istemediyseniz bu e-postayı yok sayın.</p></body></html>";

    public static SendEmailRequest BuildRequest(string from, string to, string code) => new()
    {
        FromEmailAddress = from,
        Destination = new Destination { ToAddresses = [to] },
        Content = new EmailContent
        {
            Simple = new Message
            {
                Subject = new Content { Data = Subject, Charset = "UTF-8" },
                Body = new Body
                {
                    Text = new Content { Data = Text(code), Charset = "UTF-8" },
                    Html = new Content { Data = Html(code), Charset = "UTF-8" },
                },
            },
        },
    };
}

/// <summary>Sends the code through AWS SES v2. Region and credentials come from the AWS default chain (instance role on EC2).</summary>
public sealed class SesEmailCodeSender(IAmazonSimpleEmailServiceV2 client, string from, ILogger<SesEmailCodeSender> logger) : IEmailCodeSender
{
    public bool IsConfigured => true;

    public async Task<bool> SendAsync(string email, string code, CancellationToken ct = default)
    {
        try
        {
            await client.SendEmailAsync(EmailCodeMessage.BuildRequest(from, email, code), ct);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Never log the code; the address only masked.
            logger.LogError(e, "Sending the sign-in e-mail to {Email} through SES failed.", EmailAddress.Mask(email));
            return false;
        }
    }
}

/// <summary>Development stand-in: writes the code to the API log (never to the HTTP response), address masked.</summary>
public sealed class LoggingEmailCodeSender(ILogger<LoggingEmailCodeSender> logger) : IEmailCodeSender
{
    public bool IsConfigured => true;

    public Task<bool> SendAsync(string email, string code, CancellationToken ct = default)
    {
        logger.LogInformation("Sign-in e-mail code for {Email}: {Code} (development only, no e-mail is sent)", EmailAddress.Mask(email), code);
        return Task.FromResult(true);
    }
}

/// <summary>No sender configured (Auth:Email:From empty outside Development): the endpoints answer 503.</summary>
public sealed class UnconfiguredEmailCodeSender : IEmailCodeSender
{
    public bool IsConfigured => false;
    public Task<bool> SendAsync(string email, string code, CancellationToken ct = default) => Task.FromResult(false);
}

using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Human360.Application.Abstractions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Human360.UnitTests.Api;

/// <summary>Stands in for the SMS provider in tests: remembers the last code sent to each phone number.</summary>
internal sealed class CapturingCodeSender : ICodeSender
{
    private readonly ConcurrentDictionary<string, string> _last = new();
    public int SentCount;

    public bool Available { get; set; } = true;

    public Task<bool> SendAsync(string phoneNumber, string code, CancellationToken ct = default)
    {
        if (!Available) return Task.FromResult(false);
        _last[phoneNumber] = code;
        Interlocked.Increment(ref SentCount);
        return Task.FromResult(true);
    }

    public string LastCode(string phoneNumber) => _last[phoneNumber];
}

internal sealed record TestSession(string AccessToken, string RefreshToken, int UserId);

internal static class AuthTestSupport
{
    public const string DemoPhone = "+905550000000";

    public static CapturingCodeSender Sender(this WebApplicationFactory<Program> f) =>
        f.Services.GetRequiredService<CapturingCodeSender>();

    /// <summary>Requests and verifies a code through the HTTP API and returns the tokens.</summary>
    public static async Task<TestSession> SignInAsync(this WebApplicationFactory<Program> f, HttpClient client, string phone = DemoPhone)
    {
        var request = await client.PostAsJsonAsync("/api/auth/request-code", new { phone });
        request.EnsureSuccessStatusCode();
        var verify = await client.PostAsJsonAsync("/api/auth/verify-code", new { phone, code = f.Sender().LastCode(Human360.Domain.Auth.PhoneNumber.Normalise(phone)!) });
        verify.EnsureSuccessStatusCode();
        var json = await verify.Content.ReadFromJsonAsync<JsonElement>();
        return new TestSession(json.GetProperty("accessToken").GetString()!, json.GetProperty("refreshToken").GetString()!,
            json.GetProperty("user").GetProperty("id").GetInt32());
    }

    /// <summary>A client that is signed in as <paramref name="phone"/> (the demo user by default).</summary>
    public static HttpClient CreateSignedInClient(this WebApplicationFactory<Program> f, string phone = DemoPhone,
        WebApplicationFactoryClientOptions? options = null)
    {
        var client = options is null ? f.CreateClient() : f.CreateClient(options);
        var session = f.SignInAsync(client, phone).GetAwaiter().GetResult();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return client;
    }
}
